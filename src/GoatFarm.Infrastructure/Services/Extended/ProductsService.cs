using System.Text.Json;
using GoatFarm.Application.Common;
using GoatFarm.Application.Interfaces;
using GoatFarm.Application.ViewModels.Ledger;
using GoatFarm.Application.ViewModels.Products;
using Microsoft.Extensions.Configuration;
using GoatFarm.Domain.Constants;
using GoatFarm.Domain.Entities;
using GoatFarm.Domain.Enums;
using GoatFarm.Infrastructure.Persistence;
using GoatFarm.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace GoatFarm.Infrastructure.Services.Extended;

public class ProductsService : IProductsService
{
    private readonly GoatFarmDbContext _context;
    private readonly ILedgerService _ledger;
    private readonly IFarmMetricsService _farmMetrics;
    private readonly ICashMovementService _cashMovement;
    private readonly string _deviceCode;

    public ProductsService(
        GoatFarmDbContext context,
        ILedgerService ledger,
        IConfiguration configuration,
        IFarmMetricsService farmMetrics,
        ICashMovementService? cashMovement = null)
    {
        _context = context;
        _ledger = ledger;
        _farmMetrics = farmMetrics;
        _cashMovement = cashMovement ?? new CashMovementService(context);
        _deviceCode = configuration["ApplicationSettings:DeviceCode"] ?? "K7Q";
    }

