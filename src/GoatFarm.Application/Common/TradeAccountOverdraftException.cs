namespace GoatFarm.Application.Common;

public sealed class TradeAccountOverdraftException : InvalidOperationException
{
    public TradeAccountOverdraftException(string accountName, decimal projectedBalance)
        : base($"This takes {accountName} to −Rs {Math.Abs(projectedBalance):N0}. Save anyway?")
    {
        ProjectedBalance = projectedBalance;
        AccountName = accountName;
    }

    public decimal ProjectedBalance { get; }
    public string AccountName { get; }
}