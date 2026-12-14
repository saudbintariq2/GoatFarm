using GoatFarm.Application.Common;
using GoatFarm.Domain.Constants;
using GoatFarm.Domain.Entities;
using GoatFarm.Domain.Enums;
using GoatFarm.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoatFarm.Infrastructure.Services;

/// <summary>
/// One open SupplierPayable per employee per salary month. Never re-date an old bill when the calendar month changes.
/// Does not back-fill historical months without payroll or an existing bill (see Sandeel G5 / S5).
/// </summary>
internal static class EmployeeSalaryPayableSync
{
    private const string PayrollPrefix = "payroll:";

    public static async Task SyncAllAsync(GoatFarmDbContext db, CancellationToken cancellationToken = default)
    {
        await HealLegacySalaryBillsAsync(db, cancellationToken);

        var employees = await db.Employees.AsNoTracking().ToListAsync(cancellationToken);
        if (employees.Count == 0) return;

        var payrollTx = await db.LedgerTransactions.AsNoTracking()
            .Where(t => t.Reference != null && t.Reference.StartsWith(PayrollPrefix))
            .Select(t => new { t.Reference, t.Amount })
            .ToListAsync(cancellationToken);

        decimal SumFor(int employeeId, string monthKey, string kind) => payrollTx
            .Where(t => TryParsePayrollReference(t.Reference!, out var empId, out var mk, out var txKind)
                        && empId == employeeId && mk == monthKey && txKind == kind)
            .Sum(t => t.Amount);

        var payrollMonthsByEmployee = new Dictionary<int, HashSet<string>>();
        foreach (var t in payrollTx)
        {
            if (!TryParsePayrollReference(t.Reference!, out var empId, out var mk, out _))
                continue;
            if (!payrollMonthsByEmployee.TryGetValue(empId, out var set))
                payrollMonthsByEmployee[empId] = set = new HashSet<string>(StringComparer.Ordinal);
            set.Add(mk);
        }

        bool HasPayroll(int employeeId, string monthKey) =>
            payrollMonthsByEmployee.TryGetValue(employeeId, out var set) && set.Contains(monthKey);

        var today = DateOnly.FromDateTime(DateTime.Today);
        var currentMonthStart = new DateOnly(today.Year, today.Month, 1);
        var priorMonthStart = currentMonthStart.AddMonths(-1);
        var booksStartMonth = MonthStart(await GetBooksStartDateAsync(db, cancellationToken));

        var trackedBills = await db.SupplierPayables
            .Where(p => p.SourceType == FinanceSourceTypes.EmployeeSalary)
            .ToListAsync(cancellationToken);
        var byKey = trackedBills.ToDictionary(b => b.SourceId ?? "", StringComparer.OrdinalIgnoreCase);

        foreach (var e in employees)
        {
            var employmentStart = e.StartDate is { } sd ? MonthStart(sd) : booksStartMonth;
            var months = new SortedSet<DateOnly>();
            months.Add(priorMonthStart);
            months.Add(currentMonthStart);

            foreach (var bill in trackedBills)
            {
                if (!TryParseSourceId(bill.SourceId, out var billEmpId, out _) || billEmpId != e.Id)
                    continue;
                months.Add(MonthStart(bill.Date));
            }

            if (payrollMonthsByEmployee.TryGetValue(e.Id, out var payrollMonths))
            {
                foreach (var mk in payrollMonths)
                {
                    if (DateOnly.TryParse(mk + "-01", out var m))
                        months.Add(m);
                }
            }

            foreach (var month in months)
            {
                if (month > currentMonthStart || month < employmentStart)
                    continue;

                var monthKey = $"{month.Year:0000}-{month.Month:00}";
                var sid = SourceId(e.Id, monthKey);
                var hasBill = byKey.ContainsKey(sid);
                var hasPayroll = HasPayroll(e.Id, monthKey);

                var due = StaffSalaryAccrual.ForMonth([e], month);
                if (due <= 0) continue;

                if (!ShouldMaterializeMonth(month, currentMonthStart, priorMonthStart, hasBill, hasPayroll))
                    continue;

                var isRollingWindow = month == currentMonthStart || month == priorMonthStart;
                if (month < booksStartMonth && !hasBill && !hasPayroll && !isRollingWindow)
                    continue;

                var paid = SumFor(e.Id, monthKey, "advance") + SumFor(e.Id, monthKey, "salary");

                if (!byKey.TryGetValue(sid, out var bill))
                {
                    bill = new SupplierPayable
                    {
                        SourceType = FinanceSourceTypes.EmployeeSalary,
                        SourceId = sid,
                        CreatedDate = DateTime.UtcNow
                    };
                    db.SupplierPayables.Add(bill);
                    byKey[sid] = bill;
                }

                var billPaid = bill.Id > 0
                    ? await PayableLedgerPaidAsync(db, bill.Id, cancellationToken)
                    : 0;
                bill.SupplierName = e.Name;
                bill.Date = month;
                bill.Description = $"Salary {monthKey}";
                // §4.1 — do not rewrite past months when today's salary changes.
                if (bill.Id > 0 && month < priorMonthStart && bill.Amount > 0)
                    due = bill.Amount;
                bill.Amount = due;
                bill.PaidAmount = Math.Min(due, paid + billPaid);
                bill.Status = bill.PaidAmount >= due - 0.005m ? PayableStatus.Paid
                    : bill.PaidAmount > 0 ? PayableStatus.Partial : PayableStatus.Open;
                bill.UpdatedDate = DateTime.UtcNow;
            }
        }

        await RemoveOrphanBackfillBillsAsync(db, trackedBills, payrollMonthsByEmployee, priorMonthStart, cancellationToken);

        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Keep bills tied to payroll or an existing row; also materialize current and prior month when salary is due.</summary>
    private static bool ShouldMaterializeMonth(
        DateOnly month,
        DateOnly currentMonthStart,
        DateOnly priorMonthStart,
        bool hasExistingBill,
        bool hasPayroll)
    {
        if (hasExistingBill || hasPayroll) return true;
        return month == currentMonthStart || month == priorMonthStart;
    }

    private static async Task RemoveOrphanBackfillBillsAsync(
        GoatFarmDbContext db,
        List<SupplierPayable> employeeSalaryBills,
        Dictionary<int, HashSet<string>> payrollMonthsByEmployee,
        DateOnly priorMonthStart,
        CancellationToken cancellationToken)
    {
        foreach (var bill in employeeSalaryBills.ToList())
        {
            if (bill.SourceType != FinanceSourceTypes.EmployeeSalary
                || bill.Status == PayableStatus.Void
                || bill.Status == PayableStatus.Paid)
                continue;

            if (!TryParseSourceId(bill.SourceId, out var empId, out var monthKey))
                continue;

            if (DateOnly.TryParse(monthKey + "-01", out var monthStart) && monthStart >= priorMonthStart)
                continue;

            if (payrollMonthsByEmployee.TryGetValue(empId, out var payrollMonths) && payrollMonths.Contains(monthKey))
                continue;

            if (bill.PaidAmount > 0.01m)
                continue;

            if (bill.Id > 0)
            {
                var ledgerPaid = await PayableLedgerPaidAsync(db, bill.Id, cancellationToken);
                if (ledgerPaid > 0.01m)
                    continue;
            }

            db.SupplierPayables.Remove(bill);
        }
    }

    private static DateOnly MonthStart(DateOnly d) => new(d.Year, d.Month, 1);

    private static async Task<DateOnly> GetBooksStartDateAsync(GoatFarmDbContext db, CancellationToken cancellationToken)
    {
        var firstIncome = await db.Incomes.MinAsync(i => (DateOnly?)i.Date, cancellationToken);
        var firstExpense = await db.Expenses.MinAsync(e => (DateOnly?)e.Date, cancellationToken);
        var firstFunding = await db.OwnerInvestments.MinAsync(o => (DateOnly?)o.Date, cancellationToken);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var candidates = new[] { firstIncome, firstExpense, firstFunding }.Where(d => d.HasValue).Select(d => d!.Value).ToList();
        return candidates.Count > 0 ? candidates.Min() : today;
    }

    public static string SourceId(int employeeId, string monthKey) => $"{employeeId}:{monthKey}";

    private static bool TryParseSourceId(string? sourceId, out int employeeId, out string monthKey)
    {
        employeeId = 0;
        monthKey = "";
        if (string.IsNullOrWhiteSpace(sourceId)) return false;
        var i = sourceId.IndexOf(':');
        if (i <= 0 || i >= sourceId.Length - 1) return false;
        if (!int.TryParse(sourceId[..i], out employeeId)) return false;
        monthKey = sourceId[(i + 1)..];
        return monthKey.Length == 7 && monthKey[4] == '-' && DateOnly.TryParse(monthKey + "-01", out _);
    }

    private static async Task HealLegacySalaryBillsAsync(GoatFarmDbContext db, CancellationToken cancellationToken)
    {
        var employees = await db.Employees.AsNoTracking()
            .Select(e => new { e.Id, e.Name })
            .ToListAsync(cancellationToken);
        var byName = employees.ToDictionary(e => e.Name, e => e.Id, StringComparer.OrdinalIgnoreCase);

        var legacy = await db.SupplierPayables
            .Where(p => p.SourceType == null && p.Description.StartsWith("Salary "))
            .ToListAsync(cancellationToken);

        foreach (var bill in legacy)
        {
            if (!TryParseSalaryMonth(bill.Description, out var monthKey)) continue;
            if (!byName.TryGetValue(bill.SupplierName, out var empId)) continue;

            var sid = SourceId(empId, monthKey);
            var keyed = await db.SupplierPayables
                .FirstOrDefaultAsync(
                    p => p.SourceType == FinanceSourceTypes.EmployeeSalary && p.SourceId == sid,
                    cancellationToken);
            if (keyed is not null)
            {
                keyed.PaidAmount = Math.Max(keyed.PaidAmount, bill.PaidAmount);
                keyed.Amount = Math.Max(keyed.Amount, bill.Amount);
                db.SupplierPayables.Remove(bill);
                continue;
            }

            bill.SourceType = FinanceSourceTypes.EmployeeSalary;
            bill.SourceId = sid;
            if (DateOnly.TryParse(monthKey + "-01", out var monthStart))
                bill.Date = monthStart;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private static bool TryParseSalaryMonth(string description, out string monthKey)
    {
        monthKey = "";
        if (!description.StartsWith("Salary ", StringComparison.OrdinalIgnoreCase)) return false;
        var tail = description["Salary ".Length..].Trim();
        if (tail.Length != 7 || tail[4] != '-') return false;
        monthKey = tail;
        return DateOnly.TryParse(monthKey + "-01", out _);
    }

    private static async Task<decimal> PayableLedgerPaidAsync(GoatFarmDbContext db, int payableId, CancellationToken cancellationToken)
    {
        if (payableId <= 0) return 0;
        var billRef = $"payable:{payableId}";
        return await db.LedgerTransactions.AsNoTracking()
            .Where(t => t.Reference == billRef && t.Kind == LedgerTransactionKind.PayablePayment)
            .SumAsync(t => (decimal?)t.Amount, cancellationToken) ?? 0;
    }

    private static bool TryParsePayrollReference(string reference, out int employeeId, out string monthKey, out string kind)
    {
        employeeId = 0;
        monthKey = "";
        kind = "";
        if (!reference.StartsWith(PayrollPrefix, StringComparison.OrdinalIgnoreCase))
            return false;
        var parts = reference[PayrollPrefix.Length..].Split(':');
        if (parts.Length < 4) return false;
        kind = parts[0];
        if (!int.TryParse(parts[1], out employeeId)) return false;
        monthKey = parts[2];
        return true;
    }
}