    public async Task EnsureSeededAsync(CancellationToken cancellationToken = default)
    {
        if (!await _context.ProductCatalogItems.AnyAsync(cancellationToken))
        {
            _context.ProductCatalogItems.Add(new ProductCatalogItem { Sku = "MILK-RAW", Name = "Raw milk (chilled)", Unit = "L", DefaultPrice = 0 });
            _context.ProductCatalogItems.Add(new ProductCatalogItem { Sku = "MILK-PAST", Name = "Pasteurized milk (bulk)", Unit = "L", DefaultPrice = 0 });
            _context.ProductCatalogItems.Add(new ProductCatalogItem { Sku = "MEAT", Name = "Goat meat", Unit = "kg", DefaultPrice = 0 });
        }
        else
        {
            if (!await _context.ProductCatalogItems.AnyAsync(c => c.Sku == "MILK-PAST", cancellationToken))
                _context.ProductCatalogItems.Add(new ProductCatalogItem { Sku = "MILK-PAST", Name = "Pasteurized milk (bulk)", Unit = "L", DefaultPrice = 0 });
        }

        await EnsureMilkTanksAsync(cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
    }

    private async Task EnsureMilkTanksAsync(CancellationToken cancellationToken)
    {
        var wh = await _context.Warehouses.ToListAsync(cancellationToken);
        if (!wh.Any(w => InferKind(w) == "raw_tank"))
            _context.Warehouses.Add(new Warehouse { Name = "Farm Raw Milk Tank", Location = "raw_tank" });
        if (!wh.Any(w => InferKind(w) == "past_tank"))
            _context.Warehouses.Add(new Warehouse { Name = "Pasteurized Milk Tank 1", Location = "past_tank" });
        if (!wh.Any(w => InferKind(w) == "dairy_store"))
            _context.Warehouses.Add(new Warehouse { Name = "Dairy cold store", Location = "dairy_store" });
        if (!wh.Any(w => InferKind(w) == "meat_store"))
            _context.Warehouses.Add(new Warehouse { Name = "Meat chiller", Location = "meat_store" });
    }

    public async Task<ProductsPageViewModel> GetPageAsync(string? month, CancellationToken cancellationToken = default)
    {
        await EnsureSeededAsync(cancellationToken);
        var ledgerPage = await _ledger.GetPageAsync(month, cancellationToken);
        var m = ParseMonth(month);
        var monthStart = new DateOnly(m.Year, m.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);

        var catalog = await _context.ProductCatalogItems.AsNoTracking().OrderBy(c => c.Name).ToListAsync(cancellationToken);
        var warehouses = await _context.Warehouses.AsNoTracking().OrderBy(w => w.Name).ToListAsync(cancellationToken);
        var allMoves = await _context.StockMovements.AsNoTracking()
            .Include(s => s.Product).Include(s => s.Warehouse).Include(s => s.ToWarehouse)
            .ToListAsync(cancellationToken);
        var legacyMilk = await _context.MilkProductions.AsNoTracking()
            .OrderByDescending(p => p.Date).ThenByDescending(p => p.Id)
            .Take(120).ToListAsync(cancellationToken);
        var moves = allMoves.OrderByDescending(s => s.Date).Take(120).ToList();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var allSessions = await _context.MilkingSessions.AsNoTracking().ToListAsync(cancellationToken);
        var sessions = allSessions
            .Where(s => s.Date >= monthStart && s.Date <= monthEnd)
            .OrderByDescending(s => s.Date).ToList();
        var recentSessions = allSessions
            .OrderByDescending(s => s.Date).ThenByDescending(s => s.Id)
            .Take(150).ToList();
        var customMilkingSessions = await LoadCustomMilkingSessionsAsync(cancellationToken);
        var productDropdownOptions = await LoadProductDropdownOptionsAsync(cancellationToken);
        var milkProdMonth = await _context.MilkProductions.AsNoTracking()
            .Where(p => p.Date >= monthStart && p.Date <= monthEnd).ToListAsync(cancellationToken);
        var milkProdToday = milkProdMonth.Where(p => p.Date == today).Sum(p => p.Liters);
        var milkSalesMonth = await _context.MilkSales.AsNoTracking()
            .Where(s => s.Date >= monthStart && s.Date <= monthEnd).ToListAsync(cancellationToken);
        var milkWasteMonth = await _context.MilkWastes.AsNoTracking()
            .Where(w => w.Date >= monthStart && w.Date <= monthEnd).ToListAsync(cancellationToken);
        var allSlaughters = await _context.SlaughterRecords.AsNoTracking().Include(s => s.Goat)
            .OrderByDescending(s => s.Date).ToListAsync(cancellationToken);
        var slaughters = allSlaughters.Take(60).ToList();
        var allLegacyMilk = await _context.MilkProductions.AsNoTracking()
            .OrderByDescending(p => p.Date).ToListAsync(cancellationToken);
        var goatSalesAnalytics = await (
            from s in _context.GoatSales.AsNoTracking()
            join g in _context.Goats.AsNoTracking() on s.GoatId equals g.Id into gj
            from g in gj.DefaultIfEmpty()
            orderby s.Date descending
            select new BreedPerformanceGoatSaleRowViewModel
            {
                DateDisplay = s.Date.ToString("yyyy-MM-dd"),
                Breed = !string.IsNullOrWhiteSpace(s.Breed) ? s.Breed! : (g != null ? g.Breed : ""),
                Tag = s.Tag,
                Price = s.Price,
                WeightKg = s.WeightKg,
                Cost = g != null ? g.PurchasePrice : 0
            }).ToListAsync(cancellationToken);
        var sales = await _context.ProductSales.AsNoTracking().Include(s => s.Customer).Include(s => s.Product)
            .Where(s => s.Date >= monthStart && s.Date <= monthEnd)
            .OrderByDescending(s => s.Date).ToListAsync(cancellationToken);
        var feedCostPerLitreByMonth = new Dictionary<string, FeedCostPerLitreResult>();
        var customers = await _context.BusinessCustomers.AsNoTracking()
            .Where(c => c.IsActive).OrderBy(c => c.Name).ToListAsync(cancellationToken);
        var goatRows = await _context.Goats.AsNoTracking()
            .Where(g => !g.IsArchived)
            .OrderBy(g => g.Breed).ThenBy(g => g.Tag)
            .Select(g => new
            {
                g.Id,
                g.Tag,
                g.Name,
                g.Breed,
                g.Gender,
                g.Status,
                g.PurchasePrice,
                LiveWeightKg = g.WeightRecords
                    .OrderByDescending(w => w.Date)
                    .ThenByDescending(w => w.Id)
                    .Select(w => (decimal?)w.Kg)
                    .FirstOrDefault()
            })
            .ToListAsync(cancellationToken);
        var herdGoats = goatRows.Select(g => new ProductMilkingGoatRowViewModel
        {
            Id = g.Id,
            Tag = g.Tag,
            Name = g.Name,
            Breed = g.Breed,
            Gender = g.Gender == GoatGender.Male ? "Male" : "Female",
            StatusKey = GoatStatusKey(g.Status),
            Status = GoatStatusLabel(g.Status),
            PurchasePrice = g.PurchasePrice,
            LiveWeightKg = g.LiveWeightKg ?? 0
        }).ToList();

        var stockValue = ComputeStockValue(catalog, allMoves);
        var monthSalesTotal = sales.Sum(s => s.Amount);
        var balances = ComputeBalances(allMoves);
        var rawProductId = catalog.FirstOrDefault(c => c.Sku.Equals("MILK-RAW", StringComparison.OrdinalIgnoreCase))?.Id;
        var pastProductId = catalog.FirstOrDefault(c => c.Sku.Equals("MILK-PAST", StringComparison.OrdinalIgnoreCase))?.Id;

        var whRows = warehouses.Select(w =>
        {
            var kind = InferKind(w);
            var qty = SumWarehouseQty(balances, w.Id, kind, rawProductId, pastProductId, catalog);
            return new WarehouseRowViewModel
            {
                Id = w.Id,
                Name = w.Name,
                Location = w.Location,
                Kind = kind,
                LitersOrKg = qty,
                Capacity = kind is "raw_tank" or "past_tank" ? 500 : null,
                TargetTempC = kind is "raw_tank" or "past_tank" ? 4 : null,
                IsActive = w.IsActive
            };
        }).ToList();

        var milkedTodaySessions = allSessions.Where(s => s.Date == today).Sum(s => Math.Max(0, s.Liters - s.RejectedLiters));
        var milkedMonthSessions = allSessions.Where(s => s.Date >= monthStart && s.Date <= monthEnd)
            .Sum(s => Math.Max(0, s.Liters - s.RejectedLiters));
        var milkedToday = milkProdToday + milkedTodaySessions;
        var milkedMonth = milkProdMonth.Sum(p => p.Liters) + milkedMonthSessions;
        var bulkSoldMonth = milkSalesMonth.Sum(s => s.Liters) + sales
            .Where(s => s.ProductName.Contains("milk", StringComparison.OrdinalIgnoreCase) ||
                        s.ProductName.Contains("Milk", StringComparison.OrdinalIgnoreCase))
            .Sum(s => s.Qty);

        var rawTankLiters = whRows.Where(w => w.Kind == "raw_tank").Sum(w => w.LitersOrKg);
        var pastTankLiters = whRows.Where(w => w.Kind == "past_tank").Sum(w => w.LitersOrKg);
        if (rawTankLiters <= 0 && pastTankLiters <= 0)
        {
            var ledgerLeft = milkProdMonth.Sum(p => p.Liters) + milkedMonthSessions
                             - milkSalesMonth.Sum(s => s.Liters) - milkWasteMonth.Sum(w => w.Liters);
            rawTankLiters = Math.Max(0, ledgerLeft);
        }

        SyncTankDisplayQty(whRows, "raw_tank", rawTankLiters);
        SyncTankDisplayQty(whRows, "past_tank", pastTankLiters);

        var pasteurizeMoves = allMoves.Where(mv => mv.Type == StockMovementType.Transfer
            && mv.Date >= monthStart && mv.Date <= monthEnd
            && rawProductId is > 0 && pastProductId is > 0
            && mv.ProductId == rawProductId && mv.ToWarehouseId.HasValue).ToList();

        var dairyProducts = balances
            .Where(b => b.qty > 0.0001m)
            .Select(b =>
            {
                var p = catalog.FirstOrDefault(c => c.Id == b.productId);
                if (p is null || p.Sku.StartsWith("MILK-", StringComparison.OrdinalIgnoreCase)) return null;
                var wh = warehouses.FirstOrDefault(w => w.Id == b.warehouseId);
                if (wh is null || InferKind(wh) != "dairy_store") return null;
                return new ProductsDairyStockRowViewModel
                {
                    ProductId = p.Id,
                    WarehouseId = b.warehouseId,
                    Name = p.Name,
                    Unit = p.Unit,
                    Qty = b.qty
                };
            })
            .Where(x => x != null)
            .Cast<ProductsDairyStockRowViewModel>()
            .ToList();

        var milkDash = new ProductsMilkDashboardViewModel
        {
            RawTankLiters = rawTankLiters,
            PastTankLiters = pastTankLiters,
            MilkedTodayLiters = milkedToday,
            MilkedMonthLiters = milkedMonth,
            BulkSoldMonthLiters = bulkSoldMonth,
            PasteurizeRunsMonth = pasteurizeMoves.Count,
            PasteurizeInMonth = pasteurizeMoves.Sum(m => m.Qty),
            PasteurizeOutMonth = pasteurizeMoves.Sum(m => m.Qty),
            DairyProducts = dairyProducts
        };

        var meatMonth = slaughters.Where(s => s.Date >= monthStart && s.Date <= monthEnd).ToList();
        var inStock = allSlaughters.Where(s => s.RemainingKg > 0.001m).ToList();
        var cutProductIds = catalog.Where(c =>
            c.Category.Equals("meat", StringComparison.OrdinalIgnoreCase) &&
            !c.Sku.Equals("MEAT", StringComparison.OrdinalIgnoreCase)).Select(c => c.Id).ToHashSet();
        var cutBalances = balances.Where(b => cutProductIds.Contains(b.productId) && b.qty > 0.001m).ToList();
        var meatDash = new ProductsMeatDashboardViewModel
        {
            WholeCount = inStock.Count(s => s.CarcassForm.Equals(MeatCarcassForms.Whole, StringComparison.OrdinalIgnoreCase)),
            WholeKg = inStock.Where(s => s.CarcassForm.Equals(MeatCarcassForms.Whole, StringComparison.OrdinalIgnoreCase)).Sum(s => s.RemainingKg),
            HalfCount = inStock.Where(s => s.CarcassForm.Equals(MeatCarcassForms.Half, StringComparison.OrdinalIgnoreCase)).Sum(s => s.HalfPieces),
            HalfKg = inStock.Where(s => s.CarcassForm.Equals(MeatCarcassForms.Half, StringComparison.OrdinalIgnoreCase)).Sum(s => s.RemainingKg),
            CutsKg = cutBalances.Sum(b => b.qty),
            CutsLines = cutBalances.Count,
            SlaughteredMonth = meatMonth.Count,
            SlaughteredCarcassKgMonth = meatMonth.Sum(s => s.CarcassKg)
        };
        var meatCutStock = cutBalances.Select(b =>
        {
            var p = catalog.First(c => c.Id == b.productId);
            return new MeatCutStockRowViewModel
            {
                ProductId = b.productId,
                WarehouseId = b.warehouseId,
                Name = p.Name,
                Unit = p.Unit,
                Qty = b.qty,
                UnitCost = p.DefaultPrice
            };
        }).ToList();

        var milkInTanks = rawTankLiters + pastTankLiters;
        var milkCostResult = await _farmMetrics.FeedCostPerLitreAsync(monthStart, cancellationToken: cancellationToken);

        return new ProductsPageViewModel
        {
            Month = $"{m.Year:0000}-{m.Month:00}",
            StockValue = stockValue,
            MonthSalesTotal = monthSalesTotal,
            MilkInTanksLiters = milkInTanks,
            MilkCostPerLitre = milkCostResult.CostPerLitre,
            MilkCostIsEstimate = milkCostResult.IsEstimate,
            Milk = milkDash,
            Meat = meatDash,
            CustomMilkingSessions = customMilkingSessions,
            ProductDropdownOptions = productDropdownOptions,
            RecentSessions = MapSessions(recentSessions, warehouses, allMoves),
            HerdGoats = herdGoats,
            MoneyAccounts = ledgerPage.Accounts,
            Customers = customers.Select(c => new ProductCustomerRowViewModel { Id = c.Id, Name = c.Name }).ToList(),
            Catalog = catalog.Select(c => new ProductCatalogRowViewModel
            {
                Id = c.Id,
                Sku = c.Sku,
                Name = c.Name,
                Category = c.Category,
                Pack = c.PackSize,
                Unit = c.Unit,
                DefaultPrice = c.DefaultPrice,
                MilkTreatment = c.MilkTreatment,
                MeatType = c.MeatType,
                IsActive = c.IsActive
            }).ToList(),
            Warehouses = whRows,
            Movements = moves.Select(mv => new StockMovementRowViewModel
            {
                Id = mv.Id,
                ProductId = mv.ProductId,
                DateDisplay = mv.Date.ToString("yyyy-MM-dd"),
                Type = mv.Type.ToString(),
                Product = mv.Product.Name,
                ProductSku = mv.Product.Sku,
                Warehouse = mv.Warehouse.Name,
                ToWarehouse = mv.ToWarehouse?.Name,
                Qty = mv.Qty,
                Notes = mv.Notes
            }).ToList(),
            LegacyMilkEntries = legacyMilk.Select(p => new MilkLegacyRowViewModel
            {
                Id = p.Id,
                DateDisplay = p.Date.ToString("yyyy-MM-dd"),
                Breed = p.Breed,
                Liters = p.Liters,
                Comment = p.Comment
            }).ToList(),
            Sessions = MapSessions(sessions, warehouses, allMoves),
            Slaughters = slaughters.Select(MapSlaughterRow).ToList(),
            MeatCutStock = meatCutStock,
            AnalyticsMilkingSessions = MapSessions(allSessions, warehouses, allMoves),
            AnalyticsLegacyMilk = allLegacyMilk.Select(p => new MilkLegacyRowViewModel
            {
                Id = p.Id,
                DateDisplay = p.Date.ToString("yyyy-MM-dd"),
                Breed = p.Breed,
                Liters = p.Liters,
                Comment = p.Comment
            }).ToList(),
            AnalyticsSlaughters = allSlaughters.Select(MapSlaughterRow).ToList(),
            AnalyticsGoatSales = goatSalesAnalytics,
            TransportShipments = (await _context.TransportShipments.AsNoTracking()
                .OrderByDescending(t => t.Date).ThenByDescending(t => t.Id)
                .Take(120)
                .ToListAsync(cancellationToken))
                .Select(MapTransportRow).ToList(),
            CostAllocations = (await _context.ProductCostAllocations.AsNoTracking()
                .OrderByDescending(c => c.Date).ThenByDescending(c => c.Id)
                .Take(120)
                .ToListAsync(cancellationToken))
                .Select(c => MapCostAllocationRow(c, catalog)).ToList(),
            ProductPricing = (await _context.ProductPricingProfiles.AsNoTracking().ToListAsync(cancellationToken))
                .Select(p => new ProductPricingRowViewModel
                {
                    ProductId = p.ProductId,
                    Base = p.BaseCost,
                    Packaging = p.PackagingCost,
                    Transport = p.TransportCost,
                    Storage = p.StorageCost,
                    Other = p.OtherCost,
                    Sell = p.SellPrice
                }).ToList(),
            DeliveryRoutes = (await _context.DeliveryRoutePricings.AsNoTracking()
                .Include(r => r.Product)
                .OrderBy(r => r.Name)
                .ToListAsync(cancellationToken))
                .Select(r => new DeliveryRouteRowViewModel
                {
                    Id = r.Id,
                    Name = r.Name,
                    ProductId = r.ProductId,
                    ProductName = r.Product.Name,
                    Qty = r.TypicalQty,
                    Cost = r.TransportCost
                }).ToList(),
            ClientPrices = (await _context.ClientProductPrices.AsNoTracking()
                .Include(x => x.Customer)
                .Include(x => x.Product)
                .OrderBy(x => x.Customer.Name)
                .ToListAsync(cancellationToken))
                .Select(x => new ClientProductPriceRowViewModel
                {
                    Id = x.Id,
                    ClientId = x.CustomerId,
                    ClientName = x.Customer.Name,
                    ProductId = x.ProductId,
                    ProductName = x.Product.Name,
                    Rate = x.Rate
                }).ToList(),
            Sales = await MapProductSalesAsync(sales, feedCostPerLitreByMonth, cancellationToken)
        };
    }

    public async Task<object> SaveCatalogItemAsync(SaveProductCatalogViewModel model, CancellationToken cancellationToken = default)
    {
        ProductCatalogItem row;
        if (model.Id is > 0)
            row = await _context.ProductCatalogItems.FirstAsync(c => c.Id == model.Id, cancellationToken);
        else { row = new ProductCatalogItem(); _context.ProductCatalogItems.Add(row); }
        row.Sku = model.Sku.Trim();
        row.Name = model.Name.Trim();
        row.Unit = (model.Unit ?? "L").Trim();
        row.DefaultPrice = model.DefaultPrice;
        if (!string.IsNullOrWhiteSpace(model.Category))
            row.Category = model.Category.Trim();
        row.PackSize = string.IsNullOrWhiteSpace(model.Pack) ? null : model.Pack.Trim();
        row.MilkTreatment = string.IsNullOrWhiteSpace(model.MilkTreatment) ? null : model.MilkTreatment.Trim();
        row.MeatType = string.IsNullOrWhiteSpace(model.MeatType) ? null : model.MeatType.Trim();
        if (model.IsActive.HasValue)
            row.IsActive = model.IsActive.Value;
        else if (model.Id is not > 0)
            row.IsActive = true;
        row.UpdatedDate = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        return new { id = row.Id };
    }

    public async Task<bool> DeleteCatalogItemAsync(int id, CancellationToken cancellationToken = default)
    {
        var row = await _context.ProductCatalogItems.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (row is null) return false;

        var sku = row.Sku.Trim().ToUpperInvariant();
        if (sku is "MILK-RAW" or "MILK-PAST" or "MEAT")
            throw new InvalidOperationException("Built-in system products cannot be deleted.");

        if (await _context.StockMovements.AnyAsync(m => m.ProductId == id, cancellationToken))
            throw new InvalidOperationException("This product has stock movements. Disable it instead of deleting.");

        if (await _context.ProductSales.AnyAsync(s => s.ProductId == id, cancellationToken))
            throw new InvalidOperationException("This product has sales records. Disable it instead of deleting.");

        var pricing = await _context.ProductPricingProfiles.Where(p => p.ProductId == id).ToListAsync(cancellationToken);
        if (pricing.Count > 0) _context.ProductPricingProfiles.RemoveRange(pricing);

        var routes = await _context.DeliveryRoutePricings.Where(r => r.ProductId == id).ToListAsync(cancellationToken);
        if (routes.Count > 0) _context.DeliveryRoutePricings.RemoveRange(routes);

        var clientRates = await _context.ClientProductPrices.Where(x => x.ProductId == id).ToListAsync(cancellationToken);
        if (clientRates.Count > 0) _context.ClientProductPrices.RemoveRange(clientRates);

        var allocations = await _context.ProductCostAllocations.Where(c => c.ProductId == id).ToListAsync(cancellationToken);
        foreach (var a in allocations)
            a.ProductId = null;

        _context.ProductCatalogItems.Remove(row);
        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<object> SaveWarehouseAsync(SaveWarehouseViewModel model, CancellationToken cancellationToken = default)
    {
        Warehouse row;
        if (model.Id is > 0)
            row = await _context.Warehouses.FirstAsync(w => w.Id == model.Id, cancellationToken);
        else { row = new Warehouse(); _context.Warehouses.Add(row); }
        row.Name = model.Name.Trim();
        if (!string.IsNullOrWhiteSpace(model.Location))
            row.Location = model.Location.Trim();
        if (model.IsActive.HasValue)
            row.IsActive = model.IsActive.Value;
        row.UpdatedDate = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        return new { id = row.Id };
    }

    public async Task<object> SaveStockMovementAsync(SaveStockMovementViewModel model, CancellationToken cancellationToken = default)
    {
        StockMovement row;
        if (model.Id is > 0)
            row = await _context.StockMovements.FirstAsync(s => s.Id == model.Id, cancellationToken);
        else { row = new StockMovement(); _context.StockMovements.Add(row); }
        row.Date = model.Date;
        row.Type = model.Type;
        row.ProductId = model.ProductId;
        row.WarehouseId = model.WarehouseId;
        row.ToWarehouseId = model.ToWarehouseId;
        row.Qty = model.Qty;
        row.UnitCost = model.UnitCost;
        row.Notes = AppendRecordedBy(model.Notes, model.RecordedBy);
        row.UpdatedDate = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        return new { id = row.Id };
    }

    public async Task<object> SaveMilkingSessionAsync(SaveMilkingSessionViewModel model, CancellationToken cancellationToken = default)
    {
        if (model.Id is null or <= 0
            && model.SplitByMilkingBreeds
            && string.Equals(model.Breed, "Mixed", StringComparison.OrdinalIgnoreCase))
            return await SaveMilkingSessionSplitByMilkingBreedsAsync(model, cancellationToken);

        return await SaveMilkingSessionCoreAsync(model, cancellationToken);
    }

    private async Task<object> SaveMilkingSessionSplitByMilkingBreedsAsync(
        SaveMilkingSessionViewModel model, CancellationToken cancellationToken)
    {
        var milkers = await _context.Goats.AsNoTracking()
            .Where(g => !g.IsArchived && g.Status == GoatStatus.Milking)
            .Select(g => new { g.Breed })
            .ToListAsync(cancellationToken);
        if (milkers.Count == 0)
        {
            model.SplitByMilkingBreeds = false;
            return await SaveMilkingSessionCoreAsync(model, cancellationToken);
        }

        var groups = milkers
            .GroupBy(g => string.IsNullOrWhiteSpace(g.Breed) ? "Mixed" : g.Breed.Trim())
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var splitLiters = DistributeProportionally(model.Liters, groups.Select(g => g.Count()).ToList());
        var splitRejected = DistributeProportionally(model.RejectedLiters, groups.Select(g => g.Count()).ToList());
        object? last = null;
        for (var i = 0; i < groups.Count; i++)
        {
            var grp = groups[i];
            var child = CloneMilkingSession(model, grp.Key, splitLiters[i], splitRejected[i], grp.Count());
            last = await SaveMilkingSessionCoreAsync(child, cancellationToken);
        }

        return last ?? new { id = 0 };
    }

    private static SaveMilkingSessionViewModel CloneMilkingSession(
        SaveMilkingSessionViewModel model, string breed, decimal liters, decimal rejected, int goatCount) =>
        new()
        {
            Id = model.Id,
            Date = model.Date,
            Session = model.Session,
            Breed = breed,
            Liters = liters,
            RejectedLiters = rejected,
            WarehouseId = model.WarehouseId,
            GoatCount = goatCount,
            Note = model.Note,
            RecordedBy = model.RecordedBy,
            SplitByMilkingBreeds = false
        };

    private async Task<object> SaveMilkingSessionCoreAsync(SaveMilkingSessionViewModel model, CancellationToken cancellationToken = default)
    {
        var goatCount = model.GoatCount;
        if (goatCount <= 0 && !string.IsNullOrWhiteSpace(model.Breed)
            && !string.Equals(model.Breed, "Mixed", StringComparison.OrdinalIgnoreCase))
        {
            goatCount = await _context.Goats.CountAsync(g => !g.IsArchived && g.Status == GoatStatus.Milking
                && g.Breed == model.Breed, cancellationToken);
        }

        MilkingSession row;
        if (model.Id is > 0)
            row = await _context.MilkingSessions.FirstAsync(s => s.Id == model.Id, cancellationToken);
        else { row = new MilkingSession(); _context.MilkingSessions.Add(row); }
        row.Date = model.Date;
        row.Session = model.Session;
        row.Breed = model.Breed;
        row.Liters = model.Liters;
        row.RejectedLiters = model.RejectedLiters;
        row.Notes = JsonSerializer.Serialize(new
        {
            goats = Math.Max(0, goatCount),
            wh = model.WarehouseId ?? 0,
            recordedBy = string.IsNullOrWhiteSpace(model.RecordedBy) ? null : model.RecordedBy.Trim(),
            note = string.IsNullOrWhiteSpace(model.Note) ? null : model.Note.Trim()
        });
        row.UpdatedDate = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);

        var usable = Math.Max(0, model.Liters - model.RejectedLiters);
        if (usable > 0 && model.Id is null or <= 0)
        {
            var raw = await _context.ProductCatalogItems.FirstOrDefaultAsync(c => c.Sku == "MILK-RAW", cancellationToken);
            var wh = model.WarehouseId is > 0
                ? await _context.Warehouses.FirstOrDefaultAsync(w => w.Id == model.WarehouseId, cancellationToken)
                : await _context.Warehouses.FirstOrDefaultAsync(w => w.Location == "raw_tank", cancellationToken);
            if (raw != null && wh != null)
            {
                if (InferKind(wh) is "raw_tank" or "past_tank")
                {
                    const decimal defaultTankCapacity = 500m;
                    var moves = await _context.StockMovements.AsNoTracking()
                        .Where(m => m.ProductId == raw.Id && m.WarehouseId == wh.Id)
                        .ToListAsync(cancellationToken);
                    var onHand = ComputeBalances(moves).FirstOrDefault(b => b.productId == raw.Id && b.warehouseId == wh.Id).qty;
                    if (onHand + usable > defaultTankCapacity + 0.001m)
                        throw new InvalidOperationException(
                            $"{wh.Name} would exceed {defaultTankCapacity:0} L capacity ({onHand:0.##} L in tank now).");
                }
                _context.StockMovements.Add(new StockMovement
                {
                    Date = model.Date,
                    Type = StockMovementType.Receive,
                    ProductId = raw.Id,
                    WarehouseId = wh.Id,
                    Qty = usable,
                    UnitCost = 0,
                    Notes = $"Milking session {row.Session}",
                    CreatedDate = DateTime.UtcNow,
                    UpdatedDate = DateTime.UtcNow
                });
                await _context.SaveChangesAsync(cancellationToken);
            }
        }

        return new { id = row.Id };
    }

    public async Task<object> SaveSlaughterAsync(SaveSlaughterViewModel model, CancellationToken cancellationToken = default)
    {
        if (model.CarcassKg <= 0)
            throw new InvalidOperationException("Enter carcass weight (kg).");

        SlaughterRecord row;
        var isNew = model.Id is not > 0;
        if (!isNew)
            row = await _context.SlaughterRecords.FirstAsync(s => s.Id == model.Id, cancellationToken);
        else
        {
            row = new SlaughterRecord();
            _context.SlaughterRecords.Add(row);
        }

        row.Date = model.Date;
        row.GoatId = model.GoatId;
        row.TagText = model.TagText?.Trim();
        row.LiveWeightKg = model.LiveWeightKg;
        row.CarcassKg = model.CarcassKg;
        row.SaleAmount = model.SaleAmount;
        if (!string.IsNullOrWhiteSpace(model.Notes))
            row.Notes = model.Notes.Trim();

        if (isNew)
        {
            row.CarcassForm = MeatCarcassForms.Whole;
            row.RemainingKg = model.CarcassKg;
            row.HalfPieces = 1;
            row.WarehouseId = model.WarehouseId;
            row.UnitCostPerKg = model.CarcassKg > 0 && model.AnimalCost > 0
                ? model.AnimalCost / model.CarcassKg
                : 0;
        }

        row.UpdatedDate = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);

        if (isNew && model.WarehouseId is > 0 && model.CarcassKg > 0)
        {
            var meat = await _context.ProductCatalogItems.FirstOrDefaultAsync(c => c.Sku == "MEAT", cancellationToken);
            if (meat != null)
            {
                _context.StockMovements.Add(new StockMovement
                {
                    Date = model.Date,
                    Type = StockMovementType.Receive,
                    ProductId = meat.Id,
                    WarehouseId = model.WarehouseId.Value,
                    Qty = model.CarcassKg,
                    UnitCost = row.UnitCostPerKg,
                    Notes = $"Slaughter batch #{row.Id} · {row.TagText ?? "carcass"}",
                    CreatedDate = DateTime.UtcNow,
                    UpdatedDate = DateTime.UtcNow
                });
                await _context.SaveChangesAsync(cancellationToken);
            }
        }

        if (isNew && model.RemoveFromHerd && model.GoatId is > 0)
        {
            var goat = await _context.Goats.FirstOrDefaultAsync(g => g.Id == model.GoatId, cancellationToken);
            if (goat is { IsArchived: false })
            {
                goat.IsArchived = true;
                goat.ArchivedReason = "slaughtered";
                goat.ArchivedDate = model.Date;
                goat.UpdatedDate = DateTime.UtcNow;
                await _context.SaveChangesAsync(cancellationToken);

                var cost = model.AnimalCost > 0 ? model.AnimalCost : goat.PurchasePrice;
                if (cost > 0)
                {
                    _context.Expenses.Add(new Expense
                    {
                        Type = FinanceExpenseRules.LivestockLossSlaughterType,
                        Amount = cost,
                        Date = model.Date,
                        Comment = goat.Tag + " · slaughter → meat stock",
                        SourceType = FinanceSourceTypes.Death,
                        SourceId = goat.Id
                    });
                    await _context.SaveChangesAsync(cancellationToken);
                }
            }
        }

        return new { id = row.Id };
    }

