using GoatFarm.Application.Interfaces;
using GoatFarm.Domain.Constants;
using GoatFarm.Domain.Entities;
using GoatFarm.Domain.Enums;
using GoatFarm.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoatFarm.Infrastructure.Services;

public class CashMovementService : ICashMovementService
{
    private readonly GoatFarmDbContext _context;

    public CashMovementService(GoatFarmDbContext context) => _context = context;

    public async Task SyncAsync(
        string reference,
        DateOnly date,
        decimal amount,
        int? accountId,
        LedgerTransactionKind kind,
        string category,
        string? notes,
        CancellationToken cancellationToken = default)
    {
        var existing = await _context.LedgerTransactions
            .FirstOrDefaultAsync(t => t.Reference == reference, cancellationToken);
        if (accountId is null or <= 0 || amount <= 0)
        {
            if (existing is not null) _context.LedgerTransactions.Remove(existing);
            return;
        }

        var account = await _context.MoneyAccounts
                .FirstOrDefaultAsync(a => a.Id == accountId && a.IsActive, cancellationToken)
            ?? throw new InvalidOperationException("Selected Cash/Bank account was not found. Add it under Bank & Cash.");

        if (kind is LedgerTransactionKind.Expense or LedgerTransactionKind.PayablePayment)
        {
            var balance = await AccountBalanceAsync(account.Id, cancellationToken);
            var already = existing is not null && existing.AccountId == account.Id && existing.Kind == kind
                ? existing.Amount
                : 0;
            if (amount > balance + already)
                throw new InvalidOperationException(
                    $"Insufficient balance in {account.Name}. Available: {balance + already:N0}.");
        }

        if (existing is null)
        {
            existing = new LedgerTransaction { Reference = reference, CreatedDate = DateTime.UtcNow };
            _context.LedgerTransactions.Add(existing);
        }

        existing.Date = date;
        existing.Kind = kind;
        existing.AccountId = account.Id;
        existing.Amount = amount;
        existing.Category = category;
        existing.Notes = string.IsNullOrWhiteSpace(notes) ? category : notes;
        existing.UpdatedDate = DateTime.UtcNow;
        if (!account.OpeningBalanceLocked)
        {
            account.OpeningBalanceLocked = true;
            account.UpdatedDate = DateTime.UtcNow;
        }
    }

    public async Task RemoveAsync(string reference, CancellationToken cancellationToken = default)
    {
        var existing = await _context.LedgerTransactions
            .FirstOrDefaultAsync(t => t.Reference == reference, cancellationToken);
        if (existing is not null) _context.LedgerTransactions.Remove(existing);
    }

    public async Task CoalesceDuplicateRowsAsync(CancellationToken cancellationToken = default)
    {
        var keyed = await _context.LedgerTransactions
            .Where(t => t.Reference != null && t.Reference.StartsWith("fin-"))
            .Select(t => new { t.Reference, t.Id })
            .ToListAsync(cancellationToken);
        var keyedRefs = keyed.Select(k => k.Reference!).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var orphans = await _context.LedgerTransactions
            .Where(t => t.Reference == null
                        || (t.Reference != null
                            && !t.Reference.StartsWith("fin-")
                            && !t.Reference.StartsWith("product_sale:")
                            && !t.Reference.StartsWith("feed_purchase:")
                            && !t.Reference.StartsWith("vaccine_purchase:")
                            && (t.Kind == LedgerTransactionKind.Income || t.Kind == LedgerTransactionKind.Expense)))
            .ToListAsync(cancellationToken);

        foreach (var o in orphans)
        {
            if (o.Kind is not (LedgerTransactionKind.Income or LedgerTransactionKind.Expense)) continue;

            int? incomeId = null;
            if (o.Reference?.StartsWith("fin-income:", StringComparison.OrdinalIgnoreCase) == true
                && int.TryParse(o.Reference["fin-income:".Length..], out var parsed))
                incomeId = parsed;

            if (incomeId is null && o.Notes?.Contains("Live goat sale", StringComparison.OrdinalIgnoreCase) == true)
            {
                var sale = await _context.GoatSales.AsNoTracking()
                    .Where(s => s.IncomeId != null)
                    .OrderByDescending(s => s.Id)
                    .FirstOrDefaultAsync(
                        s => s.Price == o.Amount && s.Date == o.Date, cancellationToken);
                incomeId = sale?.IncomeId;
            }

            if (incomeId is > 0)
            {
                var proper = $"fin-income:{incomeId}";
                if (keyedRefs.Contains(proper))
                {
                    _context.LedgerTransactions.Remove(o);
                    continue;
                }

                o.Reference = proper;
                keyedRefs.Add(proper);
                continue;
            }

            if (o.Kind == LedgerTransactionKind.Expense
                && o.Notes?.Contains("Transport", StringComparison.OrdinalIgnoreCase) == true)
            {
                var expense = await _context.Expenses.AsNoTracking()
                    .Where(e => e.SourceType == FinanceSourceTypes.Transport && e.Amount == o.Amount && e.Date == o.Date)
                    .Select(e => e.Id)
                    .FirstOrDefaultAsync(cancellationToken);
                if (expense > 0)
                {
                    var proper = $"fin-expense:{expense}";
                    if (keyedRefs.Contains(proper))
                        _context.LedgerTransactions.Remove(o);
                    else if (string.IsNullOrEmpty(o.Reference) || !o.Reference.StartsWith("fin-expense:", StringComparison.Ordinal))
                        o.Reference = proper;
                }
            }
        }

        await _context.SaveChangesAsync(cancellationToken);
    }

    private async Task<decimal> AccountBalanceAsync(int accountId, CancellationToken cancellationToken)
    {
        var opening = await _context.MoneyAccounts.AsNoTracking()
            .Where(a => a.Id == accountId)
            .Select(a => a.OpeningBalance)
            .FirstAsync(cancellationToken);
        var tx = await _context.LedgerTransactions.AsNoTracking()
            .Where(t => t.AccountId == accountId || t.CounterAccountId == accountId)
            .ToListAsync(cancellationToken);
        var balance = opening;
        foreach (var t in tx)
        {
            if (t.Kind == LedgerTransactionKind.Transfer)
            {
                if (t.AccountId == accountId) balance -= t.Amount;
                if (t.CounterAccountId == accountId) balance += t.Amount;
            }
            else if (t.AccountId == accountId)
            {
                balance += t.Kind is LedgerTransactionKind.Income or LedgerTransactionKind.InvoicePayment
                    ? t.Amount
                    : -t.Amount;
            }
        }

        return balance;
    }
}