using GoatFarm.Application.Common;
using GoatFarm.Domain.Entities;
using GoatFarm.Domain.Enums;
using GoatFarm.Infrastructure.Persistence;
using GoatFarm.Infrastructure.Services;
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

    private static int DaysUntil(DateOnly date) =>
        (int)Math.Ceiling((date.ToDateTime(TimeOnly.MinValue) - DateTime.Today).TotalDays);
}