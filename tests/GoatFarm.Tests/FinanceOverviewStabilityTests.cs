using GoatFarm.Application.Common;
using GoatFarm.Application.Interfaces;
using GoatFarm.Application.ViewModels.Finance;
using GoatFarm.Domain.Constants;
using GoatFarm.Domain.Entities;
using GoatFarm.Domain.Enums;
using GoatFarm.Infrastructure.Persistence;
using GoatFarm.Infrastructure.Services;
using GoatFarm.Infrastructure.Services.Extended;
using Microsoft.Extensions.Caching.Memory;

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

    [Fact]
    public async Task Dashboard_DoesNotThrow_WithOnlyCapitalGoatPurchaseExpense()
    {
        var db = TestDb.Create();
        db.MoneyAccounts.Add(new MoneyAccount { Name = "Farm Bank", Kind = MoneyAccountKind.Bank, OpeningBalance = 0, IsActive = true });
        db.Expenses.Add(new Expense
        {
            Type = FinanceExpenseRules.GoatPurchaseType,
            Amount = 50_000,
            Date = TestDb.Today,
            Comment = "batch test"
        });
        await db.SaveChangesAsync();

        var goats = TestFarmMetrics.CreateGoatService(db);
        var metrics = TestFarmMetrics.Create(db, goats);
        var feed = new FeedService(db, goats, new MilkService(db), metrics);
        var finance = new FinanceService(db, feed, new MilkService(db), new VaccineService(db));
        var stats = new StatisticsService(
            goats, feed, finance, new MilkService(db), new VaccineService(db),
            new ReminderService(db), new BreedingService(db, goats, feed, metrics),
            new LedgerService(db), new StubApprovalService(), metrics, db,
            new MemoryCache(new MemoryCacheOptions()));

        var dash = await stats.GetDashboardAsync(MonthHelper.CurrentMonthKey());
        Assert.NotNull(dash.HerdStats);
    }

    [Fact]
    public async Task Dashboard_DoesNotThrow_WithLandRentRecurringCost()
    {
        var db = TestDb.Create();
        db.MoneyAccounts.Add(new MoneyAccount { Name = "Farm Bank", Kind = MoneyAccountKind.Bank, OpeningBalance = 0, IsActive = true });
        db.RecurringCosts.Add(new RecurringCost
        {
            Name = "Land rent (cultivated land)",
            Amount = 240_000,
            Period = RecurringCostPeriod.Year
        });
        db.FeedPurchases.Add(new FeedPurchase
        {
            FeedType = FeedTypes.Fodder,
            Kg = 100,
            Amount = 5000,
            PaidAmount = 5000,
            Date = TestDb.Today
        });
        await db.SaveChangesAsync();

        var goats = TestFarmMetrics.CreateGoatService(db);
        var metrics = TestFarmMetrics.Create(db, goats);
        var feed = new FeedService(db, goats, new MilkService(db), metrics);
        var finance = new FinanceService(db, feed, new MilkService(db), new VaccineService(db));
        var stats = new StatisticsService(
            goats, feed, finance, new MilkService(db), new VaccineService(db),
            new ReminderService(db), new BreedingService(db, goats, feed, metrics),
            new LedgerService(db), new StubApprovalService(), metrics, db,
            new MemoryCache(new MemoryCacheOptions()));

        var dash = await stats.GetDashboardAsync(MonthHelper.CurrentMonthKey());
        Assert.True(dash.FeedCostMonthly >= 0);
    }

    [Fact]
    public async Task Dashboard_DoesNotThrow_WithOrphanKiddingRecord()
    {
        var db = TestDb.Create();
        db.MoneyAccounts.Add(new MoneyAccount { Name = "Farm Bank", Kind = MoneyAccountKind.Bank, OpeningBalance = 0, IsActive = true });
        db.KiddingRecords.Add(new KiddingRecord { DoeId = 9_999, KiddingDate = TestDb.Today, LiveKids = 2 });
        await db.SaveChangesAsync();

        var goats = TestFarmMetrics.CreateGoatService(db);
        var metrics = TestFarmMetrics.Create(db, goats);
        var feed = new FeedService(db, goats, new MilkService(db), metrics);
        var finance = new FinanceService(db, feed, new MilkService(db), new VaccineService(db));
        var stats = new StatisticsService(
            goats, feed, finance, new MilkService(db), new VaccineService(db),
            new ReminderService(db), new BreedingService(db, goats, feed, metrics),
            new LedgerService(db), new StubApprovalService(), metrics, db,
            new MemoryCache(new MemoryCacheOptions()));

        var dash = await stats.GetDashboardAsync(MonthHelper.CurrentMonthKey());
        Assert.NotNull(dash.TodayAtFarm);
    }

    [Fact]
    public async Task Dashboard_DoesNotThrow_WithMilkInTankAndMilkNamedProductSale()
    {
        var db = TestDb.Create();
        db.MoneyAccounts.Add(new MoneyAccount { Name = "Farm Bank", Kind = MoneyAccountKind.Bank, OpeningBalance = 0, IsActive = true });
        db.MilkProductions.Add(new MilkProduction { Date = TestDb.Today, Liters = 12 });
        db.ProductSales.Add(new ProductSale
        {
            Date = TestDb.Today,
            ProductName = "Raw milk",
            Qty = 2,
            Rate = 100,
            Amount = 200,
            InvoiceNo = "M-1"
        });
        await db.SaveChangesAsync();

        var goats = TestFarmMetrics.CreateGoatService(db);
        var metrics = TestFarmMetrics.Create(db, goats);
        var feed = new FeedService(db, goats, new MilkService(db), metrics);
        var finance = new FinanceService(db, feed, new MilkService(db), new VaccineService(db));
        var stats = new StatisticsService(
            goats, feed, finance, new MilkService(db), new VaccineService(db),
            new ReminderService(db), new BreedingService(db, goats, feed, metrics),
            new LedgerService(db), new StubApprovalService(), metrics, db,
            new MemoryCache(new MemoryCacheOptions()));

        var dash = await stats.GetDashboardAsync(MonthHelper.CurrentMonthKey());
        Assert.True(dash.LitersLeft > 0 || dash.ProductStockValue >= 0);
    }

    [Fact]
    public async Task FinanceOverview_And_Dashboard_DoNotThrow_WithUnlinkedFundingNullNote()
    {
        var db = TestDb.Create();
        db.MoneyAccounts.Add(new MoneyAccount { Name = "Farm Bank", Kind = MoneyAccountKind.Bank, OpeningBalance = 100_000, IsActive = true });
        db.OwnerInvestments.Add(new OwnerInvestment { Note = "", Amount = 50_000, Date = TestDb.Today });
        db.AppSettings.Add(new AppSetting { Key = FinanceMonthLockService.CashCountSettingKey, Value = "{not valid" });
        await db.SaveChangesAsync();

        var goats = TestFarmMetrics.CreateGoatService(db);
        var metrics = TestFarmMetrics.Create(db, goats);
        var feed = new FeedService(db, goats, new MilkService(db), metrics);
        var finance = new FinanceService(db, feed, new MilkService(db), new VaccineService(db));
        var stats = new StatisticsService(
            goats,
            feed,
            finance,
            new MilkService(db),
            new VaccineService(db),
            new ReminderService(db),
            new BreedingService(db, goats, feed, metrics),
            new LedgerService(db),
            new StubApprovalService(),
            metrics,
            db,
            new MemoryCache(new MemoryCacheOptions()));

        var page = await finance.GetFinancePageAsync("2026-11", FinancePageLoadOptions.Overview);
        var integ = await finance.GetIntegrityCheckAsync();
        var dash = await stats.GetDashboardAsync("2026-11");

        Assert.NotNull(page.BalanceSheet);
        Assert.True(integ.UnlinkedFundingCount >= 1);
        Assert.NotNull(dash.TopAlerts);
    }

    private sealed class StubApprovalService : IApprovalService
    {
        public Task<int> CountPendingAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<Application.ViewModels.Approval.ApprovalPageViewModel> GetPageAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new Application.ViewModels.Approval.ApprovalPageViewModel());
        public Task<Application.ViewModels.Approval.ApprovalRequestViewModel?> SubmitAsync(string module, string actionKey, string payloadJson, string userId, string? userDisplay, CancellationToken cancellationToken = default) =>
            Task.FromResult<Application.ViewModels.Approval.ApprovalRequestViewModel?>(null);
        public Task<bool> ReviewAsync(int id, bool approve, string reviewerId, string? reviewerDisplay, string? note, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);
        public Task<bool> NeedsApprovalAsync(string userId, string role, string action, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);
    }
}