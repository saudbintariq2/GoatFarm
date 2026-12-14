using GoatFarm.Application.ViewModels.Finance;
using GoatFarm.Domain.Entities;
using GoatFarm.Infrastructure.Persistence;
using GoatFarm.Infrastructure.Services;

namespace GoatFarm.Tests;

public class FinanceOverviewStabilityTests
{
    private static FinanceService CreateFinance(GoatFarmDbContext db)
    {
        var goats = TestFarmMetrics.CreateGoatService(db);
        var metrics = TestFarmMetrics.Create(db, goats);
        return new FinanceService(db, new FeedService(db, goats, new MilkService(db), metrics), new MilkService(db), new VaccineService(db));
    }

    [Fact]
    public async Task GetFinancePage_Overview_DoesNotThrow_WithOrphanProjectSpend()
    {
        var db = TestDb.Create();
        db.ProjectExpenditures.Add(new ProjectExpenditure
        {
            ProjectId = 999_999,
            Amount = 10_000,
            Date = TestDb.Today,
            Description = "orphan test"
        });
        await db.SaveChangesAsync();
        var svc = CreateFinance(db);

        var page = await svc.GetFinancePageAsync("2026-11", FinancePageLoadOptions.Overview);
        var integ = await svc.GetIntegrityCheckAsync();

        Assert.NotNull(page.BalanceSheet);
        Assert.NotNull(integ.Issues);
    }

    [Fact]
    public async Task GetFinancePage_Overview_DoesNotThrow_WithBadClosedMonthsJson()
    {
        var db = TestDb.Create();
        db.AppSettings.Add(new AppSetting { Key = FinanceMonthLockService.SettingKey, Value = "not-json" });
        await db.SaveChangesAsync();
        var svc = CreateFinance(db);

        var page = await svc.GetFinancePageAsync("2026-12", FinancePageLoadOptions.Overview);
        Assert.Equal("2026-12", page.Month);
        Assert.Empty(page.ClosedFinanceMonths);
    }
}