    public async Task<object> SaveMeatSplitAsync(SaveMeatSplitViewModel model, CancellationToken cancellationToken = default)
    {
        var row = await _context.SlaughterRecords.FirstOrDefaultAsync(s => s.Id == model.SlaughterId, cancellationToken)
            ?? throw new InvalidOperationException("Choose a whole carcass.");

        if (!row.CarcassForm.Equals(MeatCarcassForms.Whole, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Only a whole carcass can be split.");
        if (row.RemainingKg <= 0.001m)
            throw new InvalidOperationException("That carcass is no longer in stock.");

        var total = row.RemainingKg;
        var halfA = model.HalfAKg > 0 ? model.HalfAKg : total / 2;
        if (halfA <= 0 || halfA >= total)
            throw new InvalidOperationException($"Half A must be between 0 and {total:0.##} kg.");

        row.CarcassForm = MeatCarcassForms.Half;
        row.HalfPieces = 2;
        if (!string.IsNullOrWhiteSpace(model.Note))
            row.Notes = string.IsNullOrWhiteSpace(row.Notes) ? model.Note.Trim() : row.Notes + " · " + model.Note.Trim();
        row.UpdatedDate = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);

        return new { id = row.Id, halfAKg = halfA, halfBKg = total - halfA };
    }

    public async Task<object> SaveMeatCutAsync(SaveMeatCutViewModel model, CancellationToken cancellationToken = default)
    {
        if (model.Cuts.Count == 0)
            throw new InvalidOperationException("Weigh at least one cut.");

        var row = await _context.SlaughterRecords.FirstOrDefaultAsync(s => s.Id == model.SlaughterId, cancellationToken)
            ?? throw new InvalidOperationException("Choose the carcass to cut.");
        if (row.RemainingKg <= 0.001m)
            throw new InvalidOperationException("That carcass is no longer in stock.");

        var store = await _context.Warehouses.FirstOrDefaultAsync(w => w.Id == model.CutWarehouseId && w.IsActive, cancellationToken)
            ?? throw new InvalidOperationException("Choose where the cuts are stored.");
        if (InferKind(store) != "meat_store")
            throw new InvalidOperationException("Cuts must go to a meat chiller / freezer.");

        var inKg = model.InputKg > 0 ? model.InputKg : row.RemainingKg;
        if (inKg > row.RemainingKg + 0.01m)
            throw new InvalidOperationException($"You cannot cut more than {row.RemainingKg:0.##} kg from this carcass.");

        var cutLines = model.Cuts.Where(c => c.Kg > 0 && c.ProductId > 0).ToList();
        var outKg = cutLines.Sum(c => c.Kg);
        if (outKg <= 0)
            throw new InvalidOperationException("Weigh at least one cut.");
        if (outKg > inKg + 0.01m)
            throw new InvalidOperationException($"Cuts weigh {outKg:0.##} kg, more than the {inKg:0.##} kg being cut.");

        var meat = await _context.ProductCatalogItems.FirstOrDefaultAsync(c => c.Sku == "MEAT", cancellationToken)
            ?? throw new InvalidOperationException("Meat product (MEAT) is not set up.");
        var carcassWh = row.WarehouseId ?? throw new InvalidOperationException("This carcass has no store — re-record slaughter with a chiller.");

        var totalCost = row.UnitCostPerKg * inKg;
        var method = (model.CostMethod ?? "weight").Equals("value", StringComparison.OrdinalIgnoreCase) ? "value" : "weight";
        var weights = cutLines.Select(c => c.Kg).ToList();
        if (method == "value")
        {
            var catalog = await _context.ProductCatalogItems.AsNoTracking()
                .Where(p => cutLines.Select(x => x.ProductId).Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, cancellationToken);
            var valueWeights = cutLines.Select(c => c.Kg * catalog.GetValueOrDefault(c.ProductId)?.DefaultPrice ?? 0).ToList();
            if (valueWeights.All(v => v > 0))
                weights = valueWeights;
            else
                method = "weight";
        }

        var weightSum = weights.Sum();
        var costs = new List<decimal>();
        var remainingCost = totalCost;
        for (var i = 0; i < cutLines.Count; i++)
        {
            if (i == cutLines.Count - 1)
                costs.Add(remainingCost);
            else
            {
                var share = weightSum > 0 ? totalCost * weights[i] / weightSum : 0;
                share = Math.Round(share, 2, MidpointRounding.AwayFromZero);
                costs.Add(share);
                remainingCost -= share;
            }
        }

        var meta = $"Cut from batch #{row.Id}";
        if (!string.IsNullOrWhiteSpace(model.Note))
            meta += " · " + model.Note.Trim();

        _context.StockMovements.Add(new StockMovement
        {
            Date = model.Date,
            Type = StockMovementType.Issue,
            ProductId = meat.Id,
            WarehouseId = carcassWh,
            Qty = inKg,
            UnitCost = row.UnitCostPerKg,
            Notes = meta,
            CreatedDate = DateTime.UtcNow,
            UpdatedDate = DateTime.UtcNow
        });

        for (var i = 0; i < cutLines.Count; i++)
        {
            var line = cutLines[i];
            var unitCost = line.Kg > 0 ? costs[i] / line.Kg : 0;
            _context.StockMovements.Add(new StockMovement
            {
                Date = model.Date,
                Type = StockMovementType.Receive,
                ProductId = line.ProductId,
                WarehouseId = store.Id,
                Qty = line.Kg,
                UnitCost = unitCost,
                Notes = meta,
                CreatedDate = DateTime.UtcNow,
                UpdatedDate = DateTime.UtcNow
            });
        }

        row.RemainingKg = Math.Max(0, row.RemainingKg - inKg);
        if (row.RemainingKg <= 0.001m)
            row.HalfPieces = 0;
        if (!string.IsNullOrWhiteSpace(model.Note))
            row.Notes = string.IsNullOrWhiteSpace(row.Notes) ? model.Note.Trim() : row.Notes + " · " + model.Note.Trim();
        row.UpdatedDate = DateTime.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);
        return new { ok = true, cutsKg = outKg, wasteKg = inKg - outKg, costMethod = method };
    }

