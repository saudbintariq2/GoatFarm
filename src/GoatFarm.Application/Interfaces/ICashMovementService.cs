using GoatFarm.Domain.Enums;

namespace GoatFarm.Application.Interfaces;

/// <summary>
/// Single path for Cash/Bank ledger rows. Every module-generated money movement uses a stable
/// <paramref name="reference"/> (e.g. fin-income:12, fin-expense:8, product_sale:5) so relink cannot
/// create a second row.
/// </summary>
public interface ICashMovementService
{
    Task SyncAsync(
        string reference,
        DateOnly date,
        decimal amount,
        int? accountId,
        LedgerTransactionKind kind,
        string category,
        string? notes,
        CancellationToken cancellationToken = default,
        bool confirmOverdraft = false);

    Task ValidateOutflowAsync(int accountId, decimal amount, bool confirmOverdraft, CancellationToken cancellationToken = default);

    Task RemoveAsync(string reference, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes orphan ledger rows (no fin-* reference) when the proper keyed row already exists.
    /// </summary>
    Task CoalesceDuplicateRowsAsync(CancellationToken cancellationToken = default);
}