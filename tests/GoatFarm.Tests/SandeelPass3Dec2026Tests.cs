using GoatFarm.Application.ViewModels.Finance;
using GoatFarm.Domain.Entities;
using GoatFarm.Domain.Enums;
using GoatFarm.Infrastructure.Persistence;
using GoatFarm.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace GoatFarm.Tests;

public class SandeelPass3Dec2026Tests
{
    private static FinanceService CreateFinance(GoatFarmDbContext db)
    {
        var goats = TestFarmMetrics.CreateGoatService(db);
        var metrics = TestFarmMetrics.Create(db, goats);
        return new FinanceService(db, new FeedService(db, goats, new MilkService(db), metrics), new MilkService(db), new VaccineService(db));
    }

    [Fact]
    public async Task CloseMonth_RequiresCashCount_S6()
    {
        var db = TestDb.Create();
        var svc = CreateFinance(db);
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CloseFinanceMonthAsync("2026-11"));
    }

    [Fact]
    public async Task MonthLock_BlocksExpenseEdit_S6()
    {
        var db = TestDb.Create();
        db.MoneyAccounts.Add(new MoneyAccount { Name = "Farm Cash", Kind = MoneyAccountKind.Cash, IsActive = true, OpeningBalance = 10_000 });
        await db.SaveChangesAsync();
        var cash = await db.MoneyAccounts.SingleAsync();
        var svc = CreateFinance(db);
        var exp = await svc.AddExpenseAsync(new CreateExpenseViewModel
        {
            Type = "Utilities",
            Amount = 100,
            Date = new DateOnly(2026, 11, 5),
            AccountId = cash.Id
        });
        var locks = new FinanceMonthLockService(db);
        await locks.SaveCashCountAsync("2026-11", new FinanceMonthCashCount
        {
            FarmCashCounted = 9_900,
            BankStatementBalance = 0
        });
        await locks.CloseMonthAsync("2026-11");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.UpdateExpenseAsync(exp.Id, new CreateExpenseViewModel
            {
                Type = "Utilities",
                Amount = 120,
                Date = exp.Date,
                AccountId = cash.Id
            }));
    }

    [Fact]
    public async Task PartnerWithdrawal_PostsExpenseNotPnl()
    {
        var db = TestDb.Create();
        db.MoneyAccounts.Add(new MoneyAccount { Name = "Farm Cash", Kind = MoneyAccountKind.Cash, IsActive = true, OpeningBalance = 50_000 });
        await db.SaveChangesAsync();
        var cash = await db.MoneyAccounts.SingleAsync();
        var svc = CreateFinance(db);
        await svc.AddPartnerWithdrawalAsync(new CreatePartnerWithdrawalViewModel
        {
            Partner = "Shazib",
            Amount = 5000,
            Date = TestDb.Today,
            AccountId = cash.Id,
            Note = "test"
        });
        var exp = await db.Expenses.SingleAsync();
        Assert.Equal("Partner withdrawal", exp.Type);
        var pnl = await svc.GetStatementAsync(TestDb.Today.AddDays(-30), TestDb.Today);
        Assert.DoesNotContain(pnl.ExpenseLines, l => l.Label.Contains("Partner withdrawal", StringComparison.OrdinalIgnoreCase));
    }
}