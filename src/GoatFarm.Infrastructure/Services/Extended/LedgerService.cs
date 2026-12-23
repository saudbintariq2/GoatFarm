using GoatFarm.Application.Common;
using GoatFarm.Application.Interfaces;
using GoatFarm.Application.ViewModels.Ledger;
using GoatFarm.Domain.Constants;
using GoatFarm.Domain.Entities;
using GoatFarm.Domain.Enums;
using GoatFarm.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoatFarm.Infrastructure.Services.Extended;

public class LedgerService : ILedgerService
{
    private readonly GoatFarmDbContext _context;

    public LedgerService(GoatFarmDbContext context) => _context = context;

    public async Task EnsureSeededAsync(CancellationToken cancellationToken = default)
    {
        if (await _context.MoneyAccounts.AnyAsync(cancellationToken)) return;
        _context.MoneyAccounts.Add(new MoneyAccount { Name = "Farm Cash", Kind = MoneyAccountKind.Cash, OpeningBalance = 0 });
        _context.MoneyAccounts.Add(new MoneyAccount { Name = "Farm Bank", Kind = MoneyAccountKind.Bank, OpeningBalance = 0 });
        _context.BusinessCustomers.Add(new BusinessCustomer { Name = "Walk-in customer", IsActive = true });
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task<LedgerPageViewModel> GetPageAsync(string? month, CancellationToken cancellationToken = default)
    {
        await EnsureSeededAsync(cancellationToken);
        var m = ParseMonth(month);
        var monthStart = DateOnly.FromDateTime(m);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        var accounts = await _context.MoneyAccounts.AsNoTracking().OrderBy(a => a.Name).ToListAsync(cancellationToken);
        var tx = await _context.LedgerTransactions.AsNoTracking()
            .Include(t => t.Account)
            .Include(t => t.CounterAccount)
            .OrderByDescending(t => t.Date)
            .ToListAsync(cancellationToken);
        var monthTx = tx.Where(t => t.Date >= monthStart && t.Date <= monthEnd).Take(300).ToList();
        var invoices = await _context.CustomerInvoices.AsNoTracking().Include(i => i.Customer)
            .OrderByDescending(i => i.Date).Take(400).ToListAsync(cancellationToken);
        await EmployeeSalaryPayableSync.SyncAllAsync(_context, cancellationToken);
        var monthKey = $"{m.Year:0000}-{m.Month:00}";
        var payrollOpen = await FinancePayablesBuilder.PayrollOutstandingAsync(_context, monthKey, cancellationToken);
        var (payablesMerged, payablesOpen, _) = await FinancePayablesBuilder.BuildAsync(_context, payrollOpen, monthEnd, cancellationToken);
        var payables = await _context.SupplierPayables.AsNoTracking()
            .OrderByDescending(p => p.Date).Take(400).ToListAsync(cancellationToken);
        var budget = await _context.BudgetLines.AsNoTracking()
            .Where(b => b.Year == m.Year).OrderBy(b => b.Month).ToListAsync(cancellationToken);
        var partners = await _context.ProfitSharePartners.AsNoTracking().OrderBy(p => p.Id).ToListAsync(cancellationToken);
        var customers = await _context.BusinessCustomers.AsNoTracking().OrderBy(c => c.Name).ToListAsync(cancellationToken);

        var balances = ComputeBalances(accounts, tx);
        var activity = AccountIdsWithActivity(tx);
        var receivables = invoices.Where(i => i.Status is InvoiceStatus.Open or InvoiceStatus.Partial)
            .Sum(i => i.Amount - i.PaidAmount);
        return new LedgerPageViewModel
        {
            Month = $"{m.Year:0000}-{m.Month:00}",
            Receivables = receivables,
            Payables = payablesOpen,
            CashOnHand = balances.Where((_, i) => accounts[i].Kind == MoneyAccountKind.Cash).Sum(x => x.Value),
            Accounts = accounts.Select(a => MapAccountRow(a, balances, activity)).ToList(),
            Transactions = monthTx.Select(t => new LedgerTransactionRowViewModel
            {
                Id = t.Id,
                DateDisplay = t.Date.ToString("yyyy-MM-dd"),
                Kind = t.Kind.ToString(),
                Account = t.Account?.Name ?? "",
                AccountId = t.AccountId,
                CounterAccountId = t.CounterAccountId,
                CounterAccount = t.CounterAccount?.Name,
                Amount = t.Amount,
                Category = t.Category,
                Notes = t.Notes,
                Reference = t.Reference
            }).ToList(),
            Invoices = invoices.Select(i => new CustomerInvoiceRowViewModel
            {
                Id = i.Id,
                Customer = i.Customer.Name,
                DateDisplay = i.Date.ToString("yyyy-MM-dd"),
                Description = i.Description,
                Amount = i.Amount,
                PaidAmount = i.PaidAmount,
                Status = i.Status.ToString(),
                DueDateDisplay = i.DueDate?.ToString("yyyy-MM-dd")
            }).ToList(),
            PayablesList = payablesMerged,
            Budget = budget.Select(b => new BudgetRowViewModel
            {
                Id = b.Id, Year = b.Year, Month = b.Month, Category = b.Category, PlannedAmount = b.PlannedAmount
            }).ToList(),
            Partners = partners.Select(p => new ProfitPartnerRowViewModel { Id = p.Id, Name = p.Name, SharePercent = p.SharePercent, IsActive = p.IsActive }).ToList(),
            Customers = customers.Select(c => new BusinessCustomerRowViewModel { Id = c.Id, Name = c.Name, Phone = c.Phone }).ToList()
        };
    }

    public async Task<LedgerPageViewModel> GetAccountsOverviewAsync(CancellationToken cancellationToken = default)
    {
        var accounts = await GetAccountBalancesAsync(cancellationToken);
        var partners = await _context.ProfitSharePartners.AsNoTracking().OrderBy(p => p.Id).ToListAsync(cancellationToken);
        return new LedgerPageViewModel
        {
            Month = MonthHelper.CurrentMonthKey(),
            Accounts = accounts.ToList(),
            CashOnHand = accounts.Where(a => a.Kind == MoneyAccountKind.Cash.ToString()).Sum(a => a.Balance),
            Partners = partners.Select(p => new ProfitPartnerRowViewModel
            {
                Id = p.Id,
                Name = p.Name,
                SharePercent = p.SharePercent,
                IsActive = p.IsActive
            }).ToList()
        };
    }

    public async Task<IReadOnlyList<MoneyAccountRowViewModel>> GetAccountBalancesAsync(CancellationToken cancellationToken = default)
    {
        await EnsureSeededAsync(cancellationToken);
        var accounts = await _context.MoneyAccounts.AsNoTracking().OrderBy(a => a.Name).ToListAsync(cancellationToken);
        var tx = await _context.LedgerTransactions.AsNoTracking().ToListAsync(cancellationToken);
        var balances = ComputeBalances(accounts, tx);
        var activity = AccountIdsWithActivity(tx);
        return accounts.Select(a => MapAccountRow(a, balances, activity)).ToList();
    }

    public async Task<FinancialStatementsViewModel> GetStatementsAsync(string? month, CancellationToken cancellationToken = default)
    {
        await EnsureSeededAsync(cancellationToken);
        var m = ParseMonth(month);
        var monthStart = new DateOnly(m.Year, m.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);

        var tx = await _context.LedgerTransactions.AsNoTracking()
            .Where(t => t.Date >= monthStart && t.Date <= monthEnd).ToListAsync(cancellationToken);
        var assets = await _context.Assets.AsNoTracking().SumAsync(a => a.Cost, cancellationToken)
            + await _context.FixedAssetRegisters.AsNoTracking().SumAsync(a => a.Cost, cancellationToken);
        var payrollOpen = await FinancePayablesBuilder.PayrollOutstandingAsync(_context, MonthHelper.CurrentMonthKey(), cancellationToken);
        var (_, payables, _) = await FinancePayablesBuilder.BuildAsync(_context, payrollOpen, null, cancellationToken);

        var cashIn = tx.Where(t => t.Kind is LedgerTransactionKind.Income or LedgerTransactionKind.InvoicePayment).Sum(t => t.Amount);
        var cashOut = tx.Where(t => t.Kind is LedgerTransactionKind.Expense or LedgerTransactionKind.PayablePayment).Sum(t => t.Amount);

        // Revenue / Expenses / NetProfit are accrual figures; FinanceController fills them from IFinanceService.
        return new FinancialStatementsViewModel
        {
            Month = $"{m.Year:0000}-{m.Month:00}",
            CashIn = cashIn,
            CashOut = cashOut,
            AssetsTotal = assets,
            LiabilitiesTotal = payables,
            EquityEstimate = assets - payables
        };
    }

    public async Task<object> SaveAccountAsync(SaveMoneyAccountViewModel model, CancellationToken cancellationToken = default)
    {
        MoneyAccount row;
        if (model.Id is > 0)
        {
            row = await _context.MoneyAccounts.FirstAsync(a => a.Id == model.Id, cancellationToken);
            if (model.OpeningBalance != row.OpeningBalance)
                throw new InvalidOperationException("Opening balance is protected. Use “Set opening balance” once before any transactions.");
        }
        else
        {
            row = new MoneyAccount();
            _context.MoneyAccounts.Add(row);
            row.OpeningBalance = model.OpeningBalance;
            if (model.OpeningBalance != 0) row.OpeningBalanceLocked = true;
        }
        row.Name = model.Name.Trim();
        row.Kind = model.Kind;
        row.IsActive = model.IsActive;
        row.UpdatedDate = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        return new { id = row.Id };
    }

    public async Task<object> SetOpeningBalanceAsync(SetMoneyAccountOpeningViewModel model, CancellationToken cancellationToken = default)
    {
        if (model.Id <= 0) throw new InvalidOperationException("Choose an account.");
        if (model.OpeningBalance < 0) throw new InvalidOperationException("Opening balance must be zero or more.");

        var row = await _context.MoneyAccounts.FirstAsync(a => a.Id == model.Id, cancellationToken);
        if (row.OpeningBalanceLocked)
            throw new InvalidOperationException("Opening balance is already protected and cannot be changed.");
        if (await HasLedgerActivityAsync(row.Id, cancellationToken))
            throw new InvalidOperationException("This account already has movements. Opening balance can only be set before the first transaction.");

        row.OpeningBalance = model.OpeningBalance;
        row.OpeningBalanceLocked = true;
        row.UpdatedDate = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        return new { id = row.Id, openingBalance = row.OpeningBalance, openingBalanceLocked = true };
    }

    public async Task<object> SaveTransactionAsync(SaveLedgerTransactionViewModel model, CancellationToken cancellationToken = default)
    {
        LedgerTransaction row;
        if (model.Id is > 0)
        {
            row = await _context.LedgerTransactions.FirstAsync(t => t.Id == model.Id, cancellationToken);
            await MonthLockGuard.EnsureEditableAsync(_context, row.Date, cancellationToken);
        }
        else { row = new LedgerTransaction(); _context.LedgerTransactions.Add(row); }
        await MonthLockGuard.EnsureEditableAsync(_context, model.Date, cancellationToken);
        row.Date = model.Date;
        row.Kind = model.Kind;
        row.AccountId = model.AccountId;
        row.CounterAccountId = model.CounterAccountId;
        row.Amount = model.Amount;
        row.Category = model.Category;
        row.Notes = model.Notes;
        row.UpdatedDate = DateTime.UtcNow;
        await LockOpeningForAccountsAsync(model.AccountId, model.CounterAccountId, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
        return new { id = row.Id };
    }

    public async Task<object> SaveInvoiceAsync(SaveCustomerInvoiceViewModel model, CancellationToken cancellationToken = default)
    {
        CustomerInvoice row;
        if (model.Id is > 0)
            row = await _context.CustomerInvoices.FirstAsync(i => i.Id == model.Id, cancellationToken);
        else { row = new CustomerInvoice(); _context.CustomerInvoices.Add(row); }
        row.CustomerId = model.CustomerId;
        row.Date = model.Date;
        row.DueDate = model.DueDate;
        row.Description = model.Description.Trim();
        row.Amount = model.Amount;
        // Receipts on an existing invoice go through ReceiveInvoiceAsync so each one has its own ledger row.
        if (model.Id is null or 0)
        {
            if (model.PaidAmount > 0 && model.AccountId is not > 0)
                throw new InvalidOperationException("Choose the Cash/Bank account that received the money.");
            row.PaidAmount = model.PaidAmount;
        }
        row.Status = row.PaidAmount >= row.Amount ? InvoiceStatus.Paid
            : row.PaidAmount > 0 ? InvoiceStatus.Partial : InvoiceStatus.Open;
        row.UpdatedDate = DateTime.UtcNow;
        var postReceipt = model.PaidAmount > 0 && model.AccountId is > 0 && model.Id is null or 0;
        await _context.SaveChangesAsync(cancellationToken);
        if (postReceipt)
        {
            _context.LedgerTransactions.Add(new LedgerTransaction
            {
                Date = model.Date,
                Kind = LedgerTransactionKind.InvoicePayment,
                AccountId = model.AccountId,
                Amount = model.PaidAmount,
                Category = "Customer receipt",
                Reference = $"invoice:{row.Id}",
                Notes = "Invoice receipt · " + row.Description,
                CreatedDate = DateTime.UtcNow,
                UpdatedDate = DateTime.UtcNow
            });
            await _context.SaveChangesAsync(cancellationToken);
        }
        return new { id = row.Id };
    }

    public async Task<object> SavePayableAsync(SaveSupplierPayableViewModel model, CancellationToken cancellationToken = default)
    {
        if (model.PaidAmount > 0 && model.AccountId is not > 0)
            throw new InvalidOperationException("Choose the account for the amount paid now.");
        if (model.Amount <= 0)
            throw new InvalidOperationException("Enter the bill amount.");
        if (model.PaidAmount < 0 || model.PaidAmount > model.Amount + 0.005m)
            throw new InvalidOperationException("Paid now must be between 0 and the bill amount.");

        return await _context.ExecuteInTransactionAsync(() => SavePayableCoreAsync(model, cancellationToken), cancellationToken);
    }

    private async Task<object> SavePayableCoreAsync(SaveSupplierPayableViewModel model, CancellationToken cancellationToken)
    {
        SupplierPayable row;
        if (model.Id is > 0)
        {
            row = await _context.SupplierPayables.FirstAsync(p => p.Id == model.Id, cancellationToken);
            await MonthLockGuard.EnsureEditableAsync(_context, row.Date, cancellationToken);
        }
        else
        {
            row = new SupplierPayable();
            _context.SupplierPayables.Add(row);
        }

        await MonthLockGuard.EnsureEditableAsync(_context, model.Date, cancellationToken);

        if (model.Id is > 0
            && string.Equals(row.SourceType, FinanceSourceTypes.EmployeeSalary, StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(row.SourceId)
            && row.SourceId.Contains(':', StringComparison.Ordinal))
        {
            var lockedMonth = row.SourceId[(row.SourceId.IndexOf(':') + 1)..];
            if (!string.Equals(model.Description.Trim(), $"Salary {lockedMonth}", StringComparison.OrdinalIgnoreCase)
                || model.Date != row.Date)
                throw new InvalidOperationException(
                    "Salary bills are fixed to their month. Add a new bill for the new month instead of changing this one.");
        }

        row.SupplierName = model.SupplierName.Trim();
        row.Date = model.Date;
        row.DueDate = model.DueDate;
        row.Description = model.Description.Trim();
        row.Amount = model.Amount;
        // Payments on an existing bill go through PayPayableAsync so each one has its own ledger row.
        if (model.Id is null or 0) row.PaidAmount = model.PaidAmount;
        if (row.PaidAmount > row.Amount + 0.005m)
            throw new InvalidOperationException($"Rs {row.PaidAmount:N0} is already paid on this bill — the amount cannot be lower.");
        row.Status = row.PaidAmount >= row.Amount ? PayableStatus.Paid
            : row.PaidAmount > 0 ? PayableStatus.Partial : PayableStatus.Open;
        row.UpdatedDate = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);

        if (model.PostToExpense && model.Id is null or 0)
        {
            var expenseType = string.IsNullOrWhiteSpace(model.ExpenseType) ? "Supplier bill" : model.ExpenseType.Trim();
            var expense = new Expense
            {
                Type = expenseType,
                Amount = model.Amount,
                Date = model.Date,
                Comment = row.SupplierName + " · " + row.Description,
                SourceType = FinanceSourceTypes.SupplierBill,
                SourceId = row.Id
            };
            _context.Expenses.Add(expense);
            await _context.SaveChangesAsync(cancellationToken);
        }

        if (model.PaidAmount > 0 && model.AccountId is > 0 && model.Id is null or 0)
        {
            var paidFrom = await _context.MoneyAccounts.FirstOrDefaultAsync(a => a.Id == model.AccountId && a.IsActive, cancellationToken)
                ?? throw new InvalidOperationException("That Cash/Bank account was not found.");
            paidFrom.OpeningBalanceLocked = true;
            _context.LedgerTransactions.Add(new LedgerTransaction
            {
                Date = model.Date,
                Kind = LedgerTransactionKind.PayablePayment,
                AccountId = model.AccountId,
                Amount = model.PaidAmount,
                Category = "Supplier payment",
                Reference = $"payable:{row.Id}",
                Notes = "Supplier payment · " + row.SupplierName,
                CreatedDate = DateTime.UtcNow,
                UpdatedDate = DateTime.UtcNow
            });
            await _context.SaveChangesAsync(cancellationToken);
        }

        return new { id = row.Id };
    }

    public async Task<object> SaveBudgetAsync(SaveBudgetLineViewModel model, CancellationToken cancellationToken = default)
    {
        BudgetLine row;
        if (model.Id is > 0)
            row = await _context.BudgetLines.FirstAsync(b => b.Id == model.Id, cancellationToken);
        else { row = new BudgetLine(); _context.BudgetLines.Add(row); }
        row.Year = model.Year;
        row.Month = model.Month;
        row.Category = model.Category.Trim();
        row.PlannedAmount = model.PlannedAmount;
        row.UpdatedDate = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        return new { id = row.Id };
    }

    public async Task<object> SaveProfitPartnerAsync(SaveProfitSharePartnerViewModel model, CancellationToken cancellationToken = default)
    {
        ProfitSharePartner row;
        if (model.Id is > 0)
            row = await _context.ProfitSharePartners.FirstAsync(p => p.Id == model.Id, cancellationToken);
        else { row = new ProfitSharePartner(); _context.ProfitSharePartners.Add(row); }
        row.Name = model.Name.Trim();
        row.SharePercent = model.SharePercent;
        row.IsActive = model.IsActive;
        row.UpdatedDate = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        if (model.ValidatePercentTotal)
            await EnsureProfitPartnersTotal100Async(cancellationToken);
        await FinancePartnerSetup.SyncFundingShareholdersAsync(_context, cancellationToken);
        return new { id = row.Id };
    }

    private async Task EnsureProfitPartnersTotal100Async(CancellationToken cancellationToken)
    {
        var total = await _context.ProfitSharePartners.AsNoTracking()
            .Where(p => p.IsActive)
            .SumAsync(p => p.SharePercent, cancellationToken);
        if (Math.Abs(total - 100m) > 0.01m)
            throw new InvalidOperationException($"Active partners must add up to 100% (now {total:N2}%).");
    }

    public async Task<object> SaveCustomerAsync(SaveBusinessCustomerViewModel model, CancellationToken cancellationToken = default)
    {
        BusinessCustomer row;
        if (model.Id is > 0)
            row = await _context.BusinessCustomers.FirstAsync(c => c.Id == model.Id, cancellationToken);
        else { row = new BusinessCustomer(); _context.BusinessCustomers.Add(row); }
        row.Name = model.Name.Trim();
        row.Phone = model.Phone;
        row.Place = model.Place;
        row.IsActive = true;
        row.UpdatedDate = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        return new { id = row.Id };
    }

    public async Task<object> ReceiveInvoiceAsync(SettleOpenBalanceViewModel model, CancellationToken cancellationToken = default)
    {
        var row = await _context.CustomerInvoices.FirstOrDefaultAsync(i => i.Id == model.Id, cancellationToken)
            ?? throw new InvalidOperationException("Invoice was not found.");
        var open = Math.Max(0, row.Amount - row.PaidAmount);
        var pay = Math.Min(open, model.Amount);
        if (pay <= 0) throw new InvalidOperationException("Nothing is left to receive on this invoice.");
        if (model.AccountId <= 0) throw new InvalidOperationException("Choose the Cash/Bank account that received the money.");
        row.PaidAmount += pay;
        row.Status = row.PaidAmount >= row.Amount ? InvoiceStatus.Paid : InvoiceStatus.Partial;
        row.UpdatedDate = DateTime.UtcNow;
        _context.LedgerTransactions.Add(new LedgerTransaction
        {
            Date = model.Date == default ? DateOnly.FromDateTime(DateTime.Today) : model.Date,
            Kind = LedgerTransactionKind.InvoicePayment,
            AccountId = model.AccountId,
            Amount = pay,
            Category = "Customer receipt",
            Reference = $"invoice:{row.Id}",
            Notes = "Customer payment · " + row.Description,
            CreatedDate = DateTime.UtcNow,
            UpdatedDate = DateTime.UtcNow
        });
        await _context.SaveChangesAsync(cancellationToken);
        return new { id = row.Id, paid = row.PaidAmount };
    }

    public async Task<object> PayPayableAsync(SettleOpenBalanceViewModel model, CancellationToken cancellationToken = default)
    {
        var row = await _context.SupplierPayables.FirstOrDefaultAsync(p => p.Id == model.Id, cancellationToken)
            ?? throw new InvalidOperationException("Supplier bill was not found.");
        await MonthLockGuard.EnsureEditableAsync(_context, row.Date, cancellationToken);
        var paymentDate = model.Date == default ? DateOnly.FromDateTime(DateTime.Today) : model.Date;
        await MonthLockGuard.EnsureEditableAsync(_context, paymentDate, cancellationToken);
        var open = Math.Max(0, row.Amount - row.PaidAmount);
        var pay = Math.Min(open, model.Amount);
        if (pay <= 0) throw new InvalidOperationException("Nothing is left to pay on this bill.");
        if (model.AccountId <= 0) throw new InvalidOperationException("Choose the Cash/Bank account the payment came from.");
        row.PaidAmount += pay;
        row.Status = row.PaidAmount >= row.Amount ? PayableStatus.Paid : PayableStatus.Partial;
        row.UpdatedDate = DateTime.UtcNow;
        _context.LedgerTransactions.Add(new LedgerTransaction
        {
            Date = model.Date == default ? DateOnly.FromDateTime(DateTime.Today) : model.Date,
            Kind = LedgerTransactionKind.PayablePayment,
            AccountId = model.AccountId,
            Amount = pay,
            Category = "Supplier payment",
            Reference = $"payable:{row.Id}",
            Notes = "Supplier payment · " + row.SupplierName,
            CreatedDate = DateTime.UtcNow,
            UpdatedDate = DateTime.UtcNow
        });
        await _context.SaveChangesAsync(cancellationToken);
        if (string.Equals(row.SourceType, FinanceSourceTypes.EmployeeSalary, StringComparison.Ordinal))
            await EmployeeSalaryPayableSync.SyncAllAsync(_context, cancellationToken);
        return new { id = row.Id, paid = row.PaidAmount };
    }

    public async Task<bool> DeleteInvoiceAsync(int id, CancellationToken cancellationToken = default)
    {
        var row = await _context.CustomerInvoices.FirstOrDefaultAsync(i => i.Id == id, cancellationToken);
        if (row is null) return false;
        _context.CustomerInvoices.Remove(row);
        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> DeletePayableAsync(int id, CancellationToken cancellationToken = default)
    {
        var row = await _context.SupplierPayables.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (row is null) return false;
        await MonthLockGuard.EnsureEditableAsync(_context, row.Date, cancellationToken);
        _context.SupplierPayables.Remove(row);
        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> DeleteTransactionAsync(int id, CancellationToken cancellationToken = default)
    {
        var row = await _context.LedgerTransactions.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (row is null) return false;
        if (!string.IsNullOrWhiteSpace(row.Reference))
            throw new InvalidOperationException("This movement was posted from another record. Change or delete that record instead.");
        await MonthLockGuard.EnsureEditableAsync(_context, row.Date, cancellationToken);
        _context.LedgerTransactions.Remove(row);
        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }

    private static MoneyAccountRowViewModel MapAccountRow(
        MoneyAccount a,
        IReadOnlyDictionary<int, decimal> balances,
        HashSet<int> activity)
    {
        var balance = balances.GetValueOrDefault(a.Id, a.OpeningBalance);
        var hasActivity = activity.Contains(a.Id);
        return new MoneyAccountRowViewModel
        {
            Id = a.Id,
            Name = a.Name,
            Kind = a.Kind.ToString(),
            OpeningBalance = a.OpeningBalance,
            OpeningBalanceLocked = a.OpeningBalanceLocked,
            HasLedgerActivity = hasActivity,
            IsLowBalance = balance < -0.01m,
            IsActive = a.IsActive,
            Balance = balance
        };
    }

    private static HashSet<int> AccountIdsWithActivity(IReadOnlyList<LedgerTransaction> tx)
    {
        var ids = new HashSet<int>();
        foreach (var t in tx)
        {
            if (t.AccountId is int aid and > 0) ids.Add(aid);
            if (t.CounterAccountId is int cid and > 0) ids.Add(cid);
        }
        return ids;
    }

    private async Task<bool> HasLedgerActivityAsync(int accountId, CancellationToken cancellationToken) =>
        await _context.LedgerTransactions.AsNoTracking()
            .AnyAsync(t => t.AccountId == accountId || t.CounterAccountId == accountId, cancellationToken);

    private async Task LockOpeningForAccountsAsync(int? accountId, int? counterAccountId, CancellationToken cancellationToken)
    {
        foreach (var id in new[] { accountId, counterAccountId }.Where(x => x is > 0).Select(x => x!.Value).Distinct())
        {
            var acct = await _context.MoneyAccounts.FirstAsync(a => a.Id == id, cancellationToken);
            if (!acct.OpeningBalanceLocked)
            {
                acct.OpeningBalanceLocked = true;
                acct.UpdatedDate = DateTime.UtcNow;
            }
        }
    }

    private static Dictionary<int, decimal> ComputeBalances(IReadOnlyList<MoneyAccount> accounts, IReadOnlyList<LedgerTransaction> tx)
    {
        var map = accounts.ToDictionary(a => a.Id, a => a.OpeningBalance);
        foreach (var t in tx.OrderBy(x => x.Date))
        {
            if (t.Kind == LedgerTransactionKind.Transfer)
            {
                if (t.AccountId is int from && map.ContainsKey(from)) map[from] -= t.Amount;
                if (t.CounterAccountId is int to && map.ContainsKey(to)) map[to] += t.Amount;
                continue;
            }
            if (t.AccountId is null || !map.ContainsKey(t.AccountId.Value)) continue;
            map[t.AccountId.Value] += t.Kind switch
            {
                LedgerTransactionKind.Income or LedgerTransactionKind.InvoicePayment => t.Amount,
                LedgerTransactionKind.Expense or LedgerTransactionKind.PayablePayment => -t.Amount,
                _ => 0
            };
        }
        return map;
    }

    private static DateTime ParseMonth(string? month)
    {
        if (!string.IsNullOrWhiteSpace(month) && DateTime.TryParse(month + "-01", out var parsed))
            return parsed;
        return DateTime.Today;
    }
}