    public Task<object> SaveProductSaleAsync(SaveProductSaleViewModel model, CancellationToken cancellationToken = default) =>
        _context.ExecuteInTransactionAsync(() => SaveProductSaleCoreAsync(model, cancellationToken), cancellationToken);

    private async Task<object> SaveProductSaleCoreAsync(SaveProductSaleViewModel model, CancellationToken cancellationToken)
    {
        if (model.Qty <= 0) throw new InvalidOperationException("Enter quantity sold.");
        var rate = model.Rate;
        if (rate <= 0 && model.Qty > 0)
        {
            if (model.Amount > 0)
                rate = model.Amount / model.Qty;
            else if (model.ProductId is > 0)
            {
                var catalogRate = await _context.ProductCatalogItems.AsNoTracking()
                    .Where(c => c.Id == model.ProductId)
                    .Select(c => c.DefaultPrice)
                    .FirstOrDefaultAsync(cancellationToken);
                if (catalogRate > 0) rate = catalogRate;
            }
        }

        var amount = model.Amount > 0 ? model.Amount : model.Qty * rate;
        var receivedNow = model.IsCredit ? Math.Max(0, model.ReceivedNow ?? 0) : amount;
        if (model.IsCredit && model.CustomerId is not > 0)
            throw new InvalidOperationException("Choose the customer for a credit or part-paid sale.");
        if (receivedNow > amount + 0.005m)
            throw new InvalidOperationException("Received now cannot be more than the sale amount.");
        MoneyAccount? receivedInto = null;
        if (receivedNow > 0)
        {
            if (model.AccountId is not > 0)
                throw new InvalidOperationException("Choose Received into: the Cash or Bank account that got the money.");
            receivedInto = await _context.MoneyAccounts.FirstOrDefaultAsync(a => a.Id == model.AccountId && a.IsActive, cancellationToken)
                ?? throw new InvalidOperationException("That Cash/Bank account was not found. Set up accounts under Finance → Bank & Cash.");
        }
        var isNew = model.Id is not > 0;
        ProductSale row;
        if (!isNew)
            row = await _context.ProductSales.FirstAsync(s => s.Id == model.Id, cancellationToken);
        else { row = new ProductSale(); _context.ProductSales.Add(row); }

        int? saleWarehouseId = model.WarehouseId;
        if (isNew && model.ProductId is > 0)
        {
            if (saleWarehouseId is null or <= 0)
            {
                var movesAll = await _context.StockMovements.AsNoTracking()
                    .Where(m => m.ProductId == model.ProductId)
                    .ToListAsync(cancellationToken);
                var best = ComputeBalances(movesAll)
                    .Where(b => b.productId == model.ProductId && b.qty > 0.0005m)
                    .OrderByDescending(b => b.qty)
                    .FirstOrDefault();
                if (best.productId > 0)
                    saleWarehouseId = best.warehouseId;
            }
            if (saleWarehouseId is > 0)
            {
                var moves = await _context.StockMovements.AsNoTracking()
                    .Where(m => m.ProductId == model.ProductId && m.WarehouseId == saleWarehouseId)
                    .ToListAsync(cancellationToken);
                var onHand = ComputeBalances(moves)
                    .FirstOrDefault(b => b.productId == model.ProductId && b.warehouseId == saleWarehouseId.Value).qty;
                if (model.Qty > onHand + 0.0005m)
                    throw new InvalidOperationException($"Not enough stock ({onHand:0.##} available).");
            }
            else
                throw new InvalidOperationException("No stock on hand for this product.");
        }

        if (isNew)
        {
            row.InvoiceNo = await NextProductSaleInvoiceNoAsync(model.Date, cancellationToken);
        }

        row.Date = model.Date;
        row.CustomerId = model.CustomerId;
        row.ProductId = model.ProductId;
        row.WarehouseId = saleWarehouseId ?? model.WarehouseId;
        row.ProductName = model.ProductName.Trim();
        row.Qty = model.Qty;
        row.Rate = rate;
        row.Amount = amount;
        row.IsCredit = model.IsCredit;
        row.AccountId = model.IsCredit ? null : receivedInto?.Id;
        row.Notes = AppendRecordedBy(model.Notes, model.RecordedBy);
        row.UpdatedDate = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);

