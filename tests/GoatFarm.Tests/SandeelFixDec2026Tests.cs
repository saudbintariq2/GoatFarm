using GoatFarm.Application.Common;
using GoatFarm.Application.ViewModels.Finance;
using GoatFarm.Application.ViewModels.Goats;
using GoatFarm.Domain.Constants;
using GoatFarm.Domain.Entities;
using GoatFarm.Domain.Enums;
using GoatFarm.Infrastructure.Persistence;
using GoatFarm.Infrastructure.Services;
using GoatFarm.Infrastructure.Services.Extended;
using Microsoft.EntityFrameworkCore;

namespace GoatFarm.Tests;

/// <summary>G3, G5, S3 from Sandeel re-test 01 Dec 2026.</summary>
public class SandeelFixDec2026Tests
{
    [Fact]
    public void BuildBuckRows_WithBuck_UsesPenCount_NotCrossTotal()
    {
        var buck = new Goat { Id = 1, Tag = "BK-07", Status = GoatStatus.Buck };
        var sireCounts = new Dictionary<string, BuckSireDoeCounts>(StringComparer.OrdinalIgnoreCase)
        {
            ["BK-07"] = new BuckSireDoeCounts(WithBuckInPen: 0, WaitingScan: 4, ActiveCrossTotal: 6)
        };

        var rows = BreedingPageAssembler.BuildBuckRows(
            [buck], [], [], [], [],
            new Dictionary<string, int>(), [], [], TestDb.Today, null, sireCounts);

        Assert.Equal(0, rows[0].WithBuck);
    }

    [Fact]
    public async Task RefreshBooks_RemovesDuplicateTransportExpenseAndLedger_G3()
    {
        var db = TestDb.Create();
        db.MoneyAccounts.Add(new MoneyAccount { Name = "Farm Cash", Kind = MoneyAccountKind.Cash, IsActive = true, OpeningBalance = 50_000 });
        await db.SaveChangesAsync();
        var cash = await db.MoneyAccounts.SingleAsync();

        var shipment = new TransportShipment
        {
            Date = new DateOnly(2026, 11, 22),
            Qty = 1,
            Cost = 800,
            DispatchRef = "TR-20261122183236",
            ShipmentType = "Milk",
            Unit = "L",
            FromLocation = "Farm",
            ToLocation = "TEST Toba Tek Singh",
            PaidFromAccountId = cash.Id
        };
        db.TransportShipments.Add(shipment);
        await db.SaveChangesAsync();

        var canonical = new Expense
        {
            Type = "Transport / delivery",
            Amount = 800,
            Date = shipment.Date,
            SourceType = FinanceSourceTypes.Transport,
            SourceId = shipment.Id
        };
        db.Expenses.Add(canonical);
        await db.SaveChangesAsync();
        shipment.ExpenseId = canonical.Id;
        db.LedgerTransactions.Add(new LedgerTransaction
        {
            Date = shipment.Date,
            Kind = LedgerTransactionKind.Expense,
            AccountId = cash.Id,
            Amount = 800,
            Category = "Transport / delivery",
            Reference = $"fin-expense:{canonical.Id}",
            Notes = "Transport TR-20261122183236 · Milk · Farm to TEST Toba Tek Singh"
        });

        foreach (var i in Enumerable.Range(0, 2))
        {
            var dup = new Expense { Type = i == 0 ? "Transport" : "Transport / delivery", Amount = 800, Date = shipment.Date };
            db.Expenses.Add(dup);
            await db.SaveChangesAsync();
            db.LedgerTransactions.Add(new LedgerTransaction
            {
                Date = shipment.Date,
                Kind = LedgerTransactionKind.Expense,
                AccountId = cash.Id,
                Amount = 800,
                Category = "Linked expense",
                Reference = $"fin-expense:{dup.Id}",
                Notes = i == 0 ? "Auto-linked Transport" : "Auto-linked Transport / delivery"
            });
        }

        await db.SaveChangesAsync();
        Assert.Equal(3, await db.LedgerTransactions.CountAsync());

        var goats = TestFarmMetrics.CreateGoatService(db);
        var metrics = TestFarmMetrics.Create(db, goats);
        var finance = new FinanceService(db, new FeedService(db, goats, new MilkService(db), metrics), new MilkService(db), new VaccineService(db), new CashMovementService(db));
        await finance.RefreshBooksAsync();

        Assert.Single(await db.Expenses.Where(e => e.Type.Contains("Transport")).ToListAsync());
        var ledger = await db.LedgerTransactions.ToListAsync();
        Assert.Single(ledger);
        Assert.StartsWith("Transport TR-", ledger[0].Notes);
    }

    [Fact]
    public async Task SalarySync_CreatesSeparateMonthlyBills_G5()
    {
        var db = TestDb.Create();
        var thisMonth = new DateOnly(TestDb.Today.Year, TestDb.Today.Month, 1);
        var priorMonth = thisMonth.AddMonths(-1);
        db.Employees.Add(new Employee
        {
            Name = "TEST Worker",
            MonthlySalary = 30_000,
            StartDate = priorMonth
        });
        await db.SaveChangesAsync();

        var currentKey = $"{thisMonth.Year:0000}-{thisMonth.Month:00}";
        db.SupplierPayables.Add(new SupplierPayable
        {
            SupplierName = "TEST Worker",
            Date = thisMonth,
            Description = $"Salary {currentKey}",
            Amount = 30_000,
            Status = PayableStatus.Open
        });
        await db.SaveChangesAsync();

        await EmployeeSalaryPayableSync.SyncAllAsync(db);

        var priorKey = $"{priorMonth.Year:0000}-{priorMonth.Month:00}";
        var bills = await db.SupplierPayables
            .Where(p => p.SupplierName == "TEST Worker")
            .OrderBy(p => p.Date)
            .ToListAsync();
        Assert.Equal(2, bills.Count);
        Assert.Contains(bills, b => b.Description == $"Salary {priorKey}" && b.Date == priorMonth);
        Assert.Contains(bills, b => b.Description == $"Salary {currentKey}" && b.Date == thisMonth);
    }

