using GoatFarm.Application.Common;
using GoatFarm.Application.ViewModels.Finance;
using GoatFarm.Application.ViewModels.Goats;
using GoatFarm.Domain.Entities;
using GoatFarm.Domain.Enums;
using GoatFarm.Infrastructure.Persistence;
using GoatFarm.Application.ViewModels.Ledger;
using GoatFarm.Infrastructure.Services;
using GoatFarm.Infrastructure.Services.Extended;
using Microsoft.EntityFrameworkCore;

namespace GoatFarm.Tests;

/// <summary>Sandeel pending fixes — 16 Dec 2026.</summary>
public class SandeelPendingDec2026Tests
{
    private static FinanceService CreateFinance(GoatFarmDbContext db)
    {
        var goats = TestFarmMetrics.CreateGoatService(db);
        var metrics = TestFarmMetrics.Create(db, goats);
        return new FinanceService(db, new FeedService(db, goats, new MilkService(db), metrics), new MilkService(db), new VaccineService(db));
    }

    [Fact]
    public void Repeat_AllGoats_UnknownAgeBoughtGoat_DueNow()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var bought = new Goat
        {
            Tag = "D-101",
            Status = GoatStatus.Dry,
            Gender = GoatGender.Female,
            Source = GoatSource.Bought,
            EventDate = today.AddDays(-30)
        };
        var ppr = new Vaccine
        {
            Name = "PPR",
            Scope = VaccineScope.All,
            RuleType = VaccineRuleType.Repeat,
            Months = 12,
            MinAgeDays = 120
        };

