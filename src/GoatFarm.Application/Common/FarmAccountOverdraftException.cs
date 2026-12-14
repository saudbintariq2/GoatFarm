namespace GoatFarm.Application.Common;

/// <summary>§5.4 — farm Cash/Bank would go below zero; client may confirm with a reason.</summary>
public sealed class FarmAccountOverdraftException : InvalidOperationException
{
    public FarmAccountOverdraftException(string accountName, decimal projectedBalance)
        : base($"{accountName} would have Rs {projectedBalance:N0} after this payment. Record funding first, or confirm and give a reason.")
    {
        AccountName = accountName;
        ProjectedBalance = projectedBalance;
    }

    public string AccountName { get; }
    public decimal ProjectedBalance { get; }
}