using GoatFarm.Application.Common;
using GoatFarm.Domain.Constants;
using GoatFarm.Domain.Entities;
using GoatFarm.Domain.Enums;
using GoatFarm.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoatFarm.Infrastructure.Services;

/// <summary>
/// One open SupplierPayable per employee per salary month. Never re-date an old bill when the calendar month changes.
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

        var today = DateOnly.FromDateTime(DateTime.Today);
        var currentMonthStart = new DateOnly(today.Year, today.Month, 1);
        var earliest = currentMonthStart.AddMonths(-24);
        foreach (var e in employees)
        {
            if (e.StartDate is { } start && start > earliest)
                earliest = new DateOnly(start.Year, start.Month, 1);
        }

        var trackedBills = await db.SupplierPayables
            .Where(p => p.SourceType == FinanceSourceTypes.EmployeeSalary)
            .ToListAsync(cancellationToken);
        var byKey = trackedBills.ToDictionary(b => b.SourceId ?? "", StringComparer.OrdinalIgnoreCase);

        for (var month = earliest; month <= currentMonthStart; month = month.AddMonths(1))
        {
            var monthKey = $"{month.Year:0000}-{month.Month:00}";
            foreach (var e in employees)
            {
                var empStart = e.StartDate is { } sd ? new DateOnly(sd.Year, sd.Month, 1) : earliest;
                if (month < empStart) continue;

                var due = StaffSalaryAccrual.ForMonth([e], month);
                if (due <= 0) continue;

                var sid = SourceId(e.Id, monthKey);
                var paid = SumFor(e.Id, monthKey, "advance") + SumFor(e.Id, monthKey, "salary");
                var laterPaid = byKey.TryGetValue(sid, out var existingBill) && existingBill.Id > 0
                    ? await PayableLedgerPaidAsync(db, existingBill.Id, cancellationToken)
                    : 0;
                var balance = due - paid - laterPaid;
                if (balance <= 0.01m && !byKey.ContainsKey(sid)) continue;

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
                bill.Amount = due;
                bill.PaidAmount = Math.Min(due, paid + billPaid);
                bill.Status = bill.PaidAmount >= due - 0.005m ? PayableStatus.Paid
                    : bill.PaidAmount > 0 ? PayableStatus.Partial : PayableStatus.Open;
                bill.UpdatedDate = DateTime.UtcNow;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public static string SourceId(int employeeId, string monthKey) => $"{employeeId}:{monthKey}";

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