        var next = VaccineDueHelper.NextDue(bought, ppr, [], DaysUntil);
        Assert.NotNull(next);
        Assert.True(next!.Value.Days <= 0);
    }

    [Fact]
    public async Task AllTimePnl_IncludesCurrentMonthSalaryAccrual_WhenNoSyncedBill()
    {
        var db = TestDb.Create();
        db.Employees.Add(new Employee
        {
            Name = "TEST Worker",
            MonthlySalary = 30_000,
            StartDate = new DateOnly(2026, 11, 1)
        });
        db.Expenses.Add(new Expense { Type = "Utilities", Amount = 100, Date = TestDb.Today });
        await db.SaveChangesAsync();

        var finance = CreateFinance(db);
        var monthStart = new DateOnly(TestDb.Today.Year, TestDb.Today.Month, 1);
        var monthStmt = await finance.GetStatementAsync(monthStart, TestDb.Today);
        var allTime = await finance.GetStatementAsync(monthStart, TestDb.Today);

        Assert.Contains(monthStmt.ExpenseLines, l => l.Label == "Salaries" && l.Amount == 30_000);
        Assert.Equal(monthStmt.Expense, allTime.Expense);
        var integ = await finance.GetIntegrityCheckAsync();
        Assert.Equal(integ.StatementProfitAllTime, integ.BalanceSheetCumulativeProfit);
    }

    [Fact]
    public async Task LegacyFunding_Heal_MapsShareholdersAndSplitsOpeningHerd()
    {
        var db = TestDb.Create();
        db.ProfitSharePartners.AddRange(
            new ProfitSharePartner { Name = "Shazib", SharePercent = 40, IsActive = true },
            new ProfitSharePartner { Name = "Ishtiaq", SharePercent = 40, IsActive = true },
            new ProfitSharePartner { Name = "Ummar", SharePercent = 20, IsActive = true });
        db.OwnerInvestments.AddRange(
            new OwnerInvestment { Note = "Shareholder 1 · Capital investment · TEST", Amount = 100, Date = TestDb.Today },
            new OwnerInvestment { Note = "Opening herd · Livestock contribution (non-cash)", Amount = 1000, Date = TestDb.Today, IsNonCash = true });
        await db.SaveChangesAsync();

        await FinanceLegacyPartnerHeal.HealAsync(db);

        var notes = await db.OwnerInvestments.AsNoTracking().Select(o => o.Note).ToListAsync();
        Assert.Contains(notes, n => n != null && n.StartsWith("Shazib · Capital"));
        Assert.DoesNotContain(notes, n => n != null && n.Contains("Shareholder 1"));
        Assert.Equal(3, notes.Count(n => n != null && n.Contains("Opening herd")));
        Assert.Equal(1100, await db.OwnerInvestments.SumAsync(o => o.Amount));
    }

    [Fact]
    public async Task CloseMonth_Persists_InAppSettings()
    {
        var db = TestDb.Create();
        db.MoneyAccounts.Add(new MoneyAccount { Name = "Farm Cash", Kind = MoneyAccountKind.Cash, IsActive = true, OpeningBalance = 0 });
        await db.SaveChangesAsync();
        var finance = CreateFinance(db);
        var integ = await finance.GetIntegrityCheckAsync();
        Assert.Equal(0, integ.CriticalCount);
        var month = "2026-11";
        var books = await finance.BuildMonthlyCashCountAsync(month);
        await finance.CloseFinanceMonthAsync(new CloseFinanceMonthRequest
        {
            Month = month,
            FarmCashCounted = books.CashBookBalance,
            BankStatementBalance = books.BankBookBalance
        });
        var closed = await finance.GetClosedFinanceMonthsAsync();
        Assert.Contains(month, closed);
        var setting = await db.AppSettings.SingleAsync(s => s.Key == FinanceMonthLockService.SettingKey);
        Assert.Contains("2026-11", setting.Value);
    }

    [Fact]
    public async Task ClosedMonth_BlocksGoatSale()
    {
        var db = TestDb.Create();
        db.MoneyAccounts.Add(new MoneyAccount { Name = "Farm Cash", Kind = MoneyAccountKind.Cash, IsActive = true, OpeningBalance = 50_000 });
        db.Goats.Add(new Goat { Tag = "X-1", Gender = GoatGender.Female, Status = GoatStatus.Dry, Source = GoatSource.Born, EventDate = new DateOnly(2026, 11, 1) });
        await db.SaveChangesAsync();
        var cash = await db.MoneyAccounts.SingleAsync();
        var goats = TestFarmMetrics.CreateGoatService(db);
        var locks = new FinanceMonthLockService(db);
        await locks.SaveCashCountAsync("2026-11", new FinanceMonthCashCount { FarmCashCounted = 50_000, BankStatementBalance = 0 });
        await locks.CloseMonthAsync("2026-11");
        var sale = await goats.RecordSaleAsync(new RecordSaleViewModel
        {
            Tag = "X-1",
            Date = new DateOnly(2026, 11, 15),
            Price = 10_000,
            AccountId = cash.Id
        });
        Assert.False(sale.Success);
        Assert.Contains("closed", sale.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Overview_RunningCosts_ExcludeCostOfGoatsSold()
    {
        var db = TestDb.Create();
        db.MoneyAccounts.Add(new MoneyAccount { Name = "Cash", Kind = MoneyAccountKind.Cash, IsActive = true });
        db.Expenses.Add(new Expense { Type = "Utilities", Amount = 39_077, Date = TestDb.Today });
        db.Expenses.Add(new Expense { Type = FinanceExpenseRules.CostOfGoatsSoldType, Amount = 55_000, Date = TestDb.Today });
        await db.SaveChangesAsync();
        var finance = CreateFinance(db);
        var month = MonthHelper.CurrentMonthKey();
        var page = await finance.GetFinancePageAsync(month, FinancePageLoadOptions.Overview);
        Assert.Equal(39_077, page.DisplayRunningExpense);
        Assert.Equal(55_000, page.CostOfGoatsSoldMonthly);
        Assert.Equal(94_077, page.DisplayExpense);
    }

    [Fact]
    public async Task ProfitPartners_StartupHeal_RemovesBlankRows_AndSeedsSandeelDefaults()
    {
        var db = TestDb.Create();
        db.ProfitSharePartners.Add(new ProfitSharePartner { Name = "", SharePercent = 0, IsActive = false });
        await db.SaveChangesAsync();

        await FinancePartnerSetup.EnsureValidProfitPartnersOnStartupAsync(db);

        var active = await db.ProfitSharePartners.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.Name).ToListAsync();
        Assert.Equal(3, active.Count);
        Assert.Equal(100m, active.Sum(p => p.SharePercent));
    }

    [Fact]
    public async Task DeletePayable_BlockedWhenBillMonthClosed()
    {
        var db = TestDb.Create();
        db.AppSettings.Add(new AppSetting { Key = "Finance.ClosedMonths", Value = "[\"2026-11\"]" });
        var bill = new SupplierPayable
        {
            SupplierName = "TEST",
            Date = new DateOnly(2026, 11, 10),
            Description = "Feed",
            Amount = 1000
        };
        db.SupplierPayables.Add(bill);
        await db.SaveChangesAsync();

        var ledger = new LedgerService(db);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ledger.DeletePayableAsync(bill.Id));
    }

    private static int DaysUntil(DateOnly date) =>
        (int)Math.Ceiling((date.ToDateTime(TimeOnly.MinValue) - DateTime.Today).TotalDays);
}