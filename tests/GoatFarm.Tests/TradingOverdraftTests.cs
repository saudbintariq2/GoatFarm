using GoatFarm.Application.ViewModels.Trading;
using GoatFarm.Domain.Enums;
using GoatFarm.Infrastructure.Persistence;
using GoatFarm.Infrastructure.Services.Extended;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace GoatFarm.Tests;

public class TradingOverdraftTests
{
    private static IConfiguration DeviceConfig() =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ApplicationSettings:DeviceCode"] = "K7Q"
        }).Build();

    [Fact]
    public async Task PaymentOut_BelowZero_RequiresConfirmation()
    {
        var db = TestDb.Create();
        var svc = new TradingService(db, DeviceConfig());
        await svc.EnsureSeededAsync();
        var acct = await db.TradeAccounts.FirstAsync(a => a.Type == TradeAccountType.Bank);
        acct.OpeningBalance = 100;
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<Application.Common.TradeAccountOverdraftException>(() =>
            svc.SaveEntryAsync(new SaveTradeEntryViewModel
            {
                Type = "pay",
                Date = TestDb.Today,
                AccountId = acct.Id,
                Amount = 500,
                Paid = 500
            }));

        await svc.SaveEntryAsync(new SaveTradeEntryViewModel
        {
            Type = "pay",
            Date = TestDb.Today,
            AccountId = acct.Id,
            Amount = 500,
            Paid = 500,
            ConfirmOverdraft = true
        });
        Assert.Equal(1, await db.TradeEntries.CountAsync(e => !e.IsCancelled && e.Type == TradeEntryType.PaymentOut));
    }
}