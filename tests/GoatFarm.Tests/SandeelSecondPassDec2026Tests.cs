using GoatFarm.Application.Common;
using GoatFarm.Application.ViewModels.Goats;
using GoatFarm.Domain.Entities;
using GoatFarm.Domain.Enums;
using GoatFarm.Infrastructure.Persistence;
using GoatFarm.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace GoatFarm.Tests;

public class SandeelSecondPassDec2026Tests
{
    [Fact]
    public void PregnancyRate_OpenWithScanKids_WithoutConfirm_NotPregnant()
    {
        var events = new[]
        {
            new BreedingEvent
            {
                DoeId = 1,
                MatedDate = new DateOnly(2026, 6, 1),
                Outcome = BreedingOutcome.Open,
                ScanKids = 2,
                Id = 1
            },
            new BreedingEvent
            {
                DoeId = 2,
                MatedDate = new DateOnly(2026, 6, 1),
                Outcome = BreedingOutcome.ConfirmedPregnant,
                Id = 2
            },
            new BreedingEvent
            {
                DoeId = 3,
                MatedDate = new DateOnly(2026, 6, 1),
                Outcome = BreedingOutcome.Empty,
                Id = 3
            }
        };

        var rate = PregnancyRateCalculator.Compute(events);
        Assert.Equal(2, rate.Scanned);
        Assert.Equal(1, rate.Pregnant);
        Assert.Equal(50, rate.Rate);
    }

    [Fact]
    public void PregnancyRate_AbortedCountsAsScanned_NotPregnant()
    {
        var events = new[]
        {
            new BreedingEvent
            {
                DoeId = 1,
                MatedDate = new DateOnly(2026, 1, 1),
                Outcome = BreedingOutcome.Aborted,
                Id = 1
            },
            new BreedingEvent
            {
                DoeId = 2,
                MatedDate = new DateOnly(2026, 1, 1),
                Outcome = BreedingOutcome.ConfirmedPregnant,
                Id = 2
            }
        };

        var rate = PregnancyRateCalculator.Compute(events);
        Assert.Equal(2, rate.Scanned);
        Assert.Equal(1, rate.Pregnant);
        Assert.Equal(50, rate.Rate);
    }

    [Fact]
    public void FinanceBudgetCategories_NormalizesVaccineLines()
    {
        Assert.Equal("Vaccines & medicine", FinanceBudgetCategories.Normalize("Vaccines"));
        Assert.Equal("Feed bought", FinanceBudgetCategories.Normalize("Green fodder"));
    }

    [Fact]
    public async Task RecordSale_PostsCostOfGoatsSold_WhenBoughtGoatHasPrice()
    {
        var db = TestDb.Create();
        db.MoneyAccounts.Add(new MoneyAccount { Name = "Cash", Kind = MoneyAccountKind.Cash, IsActive = true });
        await db.SaveChangesAsync();
        var cash = await db.MoneyAccounts.SingleAsync();
        db.Goats.Add(new Goat
        {
            Tag = "S-77",
            Gender = GoatGender.Female,
            Status = GoatStatus.Milking,
            Source = GoatSource.Bought,
            PurchasePrice = 40_000,
            EventDate = TestDb.Today
        });
        await db.SaveChangesAsync();

        var svc = TestFarmMetrics.CreateGoatService(db);
        var result = await svc.RecordSaleAsync(new RecordSaleViewModel
        {
            Tag = "S-77",
            Date = TestDb.Today,
            Price = 55_000,
            AccountId = cash.Id
        });

        Assert.True(result.Success);
        var cogs = await db.Expenses.SingleAsync(e => e.Type == FinanceExpenseRules.CostOfGoatsSoldType);
        Assert.Equal(40_000, cogs.Amount);
    }

    [Fact]
    public async Task HerdBuildupFilter_CountsOnlyGoatsInFlushingGroup()
    {
        var db = TestDb.Create();
        var flushing = new CustomFeedingGroup { Name = FlushingFeedHelper.GroupName, MixKgPerDay = 0.6m };
        var other = new CustomFeedingGroup { Name = "Milking", MixKgPerDay = 0.3m };
        db.CustomFeedingGroups.AddRange(flushing, other);
        await db.SaveChangesAsync();

        db.Goats.AddRange(
            new Goat
            {
                Tag = "F-1",
                Gender = GoatGender.Female,
                Status = GoatStatus.Dry,
                NextCrossDate = TestDb.Today.AddDays(20),
                CustomFeedingGroupId = flushing.Id
            },
            new Goat
            {
                Tag = "F-2",
                Gender = GoatGender.Female,
                Status = GoatStatus.Dry,
                NextCrossDate = TestDb.Today.AddDays(5),
                CustomFeedingGroupId = other.Id
            });
        await db.SaveChangesAsync();

        var svc = TestFarmMetrics.CreateGoatService(db);
        var page = await svc.GetHerdPageAsync("buildup");
        Assert.Equal(1, page.Pagination.TotalItems);
        Assert.Equal("F-1", page.Goats[0].Tag);
    }
}