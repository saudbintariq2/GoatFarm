using GoatFarm.Application.Common;
using GoatFarm.Application.ViewModels.Finance;
using GoatFarm.Domain.Entities;
using GoatFarm.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace GoatFarm.Infrastructure.Services;

public partial class FinanceService
{
    private FinanceMonthLockService MonthLocks => new(_context);

    public async Task<ExpenseViewModel> AddPartnerWithdrawalAsync(
        CreatePartnerWithdrawalViewModel model,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(model.Partner))
            throw new InvalidOperationException("Choose the partner receiving the withdrawal.");
        EnsureMoneyAccount(model.AccountId);
        await MonthLocks.EnsureEditableAsync(model.Date, cancellationToken);

        var partner = model.Partner.Trim();
        var entity = new Expense
        {
            Type = FinanceExpenseRules.PartnerWithdrawalType,
            Amount = model.Amount,
            Date = model.Date,
            Comment = $"{partner} · {model.Note?.Trim() ?? "profit paid out"}"
        };
        _context.Expenses.Add(entity);
        await _context.SaveChangesAsync(cancellationToken);
        EnsureOverdraftReason(model.ConfirmOverdraft, model.OverdraftReason);
        await SyncCashMovementAsync(
            $"fin-expense:{entity.Id}",
            entity.Date,
            entity.Amount,
            model.AccountId,
            LedgerTransactionKind.Expense,
            FinanceExpenseRules.PartnerWithdrawalType,
            entity.Comment,
            cancellationToken,
            model.ConfirmOverdraft);
        await _context.SaveChangesAsync(cancellationToken);
        return new ExpenseViewModel
        {
            Id = entity.Id,
            Type = entity.Type,
            Amount = entity.Amount,
            Date = entity.Date,
            Comment = entity.Comment,
            AccountId = model.AccountId
        };
    }

    public async Task<IReadOnlyList<string>> GetClosedFinanceMonthsAsync(CancellationToken cancellationToken = default) =>
        (await MonthLocks.LoadClosedMonthsAsync(cancellationToken)).OrderBy(m => m).ToList();

    public async Task<IReadOnlyList<string>> GetActiveFundingPartnerNamesAsync(CancellationToken cancellationToken = default) =>
        await _context.ProfitSharePartners.AsNoTracking()
            .Where(p => p.IsActive)
            .OrderBy(p => p.Name)
            .Select(p => p.Name)
            .ToListAsync(cancellationToken);

    public Task CloseFinanceMonthAsync(string monthKey, CancellationToken cancellationToken = default) =>
        CloseFinanceMonthAsync(new CloseFinanceMonthRequest { Month = monthKey }, cancellationToken);

    public async Task CloseFinanceMonthAsync(CloseFinanceMonthRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Month))
            throw new InvalidOperationException("Choose a month to close.");
        var integrity = await GetIntegrityCheckAsync(cancellationToken);
        if (integrity.CriticalCount > 0)
            throw new InvalidOperationException("Fix critical integrity issues before closing the month.");
        var month = request.Month.Trim();
        await SaveMonthlyCashCountAsync(new SaveMonthlyCashCountViewModel
        {
            Month = month,
            FarmCashCounted = request.FarmCashCounted,
            BankStatementBalance = request.BankStatementBalance,
            Note = request.Note?.Trim()
        }, cancellationToken);
        var cashCount = await BuildMonthlyCashCountAsync(month, cancellationToken);
        if (Math.Abs(cashCount.CashVariance) > 1m || Math.Abs(cashCount.BankVariance) > 1m)
            throw new InvalidOperationException(
                "Cash count must match the books (variance Rs 0) before closing. Post an adjustment or re-count.");
        await MonthLocks.CloseMonthAsync(month, cancellationToken);
        var closed = await MonthLocks.LoadClosedMonthsAsync(cancellationToken);
        if (!closed.Contains(month))
            throw new InvalidOperationException("Month close did not save. Try again or contact support.");
    }

    public async Task SaveMonthlyCashCountAsync(SaveMonthlyCashCountViewModel model, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(model.Month))
            throw new InvalidOperationException("Choose a month.");
        await MonthLocks.EnsureEditableAsync(
            DateOnly.Parse(model.Month.Trim() + "-01"),
            cancellationToken);
        await MonthLocks.SaveCashCountAsync(model.Month.Trim(), new FinanceMonthCashCount
        {
            FarmCashCounted = model.FarmCashCounted,
            BankStatementBalance = model.BankStatementBalance,
            Note = model.Note?.Trim()
        }, cancellationToken);
    }

    public async Task<MonthlyCashCountViewModel> BuildMonthlyCashCountAsync(string month, CancellationToken cancellationToken = default)
    {
        var saved = await MonthLocks.GetCashCountAsync(month, cancellationToken);
        var (_, monthEndExclusive) = MonthHelper.GetMonthRange(month);
        var (cashBook, bankBook) = await FarmCashBankBookBalancesAsOfAsync(monthEndExclusive, cancellationToken);
        return new MonthlyCashCountViewModel
        {
            FarmCashCounted = saved?.FarmCashCounted ?? 0,
            BankStatementBalance = saved?.BankStatementBalance ?? 0,
            CashBookBalance = cashBook,
            BankBookBalance = bankBook,
            CashVariance = (saved?.FarmCashCounted ?? 0) - cashBook,
            BankVariance = (saved?.BankStatementBalance ?? 0) - bankBook,
            Note = saved?.Note
        };
    }

    private Task<(decimal Cash, decimal Bank)> FarmCashBankBookBalancesAsync(CancellationToken cancellationToken) =>
        FarmCashBankBookBalancesAsOfAsync(DateOnly.MaxValue, cancellationToken);

    private async Task<(decimal Cash, decimal Bank)> FarmCashBankBookBalancesAsOfAsync(
        DateOnly endExclusive,
        CancellationToken cancellationToken)
    {
        var accounts = await _context.MoneyAccounts.AsNoTracking().Where(a => a.IsActive).ToListAsync(cancellationToken);
        if (accounts.Count == 0) return (0, 0);
        var ids = accounts.Select(a => a.Id).ToHashSet();
        var balances = accounts.ToDictionary(a => a.Id, a => a.OpeningBalance);
        var tx = await _context.LedgerTransactions.AsNoTracking()
            .Where(t => t.Date < endExclusive
                        && ((t.AccountId != null && ids.Contains(t.AccountId.Value))
                            || (t.CounterAccountId != null && ids.Contains(t.CounterAccountId.Value))))
            .ToListAsync(cancellationToken);
        foreach (var t in tx)
        {
            if (t.Kind == LedgerTransactionKind.Transfer)
            {
                if (t.AccountId is > 0 && balances.ContainsKey(t.AccountId.Value)) balances[t.AccountId.Value] -= t.Amount;
                if (t.CounterAccountId is > 0 && balances.ContainsKey(t.CounterAccountId.Value))
                    balances[t.CounterAccountId.Value] += t.Amount;
                continue;
            }

            if (t.AccountId is not > 0 || !balances.ContainsKey(t.AccountId.Value)) continue;
            balances[t.AccountId.Value] += t.Kind is LedgerTransactionKind.Income or LedgerTransactionKind.InvoicePayment
                ? t.Amount
                : -t.Amount;
        }

        decimal cash = accounts.Where(a => a.Kind == MoneyAccountKind.Cash).Sum(a => balances[a.Id]);
        decimal bank = accounts.Where(a => a.Kind == MoneyAccountKind.Bank).Sum(a => balances[a.Id]);
        return (cash, bank);
    }

    public Task ReopenFinanceMonthAsync(string monthKey, CancellationToken cancellationToken = default) =>
        MonthLocks.ReopenMonthAsync(monthKey, cancellationToken);

    public Task<IReadOnlyList<PartnerEquityRowViewModel>> GetPartnerEquityRowsAsync(
        decimal monthProfit,
        CancellationToken cancellationToken = default) =>
        BuildPartnerEquityAsync(monthProfit, cancellationToken);

    public async Task<IReadOnlyList<PartnerEquityRowViewModel>> BuildPartnerEquityAsync(
        decimal monthProfit,
        CancellationToken cancellationToken = default)
    {
        var partners = await _context.ProfitSharePartners.AsNoTracking()
            .Where(p => p.IsActive)
            .OrderBy(p => p.Name)
            .ToListAsync(cancellationToken);
        var funding = await _context.OwnerInvestments.AsNoTracking().ToListAsync(cancellationToken);
        var withdrawals = await _context.Expenses.AsNoTracking()
            .Where(e => e.Type == FinanceExpenseRules.PartnerWithdrawalType)
            .ToListAsync(cancellationToken);

        static string? PartnerFromNote(string? note)
        {
            if (string.IsNullOrWhiteSpace(note)) return null;
            var idx = note.IndexOf('·');
            return (idx > 0 ? note[..idx] : note).Trim();
        }

        var cumulativeProfit = await GetCumulativeProfitAsync(cancellationToken);
        var rows = new List<PartnerEquityRowViewModel>();
        foreach (var p in partners)
        {
            var funded = funding.Where(o => string.Equals(PartnerFromNote(o.Note), p.Name, StringComparison.OrdinalIgnoreCase))
                .Sum(o => o.Amount);
            var withdrawn = withdrawals.Where(w =>
                    string.Equals(PartnerFromNote(w.Comment), p.Name, StringComparison.OrdinalIgnoreCase))
                .Sum(w => w.Amount);
            var profitShare = monthProfit * (p.SharePercent / 100m);
            var profitAllTime = cumulativeProfit * (p.SharePercent / 100m);
            rows.Add(new PartnerEquityRowViewModel
            {
                Name = p.Name,
                SharePercent = p.SharePercent,
                TotalFunded = funded,
                TotalWithdrawn = withdrawn,
                ProfitThisMonth = profitShare,
                ProfitAllTime = profitAllTime,
                Balance = funded + profitAllTime - withdrawn
            });
        }

        return rows;
    }
}