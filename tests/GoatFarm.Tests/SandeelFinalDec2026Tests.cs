using GoatFarm.Application.ViewModels.Goats;
using GoatFarm.Domain.Entities;
using GoatFarm.Domain.Enums;
using GoatFarm.Infrastructure.Persistence;
using GoatFarm.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace GoatFarm.Tests;

public class SandeelFinalDec2026Tests
{
    private static FinanceService CreateFinance(GoatFarmDbContext db)
    {
        var goats = TestFarmMetrics.CreateGoatService(db);
        var metrics = TestFarmMetrics.Create(db, goats);
        return new FinanceService(db, new FeedService(db, goats, new MilkService(db), metrics), new MilkService(db), new VaccineService(db));
    }

    [Fact]
    public async Task BatchGoatPurchase_OnePayment_TwoGoats_S14()
    {
        var db = TestDb.Create();
        db.MoneyAccounts.Add(new MoneyAccount { Name = "Farm Cash", Kind = MoneyAccountKind.Cash, IsActive = true, OpeningBalance = 200_000 });
        await db.SaveChangesAsync();
        var cash = await db.MoneyAccounts.SingleAsync();
        var goats = TestFarmMetrics.CreateGoatService(db);

        await goats.CreateAsync(new CreateGoatViewModel
        {
            Tag = "B-1",
            Breed = "Tedda",
            Gender = GoatGender.Female,
            Status = GoatStatus.Dry,
            Source = GoatSource.Bought,
            PurchasePrice = 50_000,
            EventDate = TestDb.Today,
            PurchasePayment = "farm_account",
            PurchaseReceiptRef = "INV-99",
            PurchaseBatchPaymentTotal = 90_000,
            PaidFromAccountId = cash.Id
        });

        await goats.CreateAsync(new CreateGoatViewModel
        {
            Tag = "B-2",
            Breed = "Tedda",
            Gender = GoatGender.Female,
            Status = GoatStatus.Dry,
            Source = GoatSource.Bought,
            PurchasePrice = 40_000,
            EventDate = TestDb.Today,
            PurchasePayment = "batch_share",
            PurchaseReceiptRef = "INV-99"
        });

        var expenses = await db.Expenses.Where(e => e.SourceType == Domain.Constants.FinanceSourceTypes.GoatPurchaseBatch).ToListAsync();
        Assert.Single(expenses);
        Assert.Equal(90_000, expenses[0].Amount);
        Assert.Equal(2, await db.Goats.CountAsync());
    }
}