        decimal? issueUnitCost = null;
        if (IsMilkProductName(row.ProductName)
            || (model.ProductId is > 0 && await _context.ProductCatalogItems.AsNoTracking()
                .Where(c => c.Id == model.ProductId)
                .Select(c => c.Sku)
                .FirstOrDefaultAsync(cancellationToken) is { } sku
                && sku.StartsWith("MILK", StringComparison.OrdinalIgnoreCase)))
        {
            var feedCost = await _farmMetrics.FeedCostPerLitreAsync(
                new DateOnly(model.Date.Year, model.Date.Month, 1),
                model.ProductId,
                cancellationToken);
            if (feedCost.CostPerLitre.HasValue)
                issueUnitCost = feedCost.CostPerLitre.Value;
        }

        var issueWh = row.WarehouseId;
        if (isNew && model.ProductId is > 0 && issueWh is > 0)
        {
            _context.StockMovements.Add(new StockMovement
            {
                Date = model.Date,
                Type = StockMovementType.Issue,
                ProductId = model.ProductId.Value,
                WarehouseId = issueWh.Value,
                Qty = model.Qty,
                UnitCost = issueUnitCost ?? 0,
                Notes = $"Sale · {row.InvoiceNo}",
                CreatedDate = DateTime.UtcNow,
                UpdatedDate = DateTime.UtcNow
            });
            await _context.SaveChangesAsync(cancellationToken);
        }

        var saleRef = LedgerSourceKey.ProductSale(row.Id);
        var saleTx = await _context.LedgerTransactions.FirstOrDefaultAsync(t => t.Reference == saleRef, cancellationToken);
        if (!row.IsCredit && amount > 0)
        {
            if (saleTx is null)
            {
                saleTx = new LedgerTransaction { Reference = saleRef, CreatedDate = DateTime.UtcNow };
                _context.LedgerTransactions.Add(saleTx);
            }
            saleTx.Date = row.Date;
            saleTx.Kind = LedgerTransactionKind.Income;
            saleTx.AccountId = receivedInto!.Id;
            saleTx.Amount = amount;
            saleTx.Category = "Product sale";
            saleTx.Notes = $"Sale {row.InvoiceNo} · {row.ProductName}";
            saleTx.UpdatedDate = DateTime.UtcNow;
            receivedInto.OpeningBalanceLocked = true;
        }
        else if (saleTx is not null)
            _context.LedgerTransactions.Remove(saleTx);
        await _context.SaveChangesAsync(cancellationToken);

        int? invoiceId = null;
        if (isNew && model.IsCredit && model.CustomerId is > 0 && amount > 0)
        {
            var due = model.DueDate ?? model.Date.AddDays(14);
            var desc = $"Product sale {row.InvoiceNo}: {row.ProductName} × {model.Qty}";
            if (!string.IsNullOrWhiteSpace(model.Notes)) desc += " — " + model.Notes.Trim();
            var inv = new CustomerInvoice
            {
                CustomerId = model.CustomerId.Value,
                Date = model.Date,
                DueDate = due,
                Description = desc,
                Amount = amount,
                PaidAmount = receivedNow,
                Status = receivedNow >= amount ? InvoiceStatus.Paid : receivedNow > 0 ? InvoiceStatus.Partial : InvoiceStatus.Open,
                CreatedDate = DateTime.UtcNow,
                UpdatedDate = DateTime.UtcNow
            };
            _context.CustomerInvoices.Add(inv);
            await _context.SaveChangesAsync(cancellationToken);
            invoiceId = inv.Id;
            if (receivedNow > 0)
            {
                _context.LedgerTransactions.Add(new LedgerTransaction
                {
                    Date = model.Date,
                    Kind = LedgerTransactionKind.InvoicePayment,
                    AccountId = receivedInto!.Id,
                    Amount = receivedNow,
                    Category = "Customer receipt",
                    Reference = $"invoice:{inv.Id}",
                    Notes = "Part payment · " + desc,
                    CreatedDate = DateTime.UtcNow,
                    UpdatedDate = DateTime.UtcNow
                });
                receivedInto.OpeningBalanceLocked = true;
                await _context.SaveChangesAsync(cancellationToken);
            }
        }

