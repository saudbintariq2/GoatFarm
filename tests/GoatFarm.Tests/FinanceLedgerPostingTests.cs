using GoatFarm.Application.ViewModels.Goats;
using GoatFarm.Domain.Entities;
using GoatFarm.Domain.Enums;
using GoatFarm.Infrastructure.Persistence;
using GoatFarm.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace GoatFarm.Tests;

/// <summary>G1–G3 acceptance: one ledger row per income/expense, relink uses sale account.</summary>
public class FinanceLedgerPostingTests
{
  private static (GoatFarmDbContext Db, GoatService Goats, FinanceService Finance) Create()
    {
        var db = TestDb.Create();
        var goats = TestFarmMetrics.CreateGoatService(db);
        var metrics = TestFarmMetrics.Create(db, goats);
        var feed = new FeedService(db, goats, new MilkService(db), metrics);
        var finance = new FinanceService(db, feed, new MilkService(db), new VaccineService(db), new CashMovementService(db));
        return (db, goats, finance);
    }

    [Fact]
    public async Task GoatSale_CreatesSingleFinIncomeLedgerRow_OnReceivedAccount()
    {
        var (db, goats, _) = Create();
        db.MoneyAccounts.AddRange(
            new MoneyAccount { Name = "Farm Cash", Kind = MoneyAccountKind.Cash, IsActive = true },
            new MoneyAccount { Name = "Farm Bank", Kind = MoneyAccountKind.Bank, IsActive = true });
        db.Goats.Add(new Goat { Tag = "S-301", Breed = "Tedda", Gender = GoatGender.Female, Status = GoatStatus.Dry, PurchasePrice = 1 });
        await db.SaveChangesAsync();
        var cash = await db.MoneyAccounts.FirstAsync(a => a.Kind == MoneyAccountKind.Cash);

        await goats.RecordSaleAsync(new RecordSaleViewModel
        {
            Tag = "S-301",
            Date = TestDb.Today,
            Price = 45_000,
            AccountId = cash.Id,
            IsCredit = false
        });

        var income = await db.Incomes.SingleAsync();
        var ledger = await db.LedgerTransactions.ToListAsync();
        Assert.Single(ledger);
        Assert.Equal($"fin-income:{income.Id}", ledger[0].Reference);
        Assert.Equal(cash.Id, ledger[0].AccountId);
        Assert.Equal(45_000, ledger[0].Amount);
    }

    [Fact]
    public async Task Relink_DoesNotDuplicate_WhenFinIncomeExists()
    {
        var (db, goats, finance) = Create();
        db.MoneyAccounts.AddRange(
            new MoneyAccount { Name = "Farm Cash", Kind = MoneyAccountKind.Cash, IsActive = true },
            new MoneyAccount { Name = "Farm Bank", Kind = MoneyAccountKind.Bank, IsActive = true });
        db.Goats.Add(new Goat { Tag = "S-301", Breed = "Tedda", Gender = GoatGender.Female, Status = GoatStatus.Dry });
        await db.SaveChangesAsync();
        var cash = await db.MoneyAccounts.FirstAsync(a => a.Kind == MoneyAccountKind.Cash);
        var bank = await db.MoneyAccounts.FirstAsync(a => a.Kind == MoneyAccountKind.Bank);

        await goats.RecordSaleAsync(new RecordSaleViewModel
        {
            Tag = "S-301",
            Date = TestDb.Today,
            Price = 45_000,
            AccountId = cash.Id
        });

        db.LedgerTransactions.Add(new LedgerTransaction
        {
            Date = TestDb.Today,
            Kind = LedgerTransactionKind.Income,
            AccountId = bank.Id,
            Amount = 45_000,
            Category = "Duplicate",
            Notes = "Live goat sale · orphan",
            CreatedDate = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        await finance.RelinkUnpostedMoneyAsync(new Application.ViewModels.Finance.RelinkUnpostedMoneyViewModel
        {
            DefaultAccountId = bank.Id,
            DryRun = false
        });

        var rows = await db.LedgerTransactions.ToListAsync();
        Assert.Single(rows);
        Assert.Equal(cash.Id, rows[0].AccountId);
        Assert.StartsWith("fin-income:", rows[0].Reference);
    }

    [Fact]
    public async Task Statement_Income_MatchesSalesRegister_G2()
    {
        var (db, _, finance) = Create();
        db.ProductSales.Add(new ProductSale
        {
            Date = TestDb.Today,
            ProductName = "Raw milk",
            Qty = 1,
            Rate = 200,
            Amount = 200,
            InvoiceNo = "SF-1"
        });
        db.GoatSales.Add(new GoatSale { Tag = "S-301", Date = TestDb.Today, Price = 45_000, Breed = "Tedda" });
        await db.SaveChangesAsync();

        var stmt = await finance.GetStatementAsync(TestDb.Today, TestDb.Today);
        Assert.Equal(45_200, stmt.Income);
    }

    [Fact]
    public async Task Statement_ExcludesLegacyDuplicateGoatIncome_G2()
    {
        var (db, _, finance) = Create();
        db.GoatSales.Add(new GoatSale { Tag = "S-301", Date = TestDb.Today, Price = 45_000, Breed = "Tedda" });
        db.Incomes.Add(new Income
        {
            Type = "Live goat sale",
            Amount = 45_000,
            Date = TestDb.Today,
            SourceType = null
        });
        await db.SaveChangesAsync();

        var stmt = await finance.GetStatementAsync(TestDb.Today, TestDb.Today);
        Assert.Equal(45_000, stmt.Income);
    }

    [Fact]
    public async Task Relink_RemovesOrphanDuplicateGoatIncome()
    {
        var (db, goats, finance) = Create();
        db.MoneyAccounts.Add(new MoneyAccount { Name = "Farm Bank", Kind = MoneyAccountKind.Bank, IsActive = true });
        db.Goats.Add(new Goat { Tag = "S-301", Breed = "Tedda", Gender = GoatGender.Female, Status = GoatStatus.Dry, PurchasePrice = 1 });
        await db.SaveChangesAsync();
        var bank = await db.MoneyAccounts.FirstAsync();

        await goats.RecordSaleAsync(new RecordSaleViewModel
        {
            Tag = "S-301",
            Date = TestDb.Today,
            Price = 45_000,
            AccountId = bank.Id
        });

        db.Incomes.Add(new Income
        {
            Type = "Live goat sale",
            Amount = 45_000,
            Date = TestDb.Today,
            SourceType = null
        });
        await db.SaveChangesAsync();
        Assert.Equal(2, await db.Incomes.CountAsync());

        await finance.RelinkUnpostedMoneyAsync(new Application.ViewModels.Finance.RelinkUnpostedMoneyViewModel
        {
            DefaultAccountId = bank.Id,
            DryRun = false
        });

        Assert.Single(await db.Incomes.Where(i => i.Type == "Live goat sale").ToListAsync());
        var stmt = await finance.GetStatementAsync(TestDb.Today, TestDb.Today);
        Assert.Equal(45_000, stmt.Income);
    }
}