    [Fact]
    public async Task SalarySync_DoesNotBackfillMonthsWithoutPayrollOrBill_G5()
    {
        var db = TestDb.Create();
        db.Expenses.Add(new Expense { Type = "Other", Amount = 100, Date = new DateOnly(2024, 1, 5) });
        var emp = new Employee { Name = "TEST Worker", MonthlySalary = 30_000 };
        db.Employees.Add(emp);
        await db.SaveChangesAsync();

        for (var i = 3; i <= 10; i++)
        {
            var bogusMonth = new DateOnly(2026, i, 1);
            var mk = $"{bogusMonth.Year:0000}-{bogusMonth.Month:00}";
            db.SupplierPayables.Add(new SupplierPayable
            {
                SourceType = FinanceSourceTypes.EmployeeSalary,
                SourceId = EmployeeSalaryPayableSync.SourceId(emp.Id, mk),
                SupplierName = "TEST Worker",
                Date = bogusMonth,
                Description = $"Salary {mk}",
                Amount = 30_000,
                Status = PayableStatus.Open
            });
        }

        await db.SaveChangesAsync();

        await EmployeeSalaryPayableSync.SyncAllAsync(db);

        var thisMonth = new DateOnly(TestDb.Today.Year, TestDb.Today.Month, 1);
        var priorMonth = thisMonth.AddMonths(-1);
        var allowed = new HashSet<DateOnly> { thisMonth, priorMonth };

        var bills = await db.SupplierPayables
            .Where(p => p.SupplierName == "TEST Worker" && p.Status != PayableStatus.Void)
            .ToListAsync();
        Assert.True(bills.Count <= 2, $"Expected at most current+prior month bills, got {bills.Count}");
        Assert.All(bills, b => Assert.Contains(MonthStart(b.Date), allowed));
    }

    private static DateOnly MonthStart(DateOnly d) => new(d.Year, d.Month, 1);

    [Fact]
    public async Task BoughtGoat_RequiresPaymentMethod_A3()
    {
        var db = TestDb.Create();
        var goats = TestFarmMetrics.CreateGoatService(db);
        var model = new CreateGoatViewModel
        {
            Tag = "T-A3",
            Breed = "Tedda",
            Gender = GoatGender.Female,
            Status = GoatStatus.Dry,
            Source = GoatSource.Bought,
            PurchasePrice = 50_000,
            EventDate = TestDb.Today
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => goats.CreateAsync(model));
    }

    [Fact]
    public async Task BoughtGoat_FarmCash_PostsLedgerAndExcludesFromPnl()
    {
        var db = TestDb.Create();
        db.MoneyAccounts.Add(new MoneyAccount { Name = "Farm Cash", Kind = MoneyAccountKind.Cash, IsActive = true, OpeningBalance = 100_000 });
        await db.SaveChangesAsync();
        var cash = await db.MoneyAccounts.SingleAsync();
        var goats = TestFarmMetrics.CreateGoatService(db);
        await goats.CreateAsync(new CreateGoatViewModel
        {
            Tag = "T-CASH",
            Breed = "Tedda",
            Gender = GoatGender.Female,
            Status = GoatStatus.Dry,
            Source = GoatSource.Bought,
            PurchasePrice = 50_000,
            EventDate = TestDb.Today,
            PurchasePayment = "farm_account",
            PaidFromAccountId = cash.Id
        });
        var finance = new FinanceService(db, new FeedService(db, goats, new MilkService(db), TestFarmMetrics.Create(db, goats)), new MilkService(db), new VaccineService(db));
        var month = $"{TestDb.Today.Year:0000}-{TestDb.Today.Month:00}";
        var page = await finance.GetFinancePageAsync(month, new FinancePageLoadOptions(), CancellationToken.None);
        Assert.Single(await db.LedgerTransactions.ToListAsync());
        Assert.DoesNotContain(page.ExpenseLines, l => l.Label == FinanceExpenseRules.GoatPurchaseType);
    }

    [Fact]
    public async Task TrendMonth_WithNoActivity_HasZeroSalaryAccrual_F1()
    {
        var db = TestDb.Create();
        db.Employees.Add(new Employee { Name = "Worker", MonthlySalary = 30_000, StartDate = new DateOnly(2026, 11, 1) });
        await db.SaveChangesAsync();
        var goats = TestFarmMetrics.CreateGoatService(db);
        var metrics = TestFarmMetrics.Create(db, goats);
        var finance = new FinanceService(db, new FeedService(db, goats, new MilkService(db), metrics), new MilkService(db), new VaccineService(db));
        var june = new DateOnly(2026, 6, 1);
        var stmt = await finance.GetStatementAsync(june, june.AddMonths(1).AddDays(-1));
        Assert.Equal(0, stmt.Expense);
    }
}