        return new { id = row.Id, invoiceId, invoiceNo = row.InvoiceNo };
    }

    private async Task<string> NextProductSaleInvoiceNoAsync(DateOnly date, CancellationToken cancellationToken)
    {
        var prefix = $"SF-{date:yyyyMM}-{_deviceCode.Trim().ToUpperInvariant()}-";
        var existing = await _context.ProductSales.AsNoTracking()
            .Where(s => s.InvoiceNo != null && s.InvoiceNo.StartsWith(prefix))
            .Select(s => s.InvoiceNo!)
            .ToListAsync(cancellationToken);
        var seq = existing.Count + 1;
        string candidate;
        do
        {
            candidate = FarmRecordNumberFormat.FormatSaleInvoice(_deviceCode, date, seq++);
        } while (existing.Any(x => string.Equals(x, candidate, StringComparison.OrdinalIgnoreCase)));
        return candidate;
    }

    public Task<object> SavePasteurizationAsync(SavePasteurizationViewModel model, CancellationToken cancellationToken = default) =>
        _context.ExecuteInTransactionAsync(() => SavePasteurizationCoreAsync(model, cancellationToken), cancellationToken);

    private async Task<object> SavePasteurizationCoreAsync(SavePasteurizationViewModel model, CancellationToken cancellationToken)
    {
        if (model.InputLiters <= 0 || model.OutputLiters <= 0)
            throw new InvalidOperationException("Enter raw and pasteurized litres.");
        if (model.OutputLiters > model.InputLiters)
            throw new InvalidOperationException("Pasteurized litres cannot exceed raw litres taken.");

        var rawWh = await _context.Warehouses.FirstOrDefaultAsync(w => w.Id == model.SourceWarehouseId && w.IsActive, cancellationToken)
            ?? throw new InvalidOperationException("Choose a valid raw milk tank.");
        var pastWh = await _context.Warehouses.FirstOrDefaultAsync(w => w.Id == model.DestWarehouseId && w.IsActive, cancellationToken)
            ?? throw new InvalidOperationException("Choose a valid pasteurized milk tank.");
        if (InferKind(rawWh) != "raw_tank" || InferKind(pastWh) != "past_tank")
            throw new InvalidOperationException("Pasteurization must go from a raw tank to a pasteurized tank.");

        var rawProduct = await _context.ProductCatalogItems.FirstOrDefaultAsync(c => c.Sku == "MILK-RAW", cancellationToken)
            ?? throw new InvalidOperationException("Raw milk product (MILK-RAW) is not set up.");
        var pastProduct = await _context.ProductCatalogItems.FirstOrDefaultAsync(c => c.Sku == "MILK-PAST", cancellationToken)
            ?? throw new InvalidOperationException("Pasteurized milk product (MILK-PAST) is not set up.");

        var runRef = string.IsNullOrWhiteSpace(model.RunRef) ? $"PZ-{model.Date:yyyyMMdd}" : model.RunRef.Trim();
        var meta = new List<string> { runRef };
        if (!string.IsNullOrWhiteSpace(model.HeatTempC)) meta.Add($"heat {model.HeatTempC}°C");
        if (!string.IsNullOrWhiteSpace(model.CoolTempC)) meta.Add($"cool {model.CoolTempC}°C");
        if (!string.IsNullOrWhiteSpace(model.Note)) meta.Add(model.Note.Trim());
        if (!string.IsNullOrWhiteSpace(model.RecordedBy)) meta.Add($"Recorded by: {model.RecordedBy.Trim()}");
        var note = string.Join(" · ", meta);

        _context.StockMovements.Add(new StockMovement
        {
            Date = model.Date,
            Type = StockMovementType.Issue,
            ProductId = rawProduct.Id,
            WarehouseId = rawWh.Id,
            Qty = model.InputLiters,
            Notes = note
        });
        _context.StockMovements.Add(new StockMovement
        {
            Date = model.Date,
            Type = StockMovementType.Receive,
            ProductId = pastProduct.Id,
            WarehouseId = pastWh.Id,
            Qty = model.OutputLiters,
            Notes = note
        });

        if (model.ProcessCost > 0)
        {
            if (model.PaidFromAccountId is not > 0)
                throw new InvalidOperationException("Choose Paid from: Cash or a Bank account (same as Accounting → Expenses).");
            var acct = await _context.MoneyAccounts.FirstOrDefaultAsync(
                a => a.Id == model.PaidFromAccountId && a.IsActive, cancellationToken);
            if (acct is null)
                throw new InvalidOperationException("That payment account was not found. Set up accounts under Finance → Bank & Cash.");

            const string expenseType = "Milk processing";
            var processExpense = new Expense
            {
                Type = expenseType,
                Amount = model.ProcessCost,
                Date = model.Date,
                Comment = $"{runRef} · Pasteurization{(string.IsNullOrWhiteSpace(model.Note) ? "" : " · " + model.Note.Trim())}",
                SourceType = FinanceSourceTypes.MilkProcessing
            };
            _context.Expenses.Add(processExpense);
            await _context.SaveChangesAsync(cancellationToken);
            _context.LedgerTransactions.Add(new LedgerTransaction
            {
                Date = model.Date,
                Kind = LedgerTransactionKind.Expense,
                AccountId = acct.Id,
                Amount = model.ProcessCost,
                Category = expenseType,
                Reference = $"fin-expense:{processExpense.Id}",
                Notes = $"Pasteurization {runRef} · {rawWh.Name} → {pastWh.Name}"
            });
            acct.OpeningBalanceLocked = true;
        }

        await _context.SaveChangesAsync(cancellationToken);
        return new { ok = true, runRef };
    }

    public Task<object> SaveTransportShipmentAsync(SaveTransportShipmentViewModel model, CancellationToken cancellationToken = default) =>
        _context.ExecuteInTransactionAsync(() => SaveTransportShipmentCoreAsync(model, cancellationToken), cancellationToken);

    private async Task<object> SaveTransportShipmentCoreAsync(SaveTransportShipmentViewModel model, CancellationToken cancellationToken)
    {
        if (model.Qty <= 0) throw new InvalidOperationException("Enter the total quantity moved.");
        if (string.IsNullOrWhiteSpace(model.ToLocation)) throw new InvalidOperationException("Enter the destination city or route.");
        if (model.Cost < 0) throw new InvalidOperationException("Transport cost cannot be negative.");
        MoneyAccount? paidFrom = null;
        if (model.Cost > 0)
        {
            if (model.PaidFromAccountId is not > 0)
                throw new InvalidOperationException("Choose Paid from: the Cash or Bank account that paid for the transport.");
            paidFrom = await _context.MoneyAccounts.FirstOrDefaultAsync(
                    a => a.Id == model.PaidFromAccountId && a.IsActive, cancellationToken)
                ?? throw new InvalidOperationException("That payment account was not found. Set up accounts under Finance → Bank & Cash.");
        }

        var cpu = model.Qty > 0 ? model.Cost / model.Qty : 0;
        var refNo = string.IsNullOrWhiteSpace(model.DispatchRef)
            ? $"TR-{DateTime.UtcNow:yyyyMMddHHmmss}"
            : model.DispatchRef.Trim();
        var from = string.IsNullOrWhiteSpace(model.FromLocation) ? "Farm" : model.FromLocation.Trim();
        var to = model.ToLocation.Trim();
        var noteParts = new List<string> { refNo, $"{model.ShipmentType} {model.Qty} {model.Unit}", $"{from} to {to}", $"{cpu:N2}/{model.Unit}" };
        if (!string.IsNullOrWhiteSpace(model.Note)) noteParts.Add(model.Note.Trim());
        var expenseComment = string.Join(" · ", noteParts);

        var row = new TransportShipment
        {
            Date = model.Date,
            ShipmentType = model.ShipmentType.Trim(),
            Qty = model.Qty,
            Unit = model.Unit.Trim(),
            FromLocation = from,
            ToLocation = to,
            Cost = model.Cost,
            CostPerUnit = cpu,
            Transporter = model.Transporter?.Trim(),
            DispatchRef = refNo,
            Note = model.Note?.Trim(),
            PaidFromAccountId = model.PaidFromAccountId,
            CreatedDate = DateTime.UtcNow,
            UpdatedDate = DateTime.UtcNow
        };
        _context.TransportShipments.Add(row);
        await _context.SaveChangesAsync(cancellationToken);

        if (model.Cost > 0)
        {
            const string expenseType = "Transport / delivery";
            var expense = new Expense
            {
                Type = expenseType,
                Amount = model.Cost,
                Date = model.Date,
                Comment = expenseComment,
                SourceType = FinanceSourceTypes.Transport,
                SourceId = row.Id,
                CreatedDate = DateTime.UtcNow,
                UpdatedDate = DateTime.UtcNow
            };
            _context.Expenses.Add(expense);
            await _context.SaveChangesAsync(cancellationToken);
            row.ExpenseId = expense.Id;

            await _cashMovement.SyncAsync(
                $"fin-expense:{expense.Id}",
                model.Date,
                model.Cost,
                paidFrom!.Id,
                LedgerTransactionKind.Expense,
                expenseType,
                $"Transport {refNo} · {model.ShipmentType} · {from} to {to}",
                cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
            row.LedgerTransactionId = await _context.LedgerTransactions.AsNoTracking()
                .Where(t => t.Reference == $"fin-expense:{expense.Id}")
                .Select(t => t.Id)
                .FirstOrDefaultAsync(cancellationToken);
        }

        if (model.ShipmentType.Contains("milk", StringComparison.OrdinalIgnoreCase) &&
            model.Unit.Equals("L", StringComparison.OrdinalIgnoreCase))
        {
            if (model.LinkedProductSaleId is > 0)
            {
                var sale = await _context.ProductSales.FirstOrDefaultAsync(s => s.Id == model.LinkedProductSaleId, cancellationToken)
                    ?? throw new InvalidOperationException("Linked milk sale was not found.");
                if (!FinanceIncomeRules.IsMilkProduct(sale.ProductName))
                    throw new InvalidOperationException("Linked sale is not a milk sale.");
                if (sale.Qty + 0.01m < model.Qty)
                    throw new InvalidOperationException("Transport quantity cannot exceed the linked sale quantity.");
            }
            else if (!model.RecordAsFarmLoss)
            {
                throw new InvalidOperationException(
                    "Milk transport must be linked to a Products sale or marked as farm loss (tank reduction).");
            }
            else
            {
                _context.MilkWastes.Add(new MilkWaste
                {
                    Date = model.Date,
                    Liters = model.Qty,
                    Notes = $"Transport {refNo} to {to}"
                });
                await _context.SaveChangesAsync(cancellationToken);
            }
        }

        row.UpdatedDate = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        return new { id = row.Id, dispatchRef = refNo };
    }

    public async Task<bool> DeleteTransportShipmentAsync(int id, CancellationToken cancellationToken = default)
    {
        var row = await _context.TransportShipments.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (row is null) return false;
        if (row.ExpenseId is > 0)
        {
            var exp = await _context.Expenses.FirstOrDefaultAsync(e => e.Id == row.ExpenseId, cancellationToken);
            if (exp is not null) _context.Expenses.Remove(exp);
        }
        var expenseRef = row.ExpenseId is > 0 ? $"fin-expense:{row.ExpenseId}" : null;
        var linked = await _context.LedgerTransactions
            .Where(t => t.Id == row.LedgerTransactionId || (expenseRef != null && t.Reference == expenseRef))
            .ToListAsync(cancellationToken);
        _context.LedgerTransactions.RemoveRange(linked);
        _context.TransportShipments.Remove(row);
        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public Task<object> SaveProductCostAllocationAsync(SaveProductCostAllocationViewModel model, CancellationToken cancellationToken = default) =>
        _context.ExecuteInTransactionAsync(() => SaveProductCostAllocationCoreAsync(model, cancellationToken), cancellationToken);

    private async Task<object> SaveProductCostAllocationCoreAsync(SaveProductCostAllocationViewModel model, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(model.CostType)) throw new InvalidOperationException("Choose a cost type.");
        if (model.Amount <= 0) throw new InvalidOperationException("Enter the amount.");
        var scope = (model.Scope ?? "general").Trim().ToLowerInvariant();
        if (scope == "product" && model.ProductId is not > 0)
            throw new InvalidOperationException("Choose the product for this allocation.");
        if (model.PaidFromAccountId is not > 0)
            throw new InvalidOperationException("Choose Paid from: the Cash or Bank account that paid this cost.");
        var paidFrom = await _context.MoneyAccounts.FirstOrDefaultAsync(
                a => a.Id == model.PaidFromAccountId && a.IsActive, cancellationToken)
            ?? throw new InvalidOperationException("That payment account was not found. Set up accounts under Finance → Bank & Cash.");

        var productId = model.ProductId;
        if (productId is not > 0 && !string.IsNullOrWhiteSpace(model.Ref) &&
            (scope == "shipment" || scope == "batch"))
        {
            var refText = model.Ref.Trim();
            if (int.TryParse(refText, out var moveId))
            {
                var move = await _context.StockMovements.AsNoTracking()
                    .FirstOrDefaultAsync(m => m.Id == moveId, cancellationToken);
                if (move is not null) productId = move.ProductId;
            }
        }

        var noteParts = new List<string>();
        if (scope != "general") noteParts.Add($"Allocated: {scope}" + (string.IsNullOrWhiteSpace(model.Ref) ? "" : " " + model.Ref.Trim()));
        if (!string.IsNullOrWhiteSpace(model.Note)) noteParts.Add(model.Note.Trim());
        var expenseComment = noteParts.Count > 0 ? string.Join(" · ", noteParts) : model.CostType.Trim();

        var row = new ProductCostAllocation
        {
            Date = model.Date,
            CostType = model.CostType.Trim(),
            Amount = model.Amount,
            Scope = scope,
            ProductId = productId,
            Ref = model.Ref?.Trim(),
            Qty = model.Qty,
            Note = model.Note?.Trim(),
            CreatedDate = DateTime.UtcNow,
            UpdatedDate = DateTime.UtcNow
        };
        _context.ProductCostAllocations.Add(row);

        var expense = new Expense
        {
            Type = model.CostType.Trim(),
            Amount = model.Amount,
            Date = model.Date,
            Comment = expenseComment,
            SourceType = FinanceSourceTypes.ProductCostAllocation,
            CreatedDate = DateTime.UtcNow,
            UpdatedDate = DateTime.UtcNow
        };
        _context.Expenses.Add(expense);
        await _context.SaveChangesAsync(cancellationToken);
        row.ExpenseId = expense.Id;
        expense.SourceId = row.Id;
        row.UpdatedDate = DateTime.UtcNow;
        _context.LedgerTransactions.Add(new LedgerTransaction
        {
            Date = model.Date,
            Kind = LedgerTransactionKind.Expense,
            AccountId = paidFrom.Id,
            Amount = model.Amount,
            Category = expense.Type,
            Reference = $"fin-expense:{expense.Id}",
            Notes = $"{expense.Type} · {expenseComment}",
            CreatedDate = DateTime.UtcNow,
            UpdatedDate = DateTime.UtcNow
        });
        paidFrom.OpeningBalanceLocked = true;
        await _context.SaveChangesAsync(cancellationToken);
        return new { id = row.Id };
    }

    public async Task<bool> DeleteProductCostAllocationAsync(int id, CancellationToken cancellationToken = default)
    {
        var row = await _context.ProductCostAllocations.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (row is null) return false;
        if (row.ExpenseId is > 0)
        {
            var exp = await _context.Expenses.FirstOrDefaultAsync(e => e.Id == row.ExpenseId, cancellationToken);
            if (exp is not null) _context.Expenses.Remove(exp);
            var expRef = $"fin-expense:{row.ExpenseId}";
            _context.LedgerTransactions.RemoveRange(
                await _context.LedgerTransactions.Where(t => t.Reference == expRef).ToListAsync(cancellationToken));
        }
        _context.ProductCostAllocations.Remove(row);
        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<object> SaveProductPricingAsync(SaveProductPricingViewModel model, CancellationToken cancellationToken = default)
    {
        if (model.ProductId <= 0) throw new InvalidOperationException("Select a product.");
        var product = await _context.ProductCatalogItems.FirstOrDefaultAsync(p => p.Id == model.ProductId, cancellationToken)
            ?? throw new InvalidOperationException("Product not found.");
        var row = await _context.ProductPricingProfiles.FirstOrDefaultAsync(p => p.ProductId == model.ProductId, cancellationToken);
        if (row is null)
        {
            row = new ProductPricingProfile { ProductId = model.ProductId, CreatedDate = DateTime.UtcNow };
            _context.ProductPricingProfiles.Add(row);
        }
        row.BaseCost = model.Base;
        row.PackagingCost = model.Packaging;
        row.TransportCost = model.Transport;
        row.StorageCost = model.Storage;
        row.OtherCost = model.Other;
        row.SellPrice = model.Sell;
        row.UpdatedDate = DateTime.UtcNow;
        if (model.Sell > 0)
        {
            product.DefaultPrice = model.Sell;
            product.UpdatedDate = DateTime.UtcNow;
        }
        await _context.SaveChangesAsync(cancellationToken);
        return new { id = row.Id, productId = row.ProductId };
    }

    public async Task<bool> DeleteProductPricingAsync(int productId, CancellationToken cancellationToken = default)
    {
        if (productId <= 0) return false;
        var row = await _context.ProductPricingProfiles.FirstOrDefaultAsync(p => p.ProductId == productId, cancellationToken);
        if (row is null) return false;
        _context.ProductPricingProfiles.Remove(row);
        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<object> SaveDeliveryRouteAsync(SaveDeliveryRouteViewModel model, CancellationToken cancellationToken = default)
    {
        var name = (model.Name ?? "").Trim();
        if (name.Length == 0) throw new InvalidOperationException("Enter destination / route name.");
        if (model.ProductId <= 0) throw new InvalidOperationException("Select a product.");
        if (model.Qty <= 0) throw new InvalidOperationException("Enter typical shipment quantity.");
        if (model.Cost < 0) throw new InvalidOperationException("Enter transport cost.");
        var row = new DeliveryRoutePricing
        {
            Name = name,
            ProductId = model.ProductId,
            TypicalQty = model.Qty,
            TransportCost = model.Cost,
            CreatedDate = DateTime.UtcNow,
            UpdatedDate = DateTime.UtcNow
        };
        _context.DeliveryRoutePricings.Add(row);
        await _context.SaveChangesAsync(cancellationToken);
        return new { id = row.Id };
    }

    public async Task<bool> DeleteDeliveryRouteAsync(int id, CancellationToken cancellationToken = default)
    {
        var row = await _context.DeliveryRoutePricings.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (row is null) return false;
        _context.DeliveryRoutePricings.Remove(row);
        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<object> SaveClientProductPriceAsync(SaveClientProductPriceViewModel model, CancellationToken cancellationToken = default)
    {
        if (model.ClientId <= 0) throw new InvalidOperationException("Select a client.");
        if (model.ProductId <= 0) throw new InvalidOperationException("Select a product.");
        if (model.Rate <= 0) throw new InvalidOperationException("Enter special rate.");
        var row = await _context.ClientProductPrices
            .FirstOrDefaultAsync(x => x.CustomerId == model.ClientId && x.ProductId == model.ProductId, cancellationToken);
        if (row is null)
        {
            row = new ClientProductPrice
            {
                CustomerId = model.ClientId,
                ProductId = model.ProductId,
                CreatedDate = DateTime.UtcNow
            };
            _context.ClientProductPrices.Add(row);
        }
        row.Rate = model.Rate;
        row.UpdatedDate = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        return new { id = row.Id };
    }

    public async Task<bool> DeleteClientProductPriceAsync(int id, CancellationToken cancellationToken = default)
    {
        var row = await _context.ClientProductPrices.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (row is null) return false;
        _context.ClientProductPrices.Remove(row);
        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task SaveProductDropdownOptionsAsync(Dictionary<string, List<string>> options, CancellationToken cancellationToken = default)
    {
        var cleaned = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, values) in options)
        {
            if (string.IsNullOrWhiteSpace(key)) continue;
            var list = (values ?? [])
                .Select(v => v.Trim())
                .Where(v => v.Length > 0 && !v.StartsWith("__", StringComparison.Ordinal))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (list.Count > 0) cleaned[key] = list;
        }
        var json = JsonSerializer.Serialize(cleaned);
        var row = await _context.AppSettings.FirstOrDefaultAsync(s => s.Key == AppSettingKeys.ProductDropdownOptions, cancellationToken);
        if (row is null)
            _context.AppSettings.Add(new AppSetting { Key = AppSettingKeys.ProductDropdownOptions, Value = json });
        else
            row.Value = json;
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task SaveCustomMilkingSessionsAsync(IReadOnlyList<string> sessions, CancellationToken cancellationToken = default)
    {
        var cleaned = sessions
            .Select(s => s.Trim())
            .Where(s => s.Length > 0 && !s.StartsWith("__", StringComparison.Ordinal))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var json = JsonSerializer.Serialize(cleaned);
        var row = await _context.AppSettings.FirstOrDefaultAsync(s => s.Key == AppSettingKeys.ProductMilkingSessions, cancellationToken);
        if (row is null)
            _context.AppSettings.Add(new AppSetting { Key = AppSettingKeys.ProductMilkingSessions, Value = json });
        else
            row.Value = json;
        await _context.SaveChangesAsync(cancellationToken);
    }

    private async Task<IReadOnlyList<string>> LoadCustomMilkingSessionsAsync(CancellationToken cancellationToken)
    {
        var row = await _context.AppSettings.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == AppSettingKeys.ProductMilkingSessions, cancellationToken);
        if (string.IsNullOrWhiteSpace(row?.Value)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<string>>(row.Value)?
                .Where(s => !string.IsNullOrWhiteSpace(s)).ToList() ?? [];
        }
        catch { return []; }
    }

    private async Task<Dictionary<string, List<string>>> LoadProductDropdownOptionsAsync(CancellationToken cancellationToken)
    {
        var row = await _context.AppSettings.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == AppSettingKeys.ProductDropdownOptions, cancellationToken);
        if (string.IsNullOrWhiteSpace(row?.Value)) return new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, List<string>>>(row.Value)
                   ?? new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static string GoatStatusKey(GoatStatus status) => status switch
    {
        GoatStatus.Kid => "kid",
        GoatStatus.Milking => "milking",
        GoatStatus.Pregnant => "pregnant",
        GoatStatus.Dry => "dry",
        GoatStatus.Buck => "buck",
        GoatStatus.Sale => "sale",
        GoatStatus.Meat => "meat",
        _ => status.ToString().ToLowerInvariant()
    };

    private static string GoatStatusLabel(GoatStatus status) => status switch
    {
        GoatStatus.Kid => "Kid",
        GoatStatus.Milking => "Milking",
        GoatStatus.Pregnant => "Pregnant",
        GoatStatus.Dry => "Dry",
        GoatStatus.Buck => "Buck",
        GoatStatus.Sale => "For sale",
        GoatStatus.Meat => "Meat",
        _ => status.ToString()
    };

    private static ProductCostAllocationRowViewModel MapCostAllocationRow(
        ProductCostAllocation c, IReadOnlyList<ProductCatalogItem> catalog)
    {
        var p = c.ProductId is > 0 ? catalog.FirstOrDefault(x => x.Id == c.ProductId) : null;
        return new ProductCostAllocationRowViewModel
        {
            Id = c.Id,
            DateDisplay = c.Date.ToString("yyyy-MM-dd"),
            CostType = c.CostType,
            Amount = c.Amount,
            Scope = c.Scope,
            ProductId = c.ProductId,
            ProductName = p?.Name,
            Ref = c.Ref,
            Qty = c.Qty,
            Note = c.Note
        };
    }

    private static TransportShipmentRowViewModel MapTransportRow(TransportShipment t) => new()
    {
        Id = t.Id,
        DateDisplay = t.Date.ToString("yyyy-MM-dd"),
        ShipmentType = t.ShipmentType,
        Qty = t.Qty,
        Unit = t.Unit,
        FromLocation = t.FromLocation,
        ToLocation = t.ToLocation,
        Cost = t.Cost,
        CostPerUnit = t.CostPerUnit,
        Transporter = t.Transporter,
        DispatchRef = t.DispatchRef,
        Note = t.Note
    };

    private static SlaughterRowViewModel MapSlaughterRow(SlaughterRecord s)
    {
        var remaining = s.RemainingKg > 0 ? s.RemainingKg : s.CarcassKg;
        return new SlaughterRowViewModel
        {
            Id = s.Id,
            DateDisplay = s.Date.ToString("yyyy-MM-dd"),
            Tag = s.Goat?.Tag ?? s.TagText ?? "",
            Breed = s.Goat?.Breed ?? "",
            LiveWeightKg = s.LiveWeightKg,
            CarcassKg = s.CarcassKg,
            SaleAmount = s.SaleAmount,
            CarcassForm = string.IsNullOrWhiteSpace(s.CarcassForm) ? MeatCarcassForms.Whole : s.CarcassForm,
            RemainingKg = remaining,
            HalfPieces = s.HalfPieces > 0 ? s.HalfPieces : 1,
            WarehouseId = s.WarehouseId,
            UnitCostPerKg = s.UnitCostPerKg
        };
    }

    private static List<MilkingSessionRowViewModel> MapSessions(
        IEnumerable<MilkingSession> sessions,
        IReadOnlyList<Warehouse> warehouses,
        IReadOnlyList<StockMovement>? milkReceiveHints = null)
    {
        var whNames = warehouses.ToDictionary(w => w.Id, w => w.Name);
        return sessions.Select(s =>
        {
            var (goats, whId, recordedBy) = ParseMilkingSessionMeta(s.Notes);
            if (whId <= 0 && milkReceiveHints is { Count: > 0 })
                whId = InferMilkingWarehouseId(s, milkReceiveHints);
            whNames.TryGetValue(whId, out var whName);
            return new MilkingSessionRowViewModel
            {
                Id = s.Id,
                DateDisplay = s.Date.ToString("yyyy-MM-dd"),
                Session = s.Session,
                Breed = s.Breed,
                Liters = s.Liters,
                RejectedLiters = s.RejectedLiters,
                GoatCount = goats,
                WarehouseName = string.IsNullOrWhiteSpace(whName) ? null : whName,
                RecordedBy = recordedBy
            };
        }).ToList();
    }

    private static int InferMilkingWarehouseId(MilkingSession session, IReadOnlyList<StockMovement> moves)
    {
        var sessionToken = $"Milking session {session.Session}";
        foreach (var m in moves)
        {
            if (m.Date != session.Date || m.Type != StockMovementType.Receive)
                continue;
            if (m.Product?.Sku is not ("MILK-RAW" or "milk-raw"))
                continue;
            if (string.IsNullOrEmpty(m.Notes) || !m.Notes.Contains(sessionToken, StringComparison.OrdinalIgnoreCase))
                continue;
            if (Math.Abs(m.Qty - Math.Max(0, session.Liters - session.RejectedLiters)) > 0.05m)
                continue;
            return m.WarehouseId;
        }

        return moves
            .Where(m => m.Date == session.Date && m.Type == StockMovementType.Receive
                        && m.Product?.Sku is "MILK-RAW" or "milk-raw")
            .OrderByDescending(m => m.Id)
            .Select(m => m.WarehouseId)
            .FirstOrDefault();
    }

    private static (int Goats, int WarehouseId, string? RecordedBy) ParseMilkingSessionMeta(string? notes)
    {
        if (string.IsNullOrWhiteSpace(notes)) return (0, 0, null);
        try
        {
            using var doc = JsonDocument.Parse(notes);
            var goats = doc.RootElement.TryGetProperty("goats", out var g) ? g.GetInt32() : 0;
            var wh = doc.RootElement.TryGetProperty("wh", out var w) ? w.GetInt32() : 0;
            string? recordedBy = null;
            if (doc.RootElement.TryGetProperty("recordedBy", out var rb) && rb.ValueKind == JsonValueKind.String)
                recordedBy = rb.GetString();
            return (goats, wh, recordedBy);
        }
        catch
        {
            return (0, 0, null);
        }
    }

    private async Task<IReadOnlyList<ProductSaleRowViewModel>> MapProductSalesAsync(
        IReadOnlyList<ProductSale> sales,
        Dictionary<string, FeedCostPerLitreResult> feedCostPerLitreByMonth,
        CancellationToken cancellationToken)
    {
        var rows = new List<ProductSaleRowViewModel>(sales.Count);
        foreach (var s in sales)
        {
            var rate = s.Rate > 0 ? s.Rate : (s.Qty > 0 ? s.Amount / s.Qty : 0);
            decimal? cost = null;
            if (IsMilkSale(s))
            {
                var key = $"{s.Date.Year:D4}-{s.Date.Month:D2}|{s.ProductId ?? 0}";
                if (!feedCostPerLitreByMonth.TryGetValue(key, out var perL))
                {
                    perL = await _farmMetrics.FeedCostPerLitreAsync(
                        new DateOnly(s.Date.Year, s.Date.Month, 1),
                        s.ProductId,
                        cancellationToken);
                    feedCostPerLitreByMonth[key] = perL;
                }

                if (perL.CostPerLitre.HasValue)
                    cost = s.Qty * perL.CostPerLitre.Value;
            }

            rows.Add(new ProductSaleRowViewModel
            {
                Id = s.Id,
                DateDisplay = s.Date.ToString("yyyy-MM-dd"),
                InvoiceNo = s.InvoiceNo,
                ProductName = s.ProductName,
                Customer = s.Customer?.Name,
                Qty = s.Qty,
                Rate = rate,
                Amount = s.Amount,
                CostAmount = cost,
                MarginAmount = cost.HasValue ? s.Amount - cost.Value : null,
                IsCredit = s.IsCredit
            });
        }

        return rows;
    }

    private static bool IsMilkSale(ProductSale sale) =>
        IsMilkProductName(sale.ProductName)
        || (sale.Product?.Sku?.StartsWith("MILK", StringComparison.OrdinalIgnoreCase) ?? false);

    private static bool IsMilkProductName(string? name) =>
        !string.IsNullOrWhiteSpace(name)
        && name.Contains("milk", StringComparison.OrdinalIgnoreCase);

    private static string AppendRecordedBy(string? notes, string? recordedBy)
    {
        if (string.IsNullOrWhiteSpace(recordedBy)) return notes?.Trim() ?? "";
        var tag = $"Recorded by: {recordedBy.Trim()}";
        if (string.IsNullOrWhiteSpace(notes)) return tag;
        if (notes.Contains("Recorded by:", StringComparison.OrdinalIgnoreCase)) return notes.Trim();
        return $"{tag} · {notes.Trim()}";
    }

    private static IReadOnlyList<decimal> DistributeProportionally(decimal total, IReadOnlyList<int> weights)
    {
        if (weights.Count == 0) return [];
        var sum = weights.Sum();
        if (sum <= 0 || total <= 0)
            return weights.Select(_ => 0m).ToList();

        var parts = new List<decimal>(weights.Count);
        var allocated = 0m;
        for (var i = 0; i < weights.Count; i++)
        {
            if (i == weights.Count - 1)
                parts.Add(Math.Round(total - allocated, 2, MidpointRounding.AwayFromZero));
            else
            {
                var share = Math.Round(total * weights[i] / sum, 2, MidpointRounding.AwayFromZero);
                parts.Add(share);
                allocated += share;
            }
        }

        return parts;
    }

    private readonly record struct BalanceRow(int productId, int warehouseId, decimal qty);

    private static List<BalanceRow> ComputeBalances(IReadOnlyList<StockMovement> moves)
    {
        var qty = new Dictionary<(int product, int wh), decimal>();
        foreach (var m in moves.OrderBy(x => x.Date).ThenBy(x => x.Id))
        {
            var key = (m.ProductId, m.WarehouseId);
            qty.TryAdd(key, 0);
            qty[key] += m.Type switch
            {
                StockMovementType.Receive or StockMovementType.Adjust => m.Qty,
                StockMovementType.Issue or StockMovementType.Spoilage => -m.Qty,
                StockMovementType.Transfer => -m.Qty,
                _ => 0
            };
            if (m.Type == StockMovementType.Transfer && m.ToWarehouseId is > 0)
            {
                var key2 = (m.ProductId, m.ToWarehouseId.Value);
                qty.TryAdd(key2, 0);
                qty[key2] += m.Qty;
            }
        }

        return qty.Select(kv => new BalanceRow(kv.Key.product, kv.Key.wh, kv.Value)).ToList();
    }

    private static decimal ComputeStockValue(IReadOnlyList<ProductCatalogItem> catalog, IReadOnlyList<StockMovement> moves)
    {
        var price = catalog.ToDictionary(c => c.Id, c => c.DefaultPrice);
        decimal total = 0;
        foreach (var b in ComputeBalances(moves))
        {
            if (b.qty <= 0) continue;
            total += b.qty * price.GetValueOrDefault(b.productId, 0);
        }
        return total;
    }

    private static void SyncTankDisplayQty(List<WarehouseRowViewModel> whRows, string kind, decimal totalLiters)
    {
        var tanks = whRows.Where(w => w.Kind == kind && w.IsActive).ToList();
        if (tanks.Count == 0 || totalLiters <= 0) return;
        if (tanks.Sum(t => t.LitersOrKg) > 0.0001m) return;
        tanks[0].LitersOrKg = totalLiters;
    }

    private static decimal SumWarehouseQty(
        IReadOnlyList<BalanceRow> balances, int warehouseId, string kind,
        int? rawProductId, int? pastProductId, IReadOnlyList<ProductCatalogItem> catalog)
    {
        decimal Sum(int? pid) => balances.Where(b => b.warehouseId == warehouseId && (!pid.HasValue || b.productId == pid))
            .Sum(b => b.qty);
        return kind switch
        {
            "raw_tank" => Sum(rawProductId),
            "past_tank" => Sum(pastProductId),
            "dairy_store" => balances.Where(b => b.warehouseId == warehouseId).Sum(b =>
            {
                var p = catalog.FirstOrDefault(c => c.Id == b.productId);
                return p != null && !p.Sku.StartsWith("MILK-", StringComparison.OrdinalIgnoreCase) ? b.qty : 0;
            }),
            "meat_store" => balances.Where(b => b.warehouseId == warehouseId).Sum(b => b.qty),
            _ => Sum(null)
        };
    }

    internal static string InferKind(Warehouse w)
    {
        var loc = (w.Location ?? "").Trim().ToLowerInvariant();
        if (loc is "raw_tank" or "past_tank" or "dairy_store" or "meat_store" or "other") return loc;
        var name = w.Name.ToLowerInvariant();
        if (name.Contains("pasteur")) return "past_tank";
        if (name.Contains("raw") && name.Contains("tank")) return "raw_tank";
        if (name.Contains("cold") || name.Contains("dairy")) return "dairy_store";
        if (name.Contains("meat") || name.Contains("chiller") || name.Contains("freezer")) return "meat_store";
        if (name.Contains("tank")) return "raw_tank";
        return "other";
    }

    private static DateTime ParseMonth(string? month)
    {
        if (!string.IsNullOrWhiteSpace(month) && DateTime.TryParse(month + "-01", out var parsed))
            return parsed;
        return DateTime.Today;
    }
}
