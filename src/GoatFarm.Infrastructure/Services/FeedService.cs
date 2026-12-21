using System.Text.Json;

using GoatFarm.Application.Common;

using GoatFarm.Application.Interfaces;

using GoatFarm.Application.ViewModels.Feed;

using GoatFarm.Domain.Constants;

using GoatFarm.Domain.Entities;

using GoatFarm.Domain.Enums;

using GoatFarm.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;



namespace GoatFarm.Infrastructure.Services;



public class FeedService : IFeedService

{

    private static readonly GoatStatus[] StatusOrder =

    [

        GoatStatus.Kid, GoatStatus.Meat, GoatStatus.Milking, GoatStatus.Pregnant,

        GoatStatus.Dry, GoatStatus.Buck, GoatStatus.Sale

    ];



    private readonly GoatFarmDbContext _context;

    private readonly IGoatService _goatService;

    private readonly IMilkService _milkService;
    private readonly IFarmMetricsService _farmMetrics;



    public FeedService(GoatFarmDbContext context, IGoatService goatService, IMilkService milkService, IFarmMetricsService farmMetrics)

    {

        _context = context;

        _goatService = goatService;

        _milkService = milkService;
        _farmMetrics = farmMetrics;

    }



    public async Task<FeedPageViewModel> GetFeedPageAsync(

        string? statusKey,

        string? month = null,

        string? subTab = null,

        CancellationToken cancellationToken = default)

    {

        await RunAutoUsageAsync(cancellationToken);

        await EnsureMilkPowderAsync(cancellationToken);

        await CatchUpKidMilkAsync(cancellationToken);



        month ??= MonthHelper.CurrentMonthKey();

        subTab = string.IsNullOrWhiteSpace(subTab) ? "store" : subTab;



        var prices = await GetEffectivePriceDictionaryAsync(cancellationToken);

        var feedCatalog = await GetFeedCatalogAsync(cancellationToken);
        var herd = await LoadHerdSnapshotAsync(cancellationToken);
        var customGroups = await _context.CustomFeedingGroups.AsNoTracking().OrderBy(g => g.Name).ToListAsync(cancellationToken);

        var mixFeedKeys = MixRecipeHelper.MixFeedKeys(

            feedCatalog.Where(f => !FeedTypes.IsDirectUse(f.UseType)).Select(f => f.FeedType)).ToList();

        var allRecipes = await GetAllMixRecipesAsync(cancellationToken);

        var plans = await _context.FeedPlans.AsNoTracking().ToListAsync(cancellationToken);

        var fodderPoolDto = await LoadFodderPoolDtoAsync(cancellationToken);

        var feedSettings = await LoadFeedSettingsDtoAsync(cancellationToken);
        var seasonAsOf = DateOnly.FromDateTime(DateTime.Today);
        var activeMonths = feedSettings.ActiveMonthsByFeed;

        var fodderMatches = await LoadFodderMatchesAsync(fodderPoolDto, cancellationToken);
        var fodderFinanceRefs = await LoadFodderFinanceRefsAsync(cancellationToken);
        var fodderPoolVm = BuildFodderPoolViewModel(fodderPoolDto, plans, fodderMatches, fodderFinanceRefs, month, herd, customGroups);

        var feedSettingsVm = BuildFeedSettingsViewModel(feedSettings);



        var activeRecipeStatus = string.IsNullOrWhiteSpace(statusKey)

            ? DisplayHelper.StatusKey(GoatStatus.Milking)

            : statusKey;

        var activeRecipe = BuildMixRecipeStatusViewModel(

            activeRecipeStatus, allRecipes, mixFeedKeys, feedCatalog, prices);



        var mixPrices = feedCatalog

            .Where(f => mixFeedKeys.Contains(f.FeedType, StringComparer.OrdinalIgnoreCase))

            .Select(p => new FeedPriceViewModel

            {

                FeedType = p.FeedType,

                DisplayName = p.DisplayName,

                PricePerKg = prices.GetValueOrDefault(p.FeedType, p.PricePerKg),

                StockKg = p.StockKg,

                UseType = string.IsNullOrWhiteSpace(p.UseType) ? FeedTypes.UseRecipe : p.UseType

            }).ToList();



        var legacyRecipe = allRecipes.GetValueOrDefault(activeRecipeStatus)

            ?? new Dictionary<string, decimal>(MixRecipeHelper.DefaultRecipe, StringComparer.OrdinalIgnoreCase);

        var mixTotalKg = MixRecipeHelper.MixTotalKg(legacyRecipe, mixFeedKeys);

        var mixBatchCost = MixRecipeHelper.MixBatchCost(legacyRecipe, prices, mixFeedKeys);

        var mixCostPerKg = MixRecipeHelper.MixCostPerKg(legacyRecipe, prices, mixFeedKeys);

        var mixRecipeVm = BuildMixRecipeItems(legacyRecipe, mixFeedKeys, feedCatalog, prices);

        var directPlans = await LoadDirectPlansAsync(cancellationToken);
        var moneyAccounts = await LoadMoneyAccountsAsync(cancellationToken);

        var kidDietState = await LoadKidMilkDietAsync(cancellationToken);
        var dailyUse = AugmentDailyUseWithKidDiet(
            BuildDailyUseMap(plans, allRecipes, mixFeedKeys, herd, customGroups, feedCatalog, directPlans, seasonAsOf, activeMonths),
            herd, KidMilkDietHelper.ActiveMonths(kidDietState), allRecipes, mixFeedKeys);

        var stockFeeds = feedCatalog.Where(f => FeedTypes.IsPurchasable(f.FeedType)).ToList();

        var purchasedTotals = await GetPurchasedTotalsAsync(cancellationToken);

        var usedTotals = await GetUsedTotalsAsync(cancellationToken);

        var stock = BuildStockRows(stockFeeds, dailyUse, prices, purchasedTotals, usedTotals, feedSettings,
            await GetShortTotalsAsync(cancellationToken));

        var storeStats = BuildStoreStats(stock, dailyUse, prices);

        var lowStockItems = stock.Where(s => s.IsLowStock).Select(s => new FeedLowStockItemViewModel

        {

            FeedType = s.FeedType,

            DisplayName = s.DisplayName

        }).ToList();

        var reorderNote = BuildReorderNote(stock, dailyUse);



        var groupPlans = new List<FeedGroupPlanRowViewModel>();

        var categoryCosts = new List<FeedCategoryCostRowViewModel>();

        decimal totalFeedMonthly = 0, totalDaily = 0, totalGoats = 0, totalFodder = 0, totalFodderDry = 0, totalMixKg = 0;

        var fodderDailyPool = FodderPoolHelper.DailyTotalForMonth(fodderPoolDto, month);
        var totalHeads = FeedPlanHeadcount(herd, customGroups);
        var totalFodderShare = StatusOrder.Sum(st =>
        {
            var n = CountFeedPlan(herd, st);
            var plan = plans.FirstOrDefault(p => p.StatusKey == st);
            return plan is null ? 0 : plan.FodderKgPerDay * n;
        }) + customGroups.Sum(g => g.FodderKgPerDay * CountCustomGroup(herd, g.Id));

        foreach (var st in StatusOrder)
        {
            var count = CountFeedPlan(herd, st);
            var plan = plans.FirstOrDefault(p => p.StatusKey == st);
            if (plan is null) continue;

            var stKey = DisplayHelper.StatusKey(st);
            var (text, css) = DisplayHelper.GetStatusDisplay(st);
            if (st == GoatStatus.Kid) text = "Weaned Kids";
            var recipeKey = stKey;
            var statusRecipe = allRecipes.GetValueOrDefault(recipeKey) ?? legacyRecipe;
            var statusMixCost = MixRecipeHelper.MixCostPerKg(statusRecipe, prices, mixFeedKeys);
            var fodderCostPerGoat = CalculateFodderCostPerGoat(
                plan.FodderKgPerDay, fodderDailyPool, totalFodderShare, totalHeads, fodderPoolDto.Mode);
            var dryPrice = prices.GetValueOrDefault(FeedTypes.FodderDry);
            var directCost = DirectCostPerGoat(stKey, feedCatalog, prices, directPlans, activeMonths, seasonAsOf);
            var dailyPerGoat = MixRecipeHelper.PlanDailyFeedCostV41(
                plan.MixKgPerDay, statusMixCost, plan.FodderDryKgPerDay, dryPrice, fodderCostPerGoat) + directCost;
            var feedM = dailyPerGoat * 30 * count;
            var fodder = plan.FodderKgPerDay * count;
            var mixKgGroup = plan.MixKgPerDay * count;

            groupPlans.Add(new FeedGroupPlanRowViewModel
            {
                StatusKey = stKey,
                StatusDisplay = text,
                StatusCssClass = css,
                GoatCount = count,
                MixKgPerDay = plan.MixKgPerDay,
                FodderKgPerDay = plan.FodderKgPerDay,
                FodderDryKgPerDay = plan.FodderDryKgPerDay,
                FodderCostPerGoatPerDay = fodderCostPerGoat,
                MixCostPerKg = statusMixCost,
                PriceMissing = (plan.MixKgPerDay > 0 && MixRecipeHelper.HasMissingPrice(statusRecipe, prices, mixFeedKeys))
                    || (plan.FodderDryKgPerDay > 0 && dryPrice <= 0),
                DailyCostPerGoat = dailyPerGoat,
                MedicineCostPerGoatPerMonth = plan.MedicineCostPerGoatPerMonth,
                MonthlyTotal = feedM,
                RecipeFrom = stKey,
                DirectKg = DirectKgFor(stKey, feedCatalog, directPlans, activeMonths, seasonAsOf)
            });



            categoryCosts.Add(new FeedCategoryCostRowViewModel

            {

                StatusKey = stKey,

                StatusDisplay = text,

                StatusCssClass = css,

                GoatCount = count,

                MixKgPerDay = mixKgGroup,

                DailyCost = dailyPerGoat * count,

                MonthlyCost = feedM,

                FodderKgPerDay = fodder

            });



            totalFeedMonthly += feedM;

            totalDaily += dailyPerGoat * count;

            totalGoats += count;

            totalFodder += fodder;

            totalFodderDry += plan.FodderDryKgPerDay * count;

            totalMixKg += mixKgGroup;

        }

        foreach (var fg in customGroups)
        {
            var count = CountCustomGroup(herd, fg.Id);
            var fgKey = FeedGroupKey(fg.Id);
            var recipeKey = string.IsNullOrWhiteSpace(fg.RecipeFrom) ? "milking" : fg.RecipeFrom;
            var statusRecipe = allRecipes.GetValueOrDefault(recipeKey) ?? legacyRecipe;
            var statusMixCost = MixRecipeHelper.MixCostPerKg(statusRecipe, prices, mixFeedKeys);
            var fodderCostPerGoat = CalculateFodderCostPerGoat(
                fg.FodderKgPerDay, fodderDailyPool, totalFodderShare, totalHeads, fodderPoolDto.Mode);
            var dryPrice = prices.GetValueOrDefault(FeedTypes.FodderDry);
            var directCost = DirectCostPerGoat(fgKey, feedCatalog, prices, directPlans, activeMonths, seasonAsOf);
            var dailyPerGoat = MixRecipeHelper.PlanDailyFeedCostV41(
                fg.MixKgPerDay, statusMixCost, fg.FodderDryKgPerDay, dryPrice, fodderCostPerGoat) + directCost;
            var feedM = dailyPerGoat * 30 * count;
            var fodder = fg.FodderKgPerDay * count;
            var mixKgGroup = fg.MixKgPerDay * count;

            groupPlans.Add(new FeedGroupPlanRowViewModel
            {
                StatusKey = fgKey,
                StatusDisplay = fg.Name,
                StatusCssClass = "chip-dry",
                GoatCount = count,
                MixKgPerDay = fg.MixKgPerDay,
                FodderKgPerDay = fg.FodderKgPerDay,
                FodderDryKgPerDay = fg.FodderDryKgPerDay,
                FodderCostPerGoatPerDay = fodderCostPerGoat,
                MixCostPerKg = statusMixCost,
                PriceMissing = (fg.MixKgPerDay > 0 && MixRecipeHelper.HasMissingPrice(statusRecipe, prices, mixFeedKeys))
                    || (fg.FodderDryKgPerDay > 0 && dryPrice <= 0),
                DailyCostPerGoat = dailyPerGoat,
                MonthlyTotal = feedM,
                IsCustomGroup = true,
                RecipeFrom = recipeKey,
                DirectKg = DirectKgFor(fgKey, feedCatalog, directPlans, activeMonths, seasonAsOf)
            });

            categoryCosts.Add(new FeedCategoryCostRowViewModel
            {
                StatusKey = fgKey,
                StatusDisplay = fg.Name,
                StatusCssClass = "chip-dry",
                GoatCount = count,
                MixKgPerDay = mixKgGroup,
                DailyCost = dailyPerGoat * count,
                MonthlyCost = feedM,
                FodderKgPerDay = fodder
            });

            totalFeedMonthly += feedM;
            totalDaily += dailyPerGoat * count;
            totalGoats += count;
            totalFodder += fodder;
            totalFodderDry += fg.FodderDryKgPerDay * count;
            totalMixKg += mixKgGroup;
        }

        var totalMonthly = categoryCosts.Sum(c => c.MonthlyCost);

        foreach (var row in categoryCosts)

            row.SharePercent = totalMonthly > 0 ? (int)Math.Round(row.MonthlyCost / totalMonthly * 100) : 0;



        var buying = BuildBuyingList(plans, allRecipes, prices, mixFeedKeys, herd, customGroups, feedCatalog, directPlans, seasonAsOf, activeMonths,
            stock.ToDictionary(s => s.FeedType, s => s.StockKg, StringComparer.OrdinalIgnoreCase), dailyUse);

        var buyingTotalKg = buying.Where(b => !b.IsOwnLand).Sum(b => b.KgPerMonth);

        var buyingTotalCost = buying.Where(b => !b.IsOwnLand).Sum(b => b.CostPerMonth);



        var (monthStart, monthEnd) = MonthHelper.GetMonthRange(month);

        var purchases = await _context.FeedPurchases.AsNoTracking()

            .Where(p => p.Date >= monthStart && p.Date < monthEnd)

            .OrderByDescending(p => p.Date)

            .ToListAsync(cancellationToken);



        var nameMap = feedCatalog.ToDictionary(f => f.FeedType, f => f.DisplayName, StringComparer.OrdinalIgnoreCase);
        var acctName = moneyAccounts.ToDictionary(a => a.Id, a => a.Name);
        var purchaseVms = purchases.Select(p => MapPurchase(p, nameMap, acctName)).ToList();

        var allPrices = feedCatalog.Select(p => new FeedPriceViewModel
        {
            FeedType = p.FeedType,
            DisplayName = p.DisplayName,
            PricePerKg = prices.GetValueOrDefault(p.FeedType, p.PricePerKg),
            StockKg = p.StockKg,
            UseType = string.IsNullOrWhiteSpace(p.UseType) ? FeedTypes.UseRecipe : p.UseType
        }).ToList();



        var today = DateOnly.FromDateTime(DateTime.Today);
        var milkLiters = await _farmMetrics.MilkLitresAsync(monthStart, today, cancellationToken);
        var feedPerLitreResult = await _farmMetrics.FeedCostPerLitreAsync(monthStart, cancellationToken: cancellationToken);
        var feedPerLitre = feedPerLitreResult.CostPerLitre;



        var unweaned = herd.Count(OnMilkDiet);
        var grandHead = $"{(int)totalGoats} goats · {totalMixKg:F1} kg mix + {totalFodder:F0} kg green daily";
        if (unweaned > 0)
            grandHead += $" · {unweaned} unweaned kid{(unweaned == 1 ? "" : "s")} on milk diet";

        if (fodderPoolVm.YearlyTotal > 0)

            grandHead += $" · incl. {DisplayHelper.FormatRs(fodderPoolVm.DailyTotal)}/day fodder land";



        var planFodderModeHtml = fodderPoolVm.YearlyTotal <= 0

            ? "<span style=\"color:var(--amber)\">Green fodder has no cost yet — fill in the fodder-land costs above.</span>"

            : $"<span class=\"breed\">Fodder land costs <b>{DisplayHelper.FormatRs(fodderPoolVm.DailyTotal)}/day</b>, split " +

              (fodderPoolDto.Mode == "equal" ? "<b>equally per goat</b>" : "<b>by the Green kg share</b>") +

              " · change this in the panel above.</span>";



        return new FeedPageViewModel

        {

            ActiveSubTab = subTab,

            MixPrices = mixPrices,

            AllPrices = allPrices,

            MixRecipe = mixRecipeVm,

            MixTotalKg = mixTotalKg,

            MixBatchCost = mixBatchCost,

            MixCostPerKg = mixCostPerKg,

            GroupPlans = groupPlans,

            CategoryCosts = categoryCosts,

            FodderKgPerDayTotal = totalFodder,

            FodderDryKgPerDayTotal = totalFodderDry,

            MixKgPerDayTotal = totalMixKg,

            BuyingList = buying,

            BuyingListTotalKg = buyingTotalKg,

            BuyingListTotalCost = buyingTotalCost,

            FeedPurchases = purchaseVms,

            FeedBoughtMonthTotal = purchaseVms.Sum(p => p.Amount),

            FeedBoughtKgTotal = purchaseVms.Sum(p => p.Kg),

            FeedMonth = month,

            GrandMonthly = totalFeedMonthly,

            GrandDaily = totalDaily,

            GrandHeadText = grandHead,

            FeedCostPerLitre = feedPerLitre,

            FeedCostPerLitreIsEstimate = feedPerLitreResult.IsEstimate,

            FeedCostPerLitreText = feedPerLitre.HasValue

                ? $"Rs {feedPerLitre.Value:F1} per litre of milk{(feedPerLitreResult.IsEstimate ? " (estimate)" : "")}"

                : "— per litre (no milk logged yet)",

            MilkLitersThisMonth = milkLiters,

            TotalGoats = (int)totalGoats,

            Stock = stock,

            StoreStats = storeStats,

            LowStockItems = lowStockItems,

            ReorderNote = reorderNote,

            StockCheckRows = stock.Select(s => new StockCheckRowViewModel

            {

                FeedType = s.FeedType,

                DisplayName = s.DisplayName,

                BookKg = s.StockKg

            }).ToList(),

            FodderPool = fodderPoolVm,

            FeedSettings = feedSettingsVm,

            PlanFodderModeHtml = planFodderModeHtml,

            ActiveRecipeStatusKey = activeRecipeStatus,

            ActiveRecipe = activeRecipe,

            RecipeOptions = MixRecipeHelper.RecipeOptions.Select(o => new FeedRecipeOptionViewModel { Key = o.Key, Name = o.Name }).ToList(),

            MoneyAccounts = moneyAccounts,

            DirectFeeds = feedCatalog.Where(f => FeedTypes.IsDirectUse(f.UseType)).Select(f =>
            {
                var months = activeMonths.GetValueOrDefault(f.FeedType) ?? [];
                return new FeedDirectFeedViewModel
                {
                    FeedType = f.FeedType,
                    DisplayName = f.DisplayName,
                    ActiveMonths = months,
                    SeasonLabel = FeedSeasonHelper.SeasonLabel(months),
                    IsActiveNow = FeedSeasonHelper.IsActive(f.FeedType, seasonAsOf, activeMonths)
                };
            }).ToList(),

            KidMilkDiet = await BuildKidMilkDietViewAsync(herd, cancellationToken)

        };

    }



    public async Task UpdateFeedPriceAsync(string feedType, decimal price, CancellationToken cancellationToken = default)

    {

        if (price < 1)
            throw new InvalidOperationException("Enter a price of at least Rs 1 per kg — a feed cannot cost Rs 0.");

        var entity = await _context.FeedPrices.FirstOrDefaultAsync(p => p.FeedType == feedType, cancellationToken);

        if (entity is null) return;

        entity.PricePerKg = price;

        entity.UpdatedDate = DateTime.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);

    }



    public async Task UpdateFeedPlanAsync(UpdateFeedPlanViewModel model, CancellationToken cancellationToken = default)

    {

        if (TryParseFeedGroupId(model.StatusKey, out var groupId))
        {
            var group = await _context.CustomFeedingGroups.FirstOrDefaultAsync(g => g.Id == groupId, cancellationToken);
            if (group is null) return;
            group.MixKgPerDay = model.MixKgPerDay;
            group.FodderKgPerDay = model.FodderKgPerDay;
            group.FodderDryKgPerDay = model.FodderDryKgPerDay;
            if (!string.IsNullOrWhiteSpace(model.RecipeFrom))
                group.RecipeFrom = model.RecipeFrom.Trim();
            group.UpdatedDate = DateTime.UtcNow;
            await _context.SaveChangesAsync(cancellationToken);
            return;
        }

        var status = DisplayHelper.ParseStatusKey(model.StatusKey);

        var plan = await _context.FeedPlans.FirstOrDefaultAsync(p => p.StatusKey == status, cancellationToken);

        if (plan is null) return;



        plan.MixKgPerDay = model.MixKgPerDay;

        plan.FodderKgPerDay = model.FodderKgPerDay;

        plan.FodderDryKgPerDay = model.FodderDryKgPerDay;

        plan.MedicineCostPerGoatPerMonth = model.MedicineCostPerGoatPerMonth;

        plan.UpdatedDate = DateTime.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);

    }



    public async Task UpdateMixRecipeAsync(UpdateMixRecipeViewModel model, CancellationToken cancellationToken = default)

    {

        var json = JsonSerializer.Serialize(model.Recipe);

        var setting = await _context.AppSettings.FirstOrDefaultAsync(s => s.Key == AppSettingKeys.MixRecipe, cancellationToken);

        if (setting is null)

            _context.AppSettings.Add(new AppSetting { Key = AppSettingKeys.MixRecipe, Value = json });

        else

        {

            setting.Value = json;

            setting.UpdatedDate = DateTime.UtcNow;

        }

        await _context.SaveChangesAsync(cancellationToken);

    }



    public async Task<IReadOnlyDictionary<string, decimal>> GetMixRecipeAsync(CancellationToken cancellationToken = default)

    {

        var setting = await _context.AppSettings.AsNoTracking()

            .FirstOrDefaultAsync(s => s.Key == AppSettingKeys.MixRecipe, cancellationToken);

        if (setting is null || string.IsNullOrWhiteSpace(setting.Value))

            return new Dictionary<string, decimal>(MixRecipeHelper.DefaultRecipe, StringComparer.OrdinalIgnoreCase);



        try

        {

            var parsed = JsonSerializer.Deserialize<Dictionary<string, decimal>>(setting.Value);

            return parsed ?? new Dictionary<string, decimal>(MixRecipeHelper.DefaultRecipe, StringComparer.OrdinalIgnoreCase);

        }

        catch

        {

            return new Dictionary<string, decimal>(MixRecipeHelper.DefaultRecipe, StringComparer.OrdinalIgnoreCase);

        }

    }



    public async Task<MixRecipeStatusViewModel> GetMixRecipeForStatusAsync(string statusKey, CancellationToken cancellationToken = default)

    {

        var feedCatalog = await GetFeedCatalogAsync(cancellationToken);

        var prices = await GetPriceDictionaryAsync(cancellationToken);

        var mixFeedKeys = MixRecipeHelper.MixFeedKeys(feedCatalog.Select(f => f.FeedType)).ToList();

        var allRecipes = await GetAllMixRecipesAsync(cancellationToken);

        return BuildMixRecipeStatusViewModel(statusKey, allRecipes, mixFeedKeys, feedCatalog, prices);

    }



    public async Task UpdateMixRecipeForStatusAsync(UpdateMixRecipeForStatusViewModel model, CancellationToken cancellationToken = default)

    {

        var allRecipes = await GetAllMixRecipesAsync(cancellationToken);

        allRecipes[model.StatusKey] = new Dictionary<string, decimal>(model.Recipe, StringComparer.OrdinalIgnoreCase);

        await SaveAllMixRecipesAsync(allRecipes, cancellationToken);

    }



    public async Task<FodderPoolViewModel> GetFodderPoolAsync(CancellationToken cancellationToken = default)

    {

        var dto = await LoadFodderPoolDtoAsync(cancellationToken);

        var plans = await _context.FeedPlans.AsNoTracking().ToListAsync(cancellationToken);

        var matches = await LoadFodderMatchesAsync(dto, cancellationToken);
        var refs = await LoadFodderFinanceRefsAsync(cancellationToken);
        var month = MonthHelper.CurrentMonthKey();
        var herd = await LoadHerdSnapshotAsync(cancellationToken);
        var customGroups = await _context.CustomFeedingGroups.AsNoTracking().OrderBy(g => g.Name).ToListAsync(cancellationToken);
        return BuildFodderPoolViewModel(dto, plans, matches, refs, month, herd, customGroups);

    }



    public async Task<FodderPoolViewModel> UpdateFodderPoolAsync(UpdateFodderPoolViewModel model, CancellationToken cancellationToken = default)

    {

        var dto = new FodderPoolDto

        {

            Acres = model.Acres,

            Mode = string.IsNullOrWhiteSpace(model.Mode) ? "share" : model.Mode,

            Items = model.Items.Select(i => new FodderPoolItemDto

            {

                Id = i.Id,

                Label = i.Label,

                Amount = i.Amount,

                PaidDate = !string.IsNullOrWhiteSpace(i.PaidDate) ? DateOnly.Parse(i.PaidDate)
                    : i.Amount > 0 && i.AccountId is > 0 ? DateOnly.FromDateTime(DateTime.Today)
                    : null,

                AllocateMonths = FodderPoolHelper.EffectiveMonths(i.AllocateMonths),

                AccountId = i.AccountId,

                PaidAmount = i.Amount > 0 ? i.Amount : i.PaidAmount

            }).ToList()

        };

        await _context.ExecuteInTransactionAsync(async () =>
        {
            await SaveFodderPoolDtoAsync(dto, cancellationToken);
            await SyncFodderPoolFinanceAsync(dto, cancellationToken);
        }, cancellationToken);

        var plans = await _context.FeedPlans.AsNoTracking().ToListAsync(cancellationToken);

        var matches = await LoadFodderMatchesAsync(dto, cancellationToken);
        var refs = await LoadFodderFinanceRefsAsync(cancellationToken);
        var month = MonthHelper.CurrentMonthKey();
        var herd = await LoadHerdSnapshotAsync(cancellationToken);
        var customGroups = await _context.CustomFeedingGroups.AsNoTracking().OrderBy(g => g.Name).ToListAsync(cancellationToken);
        return BuildFodderPoolViewModel(dto, plans, matches, refs, month, herd, customGroups);

    }



    public async Task<FodderPoolViewModel> AddFodderPoolItemAsync(AddFodderPoolItemViewModel model, CancellationToken cancellationToken = default)

    {

        var dto = await LoadFodderPoolDtoAsync(cancellationToken);

        var label = model.Label.Trim();

        if (dto.Items.Any(i => string.Equals(i.Label, label, StringComparison.OrdinalIgnoreCase)))

            throw new InvalidOperationException($"\"{label}\" is already in the list — edit its amount instead.");



        dto.Items.Add(new FodderPoolItemDto

        {

            Id = Guid.NewGuid().ToString("N")[..8],

            Label = label,

            Amount = model.Amount,
            AllocateMonths = FodderPoolHelper.DefaultAllocateMonths

        });

        await _context.ExecuteInTransactionAsync(async () =>
        {
            await SaveFodderPoolDtoAsync(dto, cancellationToken);
            await SyncFodderPoolFinanceAsync(dto, cancellationToken);
        }, cancellationToken);

        var plans = await _context.FeedPlans.AsNoTracking().ToListAsync(cancellationToken);

        var matches = await LoadFodderMatchesAsync(dto, cancellationToken);
        var refs = await LoadFodderFinanceRefsAsync(cancellationToken);
        var month = MonthHelper.CurrentMonthKey();
        var herd = await LoadHerdSnapshotAsync(cancellationToken);
        var customGroups = await _context.CustomFeedingGroups.AsNoTracking().OrderBy(g => g.Name).ToListAsync(cancellationToken);
        return BuildFodderPoolViewModel(dto, plans, matches, refs, month, herd, customGroups);

    }



    public async Task<FodderPoolViewModel> RemoveFodderPoolItemAsync(string itemId, CancellationToken cancellationToken = default)

    {

        var dto = await LoadFodderPoolDtoAsync(cancellationToken);

        dto.Items.RemoveAll(i => i.Id == itemId);

        await _context.ExecuteInTransactionAsync(async () =>
        {
            await SaveFodderPoolDtoAsync(dto, cancellationToken);
            await SyncFodderPoolFinanceAsync(dto, cancellationToken);
        }, cancellationToken);

        var plans = await _context.FeedPlans.AsNoTracking().ToListAsync(cancellationToken);

        var matches = await LoadFodderMatchesAsync(dto, cancellationToken);
        var refs = await LoadFodderFinanceRefsAsync(cancellationToken);
        var month = MonthHelper.CurrentMonthKey();
        var herd = await LoadHerdSnapshotAsync(cancellationToken);
        var customGroups = await _context.CustomFeedingGroups.AsNoTracking().OrderBy(g => g.Name).ToListAsync(cancellationToken);
        return BuildFodderPoolViewModel(dto, plans, matches, refs, month, herd, customGroups);

    }



    public async Task<FeedSettingsViewModel> GetFeedSettingsAsync(CancellationToken cancellationToken = default)

    {

        var dto = await LoadFeedSettingsDtoAsync(cancellationToken);

        return BuildFeedSettingsViewModel(dto);

    }



    public async Task<FeedSettingsViewModel> UpdateFeedSettingsAsync(UpdateFeedSettingsViewModel model, CancellationToken cancellationToken = default)

    {

        var dto = await LoadFeedSettingsDtoAsync(cancellationToken);

        dto.AutoUsage = model.AutoUsage;

        await SaveFeedSettingsDtoAsync(dto, cancellationToken);

        return BuildFeedSettingsViewModel(dto);

    }



    public async Task<int> RunAutoUsageAsync(CancellationToken cancellationToken = default)

    {

        var settings = await LoadFeedSettingsDtoAsync(cancellationToken);

        if (!settings.AutoUsage) return 0;



        var today = DateOnly.FromDateTime(DateTime.Today);

        if (string.IsNullOrWhiteSpace(settings.LastUsageDate))

        {

            settings.LastUsageDate = today.ToString("yyyy-MM-dd");

            await SaveFeedSettingsDtoAsync(settings, cancellationToken);

            return 0;

        }



        if (!DateOnly.TryParse(settings.LastUsageDate, out var lastDate))

        {

            settings.LastUsageDate = today.ToString("yyyy-MM-dd");

            await SaveFeedSettingsDtoAsync(settings, cancellationToken);

            return 0;

        }



        if (lastDate >= today) return 0;



        var plans = await _context.FeedPlans.AsNoTracking().ToListAsync(cancellationToken);

        var allRecipes = await GetAllMixRecipesAsync(cancellationToken);
        var feedCatalog = await GetFeedCatalogAsync(cancellationToken);
        var mixFeedKeys = MixRecipeHelper.MixFeedKeys(
            feedCatalog.Where(f => !FeedTypes.IsDirectUse(f.UseType)).Select(f => f.FeedType)).ToList();
        var herd = await LoadHerdSnapshotAsync(cancellationToken);
        var customGroups = await _context.CustomFeedingGroups.AsNoTracking().ToListAsync(cancellationToken);
        var directPlans = await LoadDirectPlansAsync(cancellationToken);
        var activeMonths = settings.ActiveMonthsByFeed;

        var feedTypesNeeded = BuildDailyUseMap(plans, allRecipes, mixFeedKeys, herd, customGroups, feedCatalog, directPlans, today, activeMonths)
            .Where(kv => !FeedTypes.IsGreenFodder(kv.Key) && kv.Value > 0)
            .Select(kv => kv.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (feedTypesNeeded.Count == 0)
        {
            settings.LastUsageDate = today.ToString("yyyy-MM-dd");
            await SaveFeedSettingsDtoAsync(settings, cancellationToken);
            return 0;
        }

        var priceEntities = await _context.FeedPrices
            .Where(p => feedTypesNeeded.Contains(p.FeedType))
            .ToListAsync(cancellationToken);

        var applied = 0;
        var day = lastDate;
        var shortToday = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        while (day < today && applied < 120)
        {
            day = day.AddDays(1);
            var dailyUse = BuildDailyUseMap(plans, allRecipes, mixFeedKeys, herd, customGroups, feedCatalog, directPlans, day, activeMonths)
                .Where(kv => !FeedTypes.IsGreenFodder(kv.Key) && kv.Value > 0)
                .ToDictionary(kv => kv.Key, kv => kv.Value);
            if (dailyUse.Count == 0) { applied++; continue; }

            foreach (var (feedType, kgPerDay) in dailyUse)
            {
                var needKg = Math.Round(kgPerDay, 2);
                if (needKg <= 0) continue;

                var price = priceEntities.FirstOrDefault(p =>
                    string.Equals(p.FeedType, feedType, StringComparison.OrdinalIgnoreCase));
                var inStore = Math.Max(0, price?.StockKg ?? 0);
                var takeKg = Math.Min(needKg, inStore);
                var shortKg = needKg - takeKg;

                _context.FeedUsageRecords.Add(new FeedUsageRecord
                {
                    Date = day,
                    FeedType = feedType,
                    Kg = takeKg,
                    ShortfallKg = shortKg,
                    IsAutomatic = true,
                    IsStockCheck = false
                });

                if (price is not null)
                {
                    price.StockKg = inStore - takeKg;
                    price.UpdatedDate = DateTime.UtcNow;
                }

                if (shortKg > 0) shortToday[feedType] = shortKg;
                else shortToday.Remove(feedType);
            }
            applied++;
        }



        settings.LastUsageDate = day.ToString("yyyy-MM-dd");

        await SaveFeedSettingsDtoAsync(settings, cancellationToken);

        await _context.SaveChangesAsync(cancellationToken);

        foreach (var feedType in feedTypesNeeded)
        {
            if (shortToday.TryGetValue(feedType, out var shortKg))
            {
                var name = feedCatalog.FirstOrDefault(f => string.Equals(f.FeedType, feedType, StringComparison.OrdinalIgnoreCase))?.DisplayName
                    ?? priceEntities.FirstOrDefault(p => string.Equals(p.FeedType, feedType, StringComparison.OrdinalIgnoreCase))?.DisplayName
                    ?? feedType;
                await FarmAlertStore.RaiseAsync(_context, new FarmAlert
                {
                    Key = ShortageAlertKey(feedType),
                    Severity = "critical",
                    Message = $"{name}: short {shortKg:0.#} kg today – not in store",
                    Href = "/Feed?tab=purchases"
                }, cancellationToken);
            }
            else
            {
                await FarmAlertStore.ClearAsync(_context, ShortageAlertKey(feedType), cancellationToken);
            }
        }

        return applied;

    }



    private static string ShortageAlertKey(string feedType) => "feed-short:" + feedType.ToLowerInvariant();

    private async Task ClearShortageAlertsForStockedFeedsAsync(CancellationToken cancellationToken)
    {
        var alerts = await FarmAlertStore.LoadAsync(_context, cancellationToken);
        var shortKeys = alerts.Where(a => a.Key.StartsWith("feed-short:", StringComparison.Ordinal)).Select(a => a.Key).ToList();
        if (shortKeys.Count == 0) return;
        var stockByType = (await _context.FeedPrices.AsNoTracking().ToListAsync(cancellationToken))
            .Where(p => FeedTypes.IsPurchasable(p.FeedType))
            .ToDictionary(p => p.FeedType, p => p.StockKg, StringComparer.OrdinalIgnoreCase);
        foreach (var key in shortKeys)
        {
            var feedType = key["feed-short:".Length..];
            if (stockByType.TryGetValue(feedType, out var kg) && kg > 0.05m)
                await FarmAlertStore.ClearAsync(_context, key, cancellationToken);
        }
    }

    /// <summary>Clears stale feed-short alerts when today's usage rows show no shortfall (S2).</summary>
    private async Task ResyncFeedShortageAlertsWithTodayUsageAsync(CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var alerts = await FarmAlertStore.LoadAsync(_context, cancellationToken);
        var shortKeys = alerts.Where(a => a.Key.StartsWith("feed-short:", StringComparison.Ordinal)).Select(a => a.Key).ToList();
        if (shortKeys.Count == 0) return;

        var todayShortfalls = (await _context.FeedUsageRecords.AsNoTracking()
                .Where(u => u.Date == today && u.ShortfallKg > 0.05m)
                .ToListAsync(cancellationToken))
            .GroupBy(u => u.FeedType, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.ShortfallKg), StringComparer.OrdinalIgnoreCase);

        foreach (var key in shortKeys)
        {
            var feedType = key["feed-short:".Length..];
            if (!todayShortfalls.TryGetValue(feedType, out var shortKg) || shortKg <= 0.05m)
                await FarmAlertStore.ClearAsync(_context, key, cancellationToken);
        }

        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task<StockCheckResultViewModel> SaveStockCheckAsync(SaveStockCheckViewModel model, CancellationToken cancellationToken = default)

    {

        var entries = model.Counts.Where(kv => kv.Value >= 0).ToList();

        if (entries.Count == 0)

            return new StockCheckResultViewModel { Success = false, Message = "Type what you actually counted in the store." };



        var today = DateOnly.FromDateTime(DateTime.Today);

        var lines = new List<string>();

        decimal underage = 0;
        decimal lossAmount = 0;



        foreach (var (feedType, actual) in entries)

        {

            var price = await _context.FeedPrices.FirstOrDefaultAsync(p => p.FeedType == feedType, cancellationToken);

            if (price is null) continue;



            var book = price.StockKg;

            var diff = actual - book;

            if (Math.Abs(diff) >= 0.05m)

            {

                lines.Add($"{System.Net.WebUtility.HtmlEncode(price.DisplayName)} {(diff > 0 ? "+" : "")}{diff:F1} kg");

                if (diff < 0)

                {

                    underage += -diff;
                    var kgMissing = -diff;
                    lossAmount += kgMissing * price.PricePerKg;

                    _context.FeedUsageRecords.Add(new FeedUsageRecord

                    {

                        Date = today,

                        FeedType = feedType,

                        Kg = kgMissing,

                        IsAutomatic = false,

                        IsStockCheck = true

                    });

                }

            }



            price.StockKg = Math.Max(0, actual);

            if (actual > price.StockKgFull)

                price.StockKgFull = actual;

            price.UpdatedDate = DateTime.UtcNow;

        }

        var settings = await LoadFeedSettingsDtoAsync(cancellationToken);
        var purchasedTotals = await GetPurchasedTotalsAsync(cancellationToken);
        var usedTotals = await GetUsedTotalsAsync(cancellationToken);
        foreach (var (feedType, actual) in entries)
        {
            var purchased = purchasedTotals.GetValueOrDefault(feedType);
            var used = usedTotals.GetValueOrDefault(feedType);
            settings.OpeningStockByFeed[feedType] = FeedStockHelper.InferOpeningKg(actual, purchased, used);
        }
        await SaveFeedSettingsDtoAsync(settings, cancellationToken);

        if (lossAmount >= 1m)
        {
            _context.Expenses.Add(new Expense
            {
                Date = today,
                Type = FinanceExpenseRules.FeedLossAdjustmentType,
                Amount = Math.Round(lossAmount),
                Comment = "Feed stock check · shortage posted to P&L"
            });
        }

        await _context.SaveChangesAsync(cancellationToken);
        await ClearShortageAlertsForStockedFeedsAsync(cancellationToken);



        var detailHtml = lines.Count > 0
            ? $"<span class=\"breed\">{string.Join(" · ", lines)}</span>" +
              (underage > 0
                  ? $"<div class=\"breed\" style=\"margin-top:6px\">You used about <b>{underage:F1} kg</b> more than the plan. If this repeats every month, raise the kg/goat in your feed plan so costs are realistic.</div>"
                  : "")
            : null;

        return new StockCheckResultViewModel
        {
            Success = true,
            Message = lines.Count > 0 ? "✓ Stock corrected." : "✓ Store matches the books exactly.",
            DetailHtml = detailHtml,
            UnderageKg = underage
        };

    }



    public decimal GetMixCostPerKg() => GetMixCostPerKg(DisplayHelper.StatusKey(GoatStatus.Milking));



    public decimal GetMixCostPerKg(string statusKey)

    {
        var prices = GetEffectivePriceDictionaryAsync(CancellationToken.None).GetAwaiter().GetResult();

        var mixKeys = MixRecipeHelper.MixFeedKeys(prices.Keys).ToList();

        var recipe = GetMixRecipeForStatusAsync(statusKey).GetAwaiter().GetResult();

        var dict = recipe.Items.ToDictionary(i => i.FeedType, i => i.KgInBatch, StringComparer.OrdinalIgnoreCase);

        return MixRecipeHelper.MixCostPerKg(dict, prices, mixKeys);

    }



    public decimal GetFarmFodderKgPerDay()

    {
        var plans = _context.FeedPlans.AsNoTracking().ToList();
        var herd = LoadHerdSnapshotAsync(CancellationToken.None).GetAwaiter().GetResult();
        var customGroups = _context.CustomFeedingGroups.AsNoTracking().ToList();
        decimal total = 0;
        foreach (var st in StatusOrder)
        {
            var n = CountFeedPlan(herd, st);
            var plan = plans.FirstOrDefault(p => p.StatusKey == st);
            if (plan is null) continue;
            total += plan.FodderKgPerDay * n;
        }
        foreach (var g in customGroups)
            total += g.FodderKgPerDay * CountCustomGroup(herd, g.Id);
        return total;
    }



    public Task<FeedPurchaseViewModel> AddFeedPurchaseAsync(CreateFeedPurchaseViewModel model, CancellationToken cancellationToken = default) =>
        _context.ExecuteInTransactionAsync(() => AddFeedPurchaseCoreAsync(model, cancellationToken), cancellationToken);

    private async Task<FeedPurchaseViewModel> AddFeedPurchaseCoreAsync(CreateFeedPurchaseViewModel model, CancellationToken cancellationToken)
    {
        await MonthLockGuard.EnsureEditableAsync(_context, model.Date, cancellationToken);
        await EnsurePurchasableFeedAsync(model.FeedType, cancellationToken);
        var mapped = MapPurchasePayment(model);
        var entity = new FeedPurchase
        {
            Date = model.Date,
            FeedType = model.FeedType,
            Kg = model.Kg,
            RatePerKg = model.RatePerKg,
            Amount = mapped.Amount,
            Comment = string.IsNullOrWhiteSpace(model.Comment) ? null : model.Comment.Trim(),
            UseAs = mapped.UseAs,
            PaymentStatus = mapped.Status,
            PaidAmount = mapped.Paid,
            AccountId = mapped.AccountId,
            Supplier = mapped.Supplier,
            DueDate = model.DueDate,
            AllocationMonths = mapped.AllocMonths
        };

        _context.FeedPurchases.Add(entity);
        await AdjustFeedStockAsync(model.FeedType, model.Kg, setFullLevel: true, cancellationToken);
        await ApplyFeedUseTypeAsync(model.FeedType, mapped.UseAs, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
        await PostPurchaseMoneyAsync(entity, cancellationToken);
        await SyncFeedPurchasePlExpensesAsync(entity, cancellationToken);
        await RefreshPurchaseRateAsync(model.FeedType, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
        await ClearShortageAlertsForStockedFeedsAsync(cancellationToken);
        return await ToPurchaseVmAsync(entity, cancellationToken);

    }



    private async Task EnsurePurchasableFeedAsync(string feedType, CancellationToken cancellationToken)
    {
        if (!FeedTypes.IsPurchasable(feedType) ||
            !await _context.FeedPrices.AnyAsync(p => p.FeedType == feedType, cancellationToken))
            throw new InvalidOperationException("Pick a feed from the list.");
    }

    public Task<FeedPurchaseViewModel?> UpdateFeedPurchaseAsync(int id, CreateFeedPurchaseViewModel model, CancellationToken cancellationToken = default) =>
        _context.ExecuteInTransactionAsync(() => UpdateFeedPurchaseCoreAsync(id, model, cancellationToken), cancellationToken);

    private async Task<FeedPurchaseViewModel?> UpdateFeedPurchaseCoreAsync(int id, CreateFeedPurchaseViewModel model, CancellationToken cancellationToken)
    {
        var entity = await _context.FeedPurchases.FindAsync([id], cancellationToken);

        if (entity is null) return null;
        await MonthLockGuard.EnsureEditableAsync(_context, entity.Date, cancellationToken);
        await MonthLockGuard.EnsureEditableAsync(_context, model.Date, cancellationToken);
        await EnsurePurchasableFeedAsync(model.FeedType, cancellationToken);



        var oldKg = entity.Kg;

        var oldFeedType = entity.FeedType;
        var mapped = MapPurchasePayment(model);

        entity.Date = model.Date;

        entity.FeedType = model.FeedType;

        entity.Kg = model.Kg;

        entity.RatePerKg = model.RatePerKg;

        entity.Amount = mapped.Amount;

        entity.Comment = string.IsNullOrWhiteSpace(model.Comment) ? null : model.Comment.Trim();
        entity.UseAs = mapped.UseAs;
        entity.PaymentStatus = mapped.Status;
        entity.PaidAmount = mapped.Paid;
        entity.AccountId = mapped.AccountId;
        entity.Supplier = mapped.Supplier;
        entity.DueDate = model.DueDate;
        entity.AllocationMonths = mapped.AllocMonths;

        entity.UpdatedDate = DateTime.UtcNow;



        if (oldFeedType == model.FeedType)

            await AdjustFeedStockAsync(model.FeedType, model.Kg - oldKg, setFullLevel: model.Kg > oldKg, cancellationToken);

        else

        {

            await AdjustFeedStockAsync(oldFeedType, -oldKg, cancellationToken: cancellationToken);

            await AdjustFeedStockAsync(model.FeedType, model.Kg, setFullLevel: true, cancellationToken);

        }



        await ApplyFeedUseTypeAsync(model.FeedType, mapped.UseAs, cancellationToken);
        await ReversePurchaseMoneyAsync(entity.Id, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
        await PostPurchaseMoneyAsync(entity, cancellationToken);
        await SyncFeedPurchasePlExpensesAsync(entity, cancellationToken);
        await RefreshPurchaseRateAsync(oldFeedType, cancellationToken);
        if (!string.Equals(oldFeedType, model.FeedType, StringComparison.OrdinalIgnoreCase))
            await RefreshPurchaseRateAsync(model.FeedType, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
        await ClearShortageAlertsForStockedFeedsAsync(cancellationToken);
        return await ToPurchaseVmAsync(entity, cancellationToken);

    }



    public Task<bool> DeleteFeedPurchaseAsync(int id, CancellationToken cancellationToken = default) =>
        _context.ExecuteInTransactionAsync(() => DeleteFeedPurchaseCoreAsync(id, cancellationToken), cancellationToken);

    private async Task<bool> DeleteFeedPurchaseCoreAsync(int id, CancellationToken cancellationToken)
    {
        var entity = await _context.FeedPurchases.FindAsync([id], cancellationToken);

        if (entity is null) return false;

        await MonthLockGuard.EnsureEditableAsync(_context, entity.Date, cancellationToken);
        var feedType = entity.FeedType;
        await AdjustFeedStockAsync(entity.FeedType, -entity.Kg, cancellationToken: cancellationToken);
        await ReversePurchaseMoneyAsync(entity.Id, cancellationToken);
        await SyncPurchasePayableAsync(entity, deleted: true, cancellationToken);
        _context.FeedPurchases.Remove(entity);
        await _context.SaveChangesAsync(cancellationToken);
        await RefreshPurchaseRateAsync(feedType, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
        return true;

    }



    public async Task UpdateFeedStockAsync(UpdateFeedStockViewModel model, CancellationToken cancellationToken = default)

    {

        var entity = await _context.FeedPrices.FirstOrDefaultAsync(p => p.FeedType == model.FeedType, cancellationToken);

        if (entity is null) return;

        var settings = await LoadFeedSettingsDtoAsync(cancellationToken);

        var purchased = await _context.FeedPurchases.AsNoTracking()

            .Where(p => p.FeedType == model.FeedType)

            .SumAsync(p => p.Kg, cancellationToken);

        var used = await _context.FeedUsageRecords.AsNoTracking()

            .Where(u => u.FeedType == model.FeedType)

            .SumAsync(u => u.Kg, cancellationToken);

        settings.OpeningStockByFeed[model.FeedType] = FeedStockHelper.InferOpeningKg(model.StockKg, purchased, used);

        await SaveFeedSettingsDtoAsync(settings, cancellationToken);

        entity.StockKg = Math.Max(0, model.StockKg);

        if (entity.StockKg > entity.StockKgFull)

            entity.StockKgFull = entity.StockKg;

        entity.UpdatedDate = DateTime.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);
        await ClearShortageAlertsForStockedFeedsAsync(cancellationToken);

    }



    public async Task<FeedPriceViewModel> AddFeedTypeAsync(AddFeedTypeViewModel model, CancellationToken cancellationToken = default)

    {
        if (model.PricePerKg < 1)
            throw new InvalidOperationException("Enter a price of at least Rs 1 per kg (or leave the feed off recipes until the price is known).");

        var displayName = model.DisplayName.Trim();

        var feedType = GenerateFeedKey(displayName);

        if (await _context.FeedPrices.AnyAsync(p => p.FeedType == feedType, cancellationToken))

        {

            var i = 2;

            var baseKey = feedType;

            while (await _context.FeedPrices.AnyAsync(p => p.FeedType == feedType, cancellationToken))

                feedType = $"{baseKey}_{i++}";

        }



        var useType = FeedTypes.IsDirectUse(model.UseType) ? FeedTypes.UseDirect : FeedTypes.UseRecipe;
        var price = new FeedPrice
        {
            FeedType = feedType,
            DisplayName = displayName,
            PricePerKg = model.PricePerKg,
            StockKg = 0,
            StockKgFull = 0,
            UseType = useType
        };

        _context.FeedPrices.Add(price);



        if (FeedTypes.IsMixIngredient(feedType) && useType != FeedTypes.UseDirect)

        {

            var allRecipes = await GetAllMixRecipesAsync(cancellationToken);

            foreach (var recipe in allRecipes.Values)

                recipe[feedType] = 0;

            await SaveAllMixRecipesAsync(allRecipes, cancellationToken);

        }



        await _context.SaveChangesAsync(cancellationToken);

        return new FeedPriceViewModel { FeedType = feedType, DisplayName = displayName, PricePerKg = model.PricePerKg, StockKg = 0, UseType = useType };

    }



    public async Task<bool> DeleteFeedTypeAsync(string feedType, CancellationToken cancellationToken = default)

    {

        if (string.Equals(feedType, FeedTypes.Fodder, StringComparison.OrdinalIgnoreCase) ||

            string.Equals(feedType, FeedTypes.FodderDry, StringComparison.OrdinalIgnoreCase))

            return false;



        var price = await _context.FeedPrices.FirstOrDefaultAsync(p => p.FeedType == feedType, cancellationToken);

        if (price is null) return false;



        var planItems = await _context.FeedPlanItems.Where(i => i.FeedType == feedType).ToListAsync(cancellationToken);

        _context.FeedPlanItems.RemoveRange(planItems);

        _context.FeedPrices.Remove(price);



        var allRecipes = await GetAllMixRecipesAsync(cancellationToken);

        foreach (var recipe in allRecipes.Values)

            recipe.Remove(feedType);

        await SaveAllMixRecipesAsync(allRecipes, cancellationToken);



        await _context.SaveChangesAsync(cancellationToken);

        return true;

    }



    public decimal CalculateDailyFeedCost(decimal mixKgPerDay, string? statusKey = null)

    {

        statusKey ??= DisplayHelper.StatusKey(GoatStatus.Milking);

        var prices = _context.FeedPrices.AsNoTracking().ToDictionary(p => p.FeedType, p => p.PricePerKg);

        var mixCost = GetMixCostPerKg(statusKey);

        var plan = Enum.TryParse<GoatStatus>(statusKey, ignoreCase: true, out var planStatus)
            ? _context.FeedPlans.AsNoTracking().FirstOrDefault(p => p.StatusKey == planStatus)
            : null;

        if (plan is null)

            return MixRecipeHelper.PlanDailyFeedCost(mixKgPerDay, mixCost);



        var fodderPool = LoadFodderPoolDtoAsync().GetAwaiter().GetResult();

        var fodderDaily = FodderPoolHelper.DailyTotal(fodderPool);

        var totalShare = StatusOrder.Sum(st =>

        {

            var n = _goatService.CountByStatus(st);

            var p = _context.FeedPlans.AsNoTracking().FirstOrDefault(x => x.StatusKey == st);

            return p is null ? 0 : p.FodderKgPerDay * n;

        });

        var totalHeads = StatusOrder.Sum(st => _goatService.CountByStatus(st));

        var fodderCost = CalculateFodderCostPerGoat(plan.FodderKgPerDay, fodderDaily, totalShare, totalHeads, fodderPool.Mode);

        return MixRecipeHelper.PlanDailyFeedCostV41(

            mixKgPerDay, mixCost, plan.FodderDryKgPerDay, prices.GetValueOrDefault(FeedTypes.FodderDry), fodderCost);

    }



    public decimal CalculateFarmFeedMonthly() => CalculateFarmFeedMonthlyInternal(feedOnly: true);

    public decimal CalculateFarmFeedDaily() => CalculateFarmFeedMonthly() / 30m;

    public decimal CalculateMilkingGroupFeedDaily() => CalculateMilkingGroupFeedMonthly() / 30m;

    public async Task<decimal> GetFeedStockBookValueAsync(CancellationToken cancellationToken = default)
    {
        var prices = await GetEffectivePriceDictionaryAsync(cancellationToken);
        var rows = await _context.FeedPrices.AsNoTracking().ToListAsync(cancellationToken);
        return rows.Sum(f => f.StockKg * prices.GetValueOrDefault(f.FeedType, f.PricePerKg));
    }

    public decimal CalculateFarmMedicineMonthly() => 0;



    public decimal GetFeedPurchasedMonthly(string month)

    {

        var (monthStart, monthEnd) = MonthHelper.GetMonthRange(month);

        var purchases = _context.FeedPurchases.AsNoTracking().ToList();

        decimal total = 0;

        foreach (var p in purchases)

        {

            var months = Math.Clamp(p.AllocationMonths <= 0 ? 1 : p.AllocationMonths, 1, 12);

            var perMonth = p.Amount / months;

            for (var i = 0; i < months; i++)

            {

                var d = p.Date.AddMonths(i);

                if (d >= monthStart && d < monthEnd)

                    total += perMonth;

            }

        }

        return total;

    }

    public async Task<decimal> GetFeedUsedCostAsync(DateOnly from, DateOnly toExclusive, CancellationToken cancellationToken = default)
    {
        var prices = await GetEffectivePriceDictionaryAsync(cancellationToken);
        var usage = await _context.FeedUsageRecords.AsNoTracking()
            .Where(u => u.Date >= from && u.Date < toExclusive && !u.IsStockCheck)
            .ToListAsync(cancellationToken);
        return usage.Sum(u => u.Kg * prices.GetValueOrDefault(u.FeedType));
    }

    public async Task<IReadOnlyList<FeedStockRowViewModel>> GetFeedStockRowsAsync(CancellationToken cancellationToken = default)

    {

        await RunAutoUsageAsync(cancellationToken);

        var feedSettings = await LoadFeedSettingsDtoAsync(cancellationToken);

        var prices = await GetEffectivePriceDictionaryAsync(cancellationToken);

        var feedCatalog = await GetFeedCatalogAsync(cancellationToken);

        var plans = await _context.FeedPlans.AsNoTracking().ToListAsync(cancellationToken);

        var allRecipes = await GetAllMixRecipesAsync(cancellationToken);

        var mixFeedKeys = MixRecipeHelper.MixFeedKeys(

            feedCatalog.Where(f => !FeedTypes.IsDirectUse(f.UseType)).Select(f => f.FeedType)).ToList();

        var herd = await LoadHerdSnapshotAsync(cancellationToken);

        var customGroups = await _context.CustomFeedingGroups.AsNoTracking().ToListAsync(cancellationToken);

        var directPlans = await LoadDirectPlansAsync(cancellationToken);
        var seasonAsOf = DateOnly.FromDateTime(DateTime.Today);
        var kidDietState = await LoadKidMilkDietAsync(cancellationToken);

        var dailyUse = AugmentDailyUseWithKidDiet(
            BuildDailyUseMap(plans, allRecipes, mixFeedKeys, herd, customGroups, feedCatalog, directPlans, seasonAsOf, feedSettings.ActiveMonthsByFeed),
            herd, KidMilkDietHelper.ActiveMonths(kidDietState), allRecipes, mixFeedKeys);

        var stockFeeds = feedCatalog.Where(f => FeedTypes.IsPurchasable(f.FeedType)).ToList();

        var purchasedTotals = await GetPurchasedTotalsAsync(cancellationToken);

        var usedTotals = await GetUsedTotalsAsync(cancellationToken);

        return BuildStockRows(stockFeeds, dailyUse, prices, purchasedTotals, usedTotals, feedSettings,
            await GetShortTotalsAsync(cancellationToken));

    }



    public async Task<FeedStockRebuildViewModel> RebuildFeedStockAsync(CancellationToken cancellationToken = default)

    {

        var feedSettings = await LoadFeedSettingsDtoAsync(cancellationToken);

        var catalog = (await _context.FeedPrices.ToListAsync(cancellationToken))
            .Where(p => FeedTypes.IsPurchasable(p.FeedType))
            .ToList();

        var purchasesByFeed = (await _context.FeedPurchases.AsNoTracking()
                .Select(p => new { p.FeedType, p.Date, p.Kg })
                .ToListAsync(cancellationToken))
            .GroupBy(p => p.FeedType, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(p => (p.Date, p.Kg)).ToList(), StringComparer.OrdinalIgnoreCase);
        var usageByFeed = (await _context.FeedUsageRecords.ToListAsync(cancellationToken))
            .GroupBy(u => u.FeedType, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        var adjusted = 0;

        foreach (var price in catalog)

        {

            feedSettings.OpeningStockByFeed.TryGetValue(price.FeedType, out var opening);

            var computed = FeedStockHelper.ReplayUsage(
                opening,
                purchasesByFeed.GetValueOrDefault(price.FeedType) ?? [],
                usageByFeed.GetValueOrDefault(price.FeedType) ?? []);

            if (Math.Abs(price.StockKg - computed) >= 0.05m)

            {

                price.StockKg = computed;

                if (computed > price.StockKgFull)

                    price.StockKgFull = computed;

                price.UpdatedDate = DateTime.UtcNow;

                adjusted++;

            }

            feedSettings.OpeningStockByFeed[price.FeedType] = opening;

        }

        await SaveFeedSettingsDtoAsync(feedSettings, cancellationToken);

        await _context.SaveChangesAsync(cancellationToken);
        await ClearShortageAlertsForStockedFeedsAsync(cancellationToken);
        await ResyncFeedShortageAlertsWithTodayUsageAsync(cancellationToken);

        return new FeedStockRebuildViewModel

        {

            Adjusted = adjusted,

            Message = adjusted == 0

                ? "Store stock already matches purchases and usage."

                : $"Rebuilt stock on {adjusted} feed type(s)."

        };

    }



    public decimal GetFeedPurchasedKg(string month)

    {

        var (monthStart, monthEnd) = MonthHelper.GetMonthRange(month);

        return _context.FeedPurchases.AsNoTracking()

            .Where(p => p.Date >= monthStart && p.Date < monthEnd)

            .Sum(p => p.Kg);

    }



    private decimal CalculateMilkingGroupFeedMonthly()
    {
        var prices = GetEffectivePriceDictionaryAsync(CancellationToken.None).GetAwaiter().GetResult();
        var plans = _context.FeedPlans.AsNoTracking().ToList();
        var allRecipes = GetAllMixRecipesAsync().GetAwaiter().GetResult();
        var mixFeedKeys = MixRecipeHelper.MixFeedKeys(prices.Keys).ToList();
        var fodderPool = LoadFodderPoolDtoAsync().GetAwaiter().GetResult();
        var fodderDaily = FodderPoolHelper.DailyTotal(fodderPool);
        var herd = LoadHerdSnapshotAsync(CancellationToken.None).GetAwaiter().GetResult();
        var customGroups = _context.CustomFeedingGroups.AsNoTracking().ToList();

        var totalShare = StatusOrder.Sum(st =>
        {
            var n = CountFeedPlan(herd, st);
            var plan = plans.FirstOrDefault(p => p.StatusKey == st);
            return plan is null ? 0 : plan.FodderKgPerDay * n;
        }) + customGroups.Sum(g => g.FodderKgPerDay * CountCustomGroup(herd, g.Id));
        var totalHeads = FeedPlanHeadcount(herd, customGroups);

        var plan = plans.FirstOrDefault(p => p.StatusKey == GoatStatus.Milking);
        if (plan is null) return 0;
        var n = CountFeedPlan(herd, GoatStatus.Milking);
        if (n <= 0) return 0;

        var recipeKey = DisplayHelper.StatusKey(GoatStatus.Milking);
        var recipe = allRecipes.GetValueOrDefault(recipeKey) ?? new Dictionary<string, decimal>(MixRecipeHelper.DefaultRecipe);
        var mixCost = MixRecipeHelper.MixCostPerKg(recipe, prices, mixFeedKeys);
        var fodderCost = CalculateFodderCostPerGoat(plan.FodderKgPerDay, fodderDaily, totalShare, totalHeads, fodderPool.Mode);
        var daily = MixRecipeHelper.PlanDailyFeedCostV41(
            plan.MixKgPerDay, mixCost, plan.FodderDryKgPerDay, prices.GetValueOrDefault(FeedTypes.FodderDry), fodderCost);
        return daily * 30 * n;
    }

    private decimal CalculateFarmFeedMonthlyInternal(bool feedOnly)

    {
        var prices = GetEffectivePriceDictionaryAsync(CancellationToken.None).GetAwaiter().GetResult();
        var plans = _context.FeedPlans.AsNoTracking().ToList();
        var allRecipes = GetAllMixRecipesAsync().GetAwaiter().GetResult();
        var mixFeedKeys = MixRecipeHelper.MixFeedKeys(prices.Keys).ToList();
        var fodderPool = LoadFodderPoolDtoAsync().GetAwaiter().GetResult();
        var fodderDaily = FodderPoolHelper.DailyTotal(fodderPool);
        var herd = LoadHerdSnapshotAsync(CancellationToken.None).GetAwaiter().GetResult();
        var customGroups = _context.CustomFeedingGroups.AsNoTracking().ToList();

        var totalShare = StatusOrder.Sum(st =>
        {
            var n = CountFeedPlan(herd, st);
            var plan = plans.FirstOrDefault(p => p.StatusKey == st);
            return plan is null ? 0 : plan.FodderKgPerDay * n;
        }) + customGroups.Sum(g => g.FodderKgPerDay * CountCustomGroup(herd, g.Id));

        var totalHeads = FeedPlanHeadcount(herd, customGroups);

        decimal total = 0;

        void AddMonthly(FeedPlan plan, string recipeKey, int n)
        {
            if (n <= 0) return;
            var recipe = allRecipes.GetValueOrDefault(recipeKey) ?? new Dictionary<string, decimal>(MixRecipeHelper.DefaultRecipe);
            var mixCost = MixRecipeHelper.MixCostPerKg(recipe, prices, mixFeedKeys);
            var fodderCost = CalculateFodderCostPerGoat(plan.FodderKgPerDay, fodderDaily, totalShare, totalHeads, fodderPool.Mode);
            var daily = MixRecipeHelper.PlanDailyFeedCostV41(
                plan.MixKgPerDay, mixCost, plan.FodderDryKgPerDay, prices.GetValueOrDefault(FeedTypes.FodderDry), fodderCost);
            total += daily * 30 * n;
        }

        foreach (var st in StatusOrder)
        {
            var n = CountFeedPlan(herd, st);
            var plan = plans.FirstOrDefault(p => p.StatusKey == st);
            if (plan is null) continue;
            AddMonthly(plan, DisplayHelper.StatusKey(st), n);
        }

        foreach (var fg in customGroups)
        {
            var n = CountCustomGroup(herd, fg.Id);
            if (n <= 0) continue;
            var recipeKey = string.IsNullOrWhiteSpace(fg.RecipeFrom) ? "milking" : fg.RecipeFrom.Trim();
            var pseudo = new FeedPlan
            {
                MixKgPerDay = fg.MixKgPerDay,
                FodderKgPerDay = fg.FodderKgPerDay,
                FodderDryKgPerDay = fg.FodderDryKgPerDay
            };
            AddMonthly(pseudo, recipeKey, n);
        }

        return total;

    }



    private async Task<Dictionary<string, Dictionary<string, decimal>>> GetAllMixRecipesAsync(CancellationToken cancellationToken = default)

    {

        var setting = await _context.AppSettings.AsNoTracking()

            .FirstOrDefaultAsync(s => s.Key == AppSettingKeys.MixRecipes, cancellationToken);



        if (setting is not null && !string.IsNullOrWhiteSpace(setting.Value))

        {

            try

            {

                var parsed = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, decimal>>>(setting.Value);

                if (parsed is not null)
                {
                    var dict = new Dictionary<string, Dictionary<string, decimal>>(parsed, StringComparer.OrdinalIgnoreCase);
                    if (!dict.ContainsKey(FeedTypes.KidStarter))
                        dict[FeedTypes.KidStarter] = new Dictionary<string, decimal>(MixRecipeHelper.DefaultKidStarterRecipe, StringComparer.OrdinalIgnoreCase);
                    return dict;
                }

            }

            catch { /* fall through */ }

        }



        var legacy = await GetMixRecipeAsync(cancellationToken);

        var result = new Dictionary<string, Dictionary<string, decimal>>(StringComparer.OrdinalIgnoreCase);

        foreach (var st in StatusOrder)

        {

            var key = DisplayHelper.StatusKey(st);

            if (MixRecipeHelper.DefaultRecipesPerStatus.TryGetValue(st, out var def))

                result[key] = new Dictionary<string, decimal>(def, StringComparer.OrdinalIgnoreCase);

            else

                result[key] = new Dictionary<string, decimal>(legacy, StringComparer.OrdinalIgnoreCase);

        }

        if (!result.ContainsKey(FeedTypes.KidStarter))
            result[FeedTypes.KidStarter] = new Dictionary<string, decimal>(MixRecipeHelper.DefaultKidStarterRecipe, StringComparer.OrdinalIgnoreCase);

        return result;

    }



    private async Task SaveAllMixRecipesAsync(

        Dictionary<string, Dictionary<string, decimal>> recipes,

        CancellationToken cancellationToken)

    {

        var json = JsonSerializer.Serialize(recipes);

        var setting = await _context.AppSettings.FirstOrDefaultAsync(s => s.Key == AppSettingKeys.MixRecipes, cancellationToken);

        if (setting is null)

            _context.AppSettings.Add(new AppSetting { Key = AppSettingKeys.MixRecipes, Value = json });

        else

        {

            setting.Value = json;

            setting.UpdatedDate = DateTime.UtcNow;

        }

        await _context.SaveChangesAsync(cancellationToken);

    }



    private async Task<FodderPoolDto> LoadFodderPoolDtoAsync(CancellationToken cancellationToken = default)

    {

        var setting = await _context.AppSettings.AsNoTracking()

            .FirstOrDefaultAsync(s => s.Key == AppSettingKeys.FodderPool, cancellationToken);

        if (setting is null || string.IsNullOrWhiteSpace(setting.Value))

            return FodderPoolHelper.DefaultPool();



        try

        {

            return JsonSerializer.Deserialize<FodderPoolDto>(setting.Value) ?? FodderPoolHelper.DefaultPool();

        }

        catch

        {

            return FodderPoolHelper.DefaultPool();

        }

    }



    private async Task SaveFodderPoolDtoAsync(FodderPoolDto dto, CancellationToken cancellationToken)

    {

        var json = JsonSerializer.Serialize(dto);

        var setting = await _context.AppSettings.FirstOrDefaultAsync(s => s.Key == AppSettingKeys.FodderPool, cancellationToken);

        if (setting is null)

            _context.AppSettings.Add(new AppSetting { Key = AppSettingKeys.FodderPool, Value = json });

        else

        {

            setting.Value = json;

            setting.UpdatedDate = DateTime.UtcNow;

        }

        await _context.SaveChangesAsync(cancellationToken);

    }



    private async Task<FeedSettingsDto> LoadFeedSettingsDtoAsync(CancellationToken cancellationToken = default)

    {

        var setting = await _context.AppSettings.AsNoTracking()

            .FirstOrDefaultAsync(s => s.Key == AppSettingKeys.FeedSettings, cancellationToken);

        if (setting is null || string.IsNullOrWhiteSpace(setting.Value))

            return new FeedSettingsDto();



        try

        {

            return JsonSerializer.Deserialize<FeedSettingsDto>(setting.Value) ?? new FeedSettingsDto();

        }

        catch

        {

            return new FeedSettingsDto();

        }

    }



    private async Task SaveFeedSettingsDtoAsync(FeedSettingsDto dto, CancellationToken cancellationToken)

    {

        var json = JsonSerializer.Serialize(dto);

        var setting = await _context.AppSettings.FirstOrDefaultAsync(s => s.Key == AppSettingKeys.FeedSettings, cancellationToken);

        if (setting is null)

            _context.AppSettings.Add(new AppSetting { Key = AppSettingKeys.FeedSettings, Value = json });

        else

        {

            setting.Value = json;

            setting.UpdatedDate = DateTime.UtcNow;

        }

        await _context.SaveChangesAsync(cancellationToken);

    }



    private static decimal CalculateFodderCostPerGoat(
        decimal fodderKgPerGoat,
        decimal fodderDailyPool,
        decimal totalFodderShare,
        int totalGoatsForPool,
        string mode)

    {

        if (fodderDailyPool <= 0) return 0;

        if (totalGoatsForPool <= 0) return 0;



        if (string.Equals(mode, "equal", StringComparison.OrdinalIgnoreCase))

            return fodderDailyPool / totalGoatsForPool;



        if (totalFodderShare <= 0)

            return fodderDailyPool / totalGoatsForPool;



        return fodderDailyPool * (fodderKgPerGoat / totalFodderShare);

    }



    private async Task<HashSet<string>> LoadFodderFinanceRefsAsync(CancellationToken cancellationToken) =>
        (await _context.LedgerTransactions.AsNoTracking()
            .Where(t => t.Reference != null && t.Reference.StartsWith("fodder_pool:"))
            .Select(t => t.Reference!)
            .ToListAsync(cancellationToken))
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private async Task<Dictionary<string, FodderFinanceMatch?>> LoadFodderMatchesAsync(
        FodderPoolDto dto,
        CancellationToken cancellationToken)
    {
        var year = DateTime.Today.Year;
        var recurring = await _context.RecurringCosts.AsNoTracking().ToListAsync(cancellationToken);
        var expenses = await _context.Expenses.AsNoTracking()
            .Where(e => e.Date.Year == year)
            .ToListAsync(cancellationToken);
        var dict = new Dictionary<string, FodderFinanceMatch?>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in dto.Items)
            dict[item.Id] = FodderFinanceMatchHelper.TryMatch(item.Label, recurring, expenses, year);
        return dict;
    }

    private FodderPoolViewModel BuildFodderPoolViewModel(
        FodderPoolDto dto,
        IReadOnlyList<FeedPlan> plans,
        IReadOnlyDictionary<string, FodderFinanceMatch?> financeMatches,
        IReadOnlySet<string> financeRefs,
        string monthKey,
        IReadOnlyList<HerdSnap>? herd = null,
        IReadOnlyList<CustomFeedingGroup>? customGroups = null)

    {

        var yearly = FodderPoolHelper.AnnualTotal(dto);

        var daily = FodderPoolHelper.DailyTotalForMonth(dto, monthKey);

        customGroups ??= [];
        var heads = herd is not null
            ? FeedPlanHeadcount(herd, customGroups)
            : StatusOrder.Sum(st => _goatService.CountByStatus(st));

        var kgDay = herd is not null
            ? StatusOrder.Sum(st =>
            {
                var n = CountFeedPlan(herd, st);
                var plan = plans.FirstOrDefault(p => p.StatusKey == st);
                return plan is null ? 0 : plan.FodderKgPerDay * n;
            }) + customGroups.Sum(g => g.FodderKgPerDay * CountCustomGroup(herd, g.Id))
            : StatusOrder.Sum(st =>
            {
                var n = _goatService.CountByStatus(st);
                var plan = plans.FirstOrDefault(p => p.StatusKey == st);
                return plan is null ? 0 : plan.FodderKgPerDay * n;
            });



        decimal? perKg = kgDay > 0 ? daily / kgDay : null;

        decimal? perAcre = dto.Acres > 0 ? yearly / dto.Acres : null;



        var note = yearly <= 0

            ? "<span style=\"color:var(--amber)\">Add your green-fodder land costs above to give green fodder a real cost.</span>"

            : $"<span class=\"breed\">Works out to about <b>Rs {(perKg?.ToString("F1") ?? "—")} per kg</b> of green fodder" +

              (dto.Acres > 0 ? $" · <b>{DisplayHelper.FormatRs(yearly / dto.Acres)}</b> per acre / year" : "") +

              " · compare with buying chaara from the market to see if growing it is worth it.</span>";



        return new FodderPoolViewModel

        {

            Acres = dto.Acres,

            Mode = dto.Mode ?? "share",

            Items = dto.Items.Select(i =>
            {
                var months = FodderPoolHelper.EffectiveMonths(i.AllocateMonths);
                financeMatches.TryGetValue(i.Id, out var match);
                var posted = financeRefs.Contains("fodder_pool:" + i.Id);
                var vm = new FodderPoolItemViewModel
                {
                    Id = i.Id,
                    Label = i.Label,
                    Amount = i.Amount,
                    PaidDate = i.PaidDate?.ToString("yyyy-MM-dd"),
                    AllocateMonths = months,
                    AccountId = i.AccountId,
                    PaidAmount = i.Amount > 0 ? i.Amount : i.PaidAmount,
                    PostedToFinance = posted,
                    FinanceDuplicateName = match?.Name,
                    FinanceDuplicateWhere = match?.Where
                };
                if (posted && i.PaidDate.HasValue)
                {
                    var per = FodderPoolHelper.AverageMonthlyAmount(i);
                    vm.ResultLine =
                        $"✓ Cash: {DisplayHelper.FormatRs(i.Amount)} on {FodderPoolHelper.FormatPaidDate(i.PaidDate.Value)} · " +
                        $"P&L: {DisplayHelper.FormatRs(per)}/month × {months} ({FodderPoolHelper.FormatMonthRangeLabel(i.PaidDate.Value, months)})";
                    if (match is not null)
                        vm.ResultLine += $" · also looks like {match.Name} ({match.Where}) in Finance — make sure it is not entered twice";
                }
                else if (i.Amount > 0)
                {
                    vm.ResultLine = i.AccountId is > 0
                        ? "Not in Finance yet — pick the paid date to post it"
                        : "Not in Finance yet — choose Paid from (Cash or Bank) to post it";
                }
                else if (match is not null)
                {
                    vm.ResultLine = $"Similar cost already in Finance as {match.Name} ({match.Where})";
                }
                return vm;
            }).ToList(),

            YearlyTotal = yearly,

            DailyTotal = daily,

            AveragePerGoatDay = heads > 0 ? daily / heads : 0,

            CostPerKgGreen = perKg,

            CostPerAcreYear = perAcre,

            NoteHtml = note

        };

    }



    private static FeedSettingsViewModel BuildFeedSettingsViewModel(FeedSettingsDto dto) => new()

    {

        AutoUsage = dto.AutoUsage,

        LastUsageDate = dto.LastUsageDate,

        AutoInfoHtml = !string.IsNullOrWhiteSpace(dto.LastUsageDate)

            ? $"<span class=\"breed\">Stock reduces automatically each day from your feed plan · up to date to <b>{System.Net.WebUtility.HtmlEncode(dto.LastUsageDate)}</b></span>"

            : "<span class=\"breed\">Stock will start reducing automatically from tomorrow.</span>"

    };



    private MixRecipeStatusViewModel BuildMixRecipeStatusViewModel(

        string statusKey,

        IReadOnlyDictionary<string, Dictionary<string, decimal>> allRecipes,

        IReadOnlyList<string> mixFeedKeys,

        IReadOnlyList<FeedPrice> feedCatalog,

        IReadOnlyDictionary<string, decimal> prices)

    {

        var text = DisplayHelper.FeedRecipeLabel(statusKey);

        var recipe = allRecipes.GetValueOrDefault(statusKey)

            ?? (string.Equals(statusKey, FeedTypes.KidStarter, StringComparison.OrdinalIgnoreCase)
                ? new Dictionary<string, decimal>(MixRecipeHelper.DefaultKidStarterRecipe, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, decimal>(MixRecipeHelper.DefaultRecipe, StringComparer.OrdinalIgnoreCase));

        var items = BuildMixRecipeItems(recipe, mixFeedKeys, feedCatalog, prices);

        var totalKg = MixRecipeHelper.MixTotalKg(recipe, mixFeedKeys);

        var batchCost = MixRecipeHelper.MixBatchCost(recipe, prices, mixFeedKeys);

        var costPerKg = MixRecipeHelper.MixCostPerKg(recipe, prices, mixFeedKeys);
        var missingKeys = MixRecipeHelper.MissingPriceKeys(recipe, prices, mixFeedKeys);
        var priceMissing = missingKeys.Count > 0;



        var compareKeys = MixRecipeHelper.RecipeOptions.Select(o => o.Key).ToList();
        var compare = compareKeys.Select(key =>
        {
            var r = allRecipes.GetValueOrDefault(key) ?? recipe;
            var missing = MixRecipeHelper.HasMissingPrice(r, prices, mixFeedKeys);
            return new MixRecipeCostCompareViewModel
            {
                StatusKey = key,
                StatusDisplay = DisplayHelper.FeedRecipeLabel(key),
                CostPerKg = missing ? 0 : MixRecipeHelper.MixCostPerKg(r, prices, mixFeedKeys),
                PriceMissing = missing,
                IsActive = string.Equals(key, statusKey, StringComparison.OrdinalIgnoreCase)
            };
        }).ToList();



        return new MixRecipeStatusViewModel

        {

            StatusKey = statusKey,

            StatusDisplay = text,

            Items = items,

            TotalKg = totalKg,

            BatchCost = priceMissing ? 0 : batchCost,

            CostPerKg = priceMissing ? 0 : costPerKg,

            PriceMissing = priceMissing,

            MissingPriceNames = missingKeys
                .Select(k => feedCatalog.FirstOrDefault(f => f.FeedType == k)?.DisplayName ?? k)
                .ToList(),

            AllStatusCosts = compare

        };

    }



    private static List<MixRecipeItemViewModel> BuildMixRecipeItems(

        IReadOnlyDictionary<string, decimal> recipe,

        IReadOnlyList<string> mixFeedKeys,

        IReadOnlyList<FeedPrice> feedCatalog,

        IReadOnlyDictionary<string, decimal> prices)

    {

        var mixTotalKg = MixRecipeHelper.MixTotalKg(recipe, mixFeedKeys);

        return mixFeedKeys.Select(k =>

        {

            var feed = feedCatalog.First(f => f.FeedType == k);

            var kg = recipe.GetValueOrDefault(k);
            var price = prices.GetValueOrDefault(k);

            return new MixRecipeItemViewModel

            {

                FeedType = k,

                DisplayName = feed.DisplayName,

                KgInBatch = kg,

                BatchCost = price > 0 ? kg * price : 0,

                PricePerKg = price > 0 ? price : null,

                PriceMissing = price <= 0,

                Percent = mixTotalKg > 0 ? (int)Math.Round(kg / mixTotalKg * 100) : 0

            };

        }).ToList();

    }



    private async Task<List<FeedPrice>> GetFeedCatalogAsync(CancellationToken cancellationToken) =>

        await _context.FeedPrices.AsNoTracking().OrderBy(p => p.Id).ToListAsync(cancellationToken);



    private async Task<Dictionary<string, decimal>> GetPriceDictionaryAsync(CancellationToken cancellationToken) =>

        await _context.FeedPrices.AsNoTracking()

            .ToDictionaryAsync(p => p.FeedType, p => p.PricePerKg, cancellationToken);



    private async Task<Dictionary<string, decimal>> GetEffectivePriceDictionaryAsync(CancellationToken cancellationToken)
    {
        var catalog = await GetPriceDictionaryAsync(cancellationToken);
        var lastBuy = (await _context.FeedPurchases.AsNoTracking()
                .Where(p => p.RatePerKg > 0)
                .Select(p => new { p.FeedType, p.Date, p.Id, p.RatePerKg })
                .ToListAsync(cancellationToken))
            .GroupBy(p => p.FeedType, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(p => p.Date).ThenByDescending(p => p.Id).First().RatePerKg,
                StringComparer.OrdinalIgnoreCase);
        // Master price first, then the last purchase rate. A feed with neither stays out: "Price missing", never Rs 0.
        var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var (feedType, master) in catalog)
        {
            if (master > 0) result[feedType] = master;
            else if (lastBuy.TryGetValue(feedType, out var rate)) result[feedType] = rate;
        }
        foreach (var (feedType, rate) in lastBuy)
            result.TryAdd(feedType, rate);
        return result;
    }



    private async Task<Dictionary<string, decimal>> GetPurchasedTotalsAsync(CancellationToken cancellationToken) =>

        await _context.FeedPurchases.AsNoTracking()

            .GroupBy(p => p.FeedType)

            .Select(g => new { FeedType = g.Key, Total = g.Sum(x => x.Kg) })

            .ToDictionaryAsync(x => x.FeedType, x => x.Total, cancellationToken);



    private async Task<Dictionary<string, decimal>> GetShortTotalsAsync(CancellationToken cancellationToken) =>
        await _context.FeedUsageRecords.AsNoTracking()
            .Where(u => u.ShortfallKg > 0)
            .GroupBy(u => u.FeedType)
            .Select(g => new { FeedType = g.Key, Total = g.Sum(x => x.ShortfallKg) })
            .ToDictionaryAsync(x => x.FeedType, x => x.Total, cancellationToken);

    private async Task<Dictionary<string, decimal>> GetUsedTotalsAsync(CancellationToken cancellationToken) =>

        await _context.FeedUsageRecords.AsNoTracking()

            .GroupBy(u => u.FeedType)

            .Select(g => new { FeedType = g.Key, Total = g.Sum(x => x.Kg) })

            .ToDictionaryAsync(x => x.FeedType, x => x.Total, cancellationToken);



    private static Dictionary<string, decimal> AugmentDailyUseWithKidDiet(
        IReadOnlyDictionary<string, decimal> daily,
        IReadOnlyList<HerdSnap> herd,
        IReadOnlyList<KidMilkMonthViewModel> months,
        IReadOnlyDictionary<string, Dictionary<string, decimal>> allRecipes,
        IReadOnlyList<string> mixFeedKeys)
    {
        var kg = daily.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
        if (months.Count == 0) return kg;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var starter = allRecipes.GetValueOrDefault(FeedTypes.KidStarter)
            ?? new Dictionary<string, decimal>(MixRecipeHelper.DefaultKidStarterRecipe, StringComparer.OrdinalIgnoreCase);
        var starterTotal = MixRecipeHelper.MixTotalKg(starter, mixFeedKeys);
        foreach (var g in herd.Where(OnMilkDiet))
        {
            var age = AgeDaysOn(g, today);
            var i = KidMilkDietHelper.BandForAge(age);
            if (i < 0 || i >= months.Count) continue;
            var m = months[i];
            var (powderG, _) = KidMilkDietHelper.KidDailyMilk(m, g.KidMilkType, age);
            kg[FeedTypes.MilkPowder] = kg.GetValueOrDefault(FeedTypes.MilkPowder) + powderG / 1000m;
            kg[FeedTypes.Fodder] = kg.GetValueOrDefault(FeedTypes.Fodder) + m.GreenG / 1000m;
            kg[FeedTypes.FodderDry] = kg.GetValueOrDefault(FeedTypes.FodderDry) + m.DryG / 1000m;
            var mixKg = m.MixG / 1000m;
            if (mixKg > 0 && starterTotal > 0)
            {
                foreach (var key in mixFeedKeys)
                    kg[key] = kg.GetValueOrDefault(key) + mixKg * (starter.GetValueOrDefault(key) / starterTotal);
            }
        }
        return kg;
    }

    private IReadOnlyDictionary<string, decimal> BuildDailyUseMap(
        IReadOnlyList<FeedPlan> plans,
        IReadOnlyDictionary<string, Dictionary<string, decimal>> allRecipes,
        IReadOnlyList<string> mixFeedKeys,
        IReadOnlyList<HerdSnap> herd,
        IReadOnlyList<CustomFeedingGroup> customGroups,
        IReadOnlyList<FeedPrice> catalog,
        Dictionary<string, Dictionary<string, decimal>> directPlans,
        DateOnly asOfDate,
        IReadOnlyDictionary<string, int[]>? activeMonthsByFeed = null)
    {
        var kg = mixFeedKeys.ToDictionary(k => k, _ => 0m, StringComparer.OrdinalIgnoreCase);
        kg[FeedTypes.Fodder] = 0;
        kg[FeedTypes.FodderDry] = 0;
        kg[FeedTypes.MilkPowder] = 0;
        foreach (var f in catalog.Where(x => FeedTypes.IsDirectUse(x.UseType)))
            kg[f.FeedType] = kg.GetValueOrDefault(f.FeedType);

        void AddGroup(string groupKey, string recipeKey, decimal mixKg, decimal fodderKg, decimal dryKg, int n)
        {
            if (n <= 0) return;
            var recipe = allRecipes.GetValueOrDefault(recipeKey) ?? new Dictionary<string, decimal>();
            var mixKgDay = mixKg * n;
            var total = MixRecipeHelper.MixTotalKg(recipe, mixFeedKeys);
            if (total > 0)
            {
                foreach (var k in mixFeedKeys)
                    kg[k] = kg.GetValueOrDefault(k) + mixKgDay * (recipe.GetValueOrDefault(k) / total);
            }
            kg[FeedTypes.Fodder] = kg.GetValueOrDefault(FeedTypes.Fodder) + fodderKg * n;
            kg[FeedTypes.FodderDry] = kg.GetValueOrDefault(FeedTypes.FodderDry) + dryKg * n;
            foreach (var f in catalog.Where(x => FeedTypes.IsDirectUse(x.UseType)))
            {
                var qty = DirectQty(groupKey, f.FeedType, directPlans);
                if (qty > 0 && FeedSeasonHelper.IsActive(f.FeedType, asOfDate, activeMonthsByFeed))
                    kg[f.FeedType] = kg.GetValueOrDefault(f.FeedType) + qty * n;
            }
        }

        foreach (var st in StatusOrder)
        {
            var n = CountFeedPlan(herd, st);
            var plan = plans.FirstOrDefault(p => p.StatusKey == st);
            if (plan is null || n == 0) continue;
            var stKey = DisplayHelper.StatusKey(st);
            AddGroup(stKey, stKey, plan.MixKgPerDay, plan.FodderKgPerDay, plan.FodderDryKgPerDay, n);
        }

        foreach (var fg in customGroups)
        {
            var n = CountCustomGroup(herd, fg.Id);
            var recipeKey = string.IsNullOrWhiteSpace(fg.RecipeFrom) ? "milking" : fg.RecipeFrom;
            AddGroup(FeedGroupKey(fg.Id), recipeKey, fg.MixKgPerDay, fg.FodderKgPerDay, fg.FodderDryKgPerDay, n);
        }

        return kg;
    }



    private static FeedStoreStatsViewModel BuildStoreStats(

        IReadOnlyList<FeedStockRowViewModel> stock,

        IReadOnlyDictionary<string, decimal> dailyUse,

        IReadOnlyDictionary<string, decimal> prices)

    {

        var totalKg = stock.Sum(s => s.StockKg);

        var totalVal = stock.Sum(s => s.StockKg * prices.GetValueOrDefault(s.FeedType));

        var dailyKg = stock.Sum(s => s.KgPerDay);

        return new FeedStoreStatsViewModel

        {

            TotalStockKg = totalKg,

            DailyUsageKg = dailyKg,

            StockValue = totalVal,

            LowStockCount = stock.Count(s => s.IsLowStock)

        };

    }



    private static FeedReorderNoteViewModel? BuildReorderNote(

        IReadOnlyList<FeedStockRowViewModel> stock,

        IReadOnlyDictionary<string, decimal> dailyUse)

    {

        var soon = stock

            .Select(s =>

            {

                var du = dailyUse.GetValueOrDefault(s.FeedType);

                if (du <= 0) return null;

                var daysOut = (int)Math.Floor(s.StockKg / du);

                if (s.StockKgFull > 0)

                {

                    var minLevel = s.StockKgFull * 0.2m;

                    var daysToMin = (int)Math.Floor((s.StockKg - minLevel) / du);

                    if (daysToMin > 21) return null;

                    return new { s.FeedType, s.DisplayName, DaysToMinimum = daysToMin, DaysUntilEmpty = daysOut };

                }

                if (daysOut >= 21) return null;

                return new { s.FeedType, s.DisplayName, DaysToMinimum = daysOut, DaysUntilEmpty = daysOut };

            })

            .Where(x => x is not null)

            .OrderBy(x => x!.DaysToMinimum)

            .FirstOrDefault();



        if (soon is null) return null;



        return new FeedReorderNoteViewModel

        {

            FeedType = soon.FeedType,

            DisplayName = soon.DisplayName,

            DaysToMinimum = soon.DaysToMinimum,

            DaysUntilEmpty = soon.DaysUntilEmpty,

            IsCritical = soon.DaysToMinimum <= 7

        };

    }



    private static IReadOnlyList<FeedStockRowViewModel> BuildStockRows(

        IReadOnlyList<FeedPrice> feedCatalog,

        IReadOnlyDictionary<string, decimal> dailyUse,

        IReadOnlyDictionary<string, decimal> prices,

        IReadOnlyDictionary<string, decimal> purchasedTotals,

        IReadOnlyDictionary<string, decimal> usedTotals,

        FeedSettingsDto feedSettings,

        IReadOnlyDictionary<string, decimal> shortTotals)

    {

        return feedCatalog.Select(f =>

        {

            var purchased = purchasedTotals.GetValueOrDefault(f.FeedType);

            var used = usedTotals.GetValueOrDefault(f.FeedType);

            // N8 — IN STOCK is the live store book on FeedPrices.StockKg (never inflate with inferred book).
            var st = Math.Max(0, f.StockKg);

            var du = dailyUse.GetValueOrDefault(f.FeedType, 0);

            decimal? days = du > 0 ? st / du : null;

            var floorDays = days.HasValue ? (int)Math.Floor(days.Value) : (int?)null;

            var daysText = floorDays.HasValue

                ? $"~{floorDays} day{(floorDays == 1 ? "" : "s")}"

                : "—";

            var color = days switch

            {

                null => "",

                < 7 => "color:#8a261c;font-weight:800",

                < 14 => "color:var(--amber);font-weight:700",

                _ => "color:var(--green-dark);font-weight:700"

            };

            var pct = f.StockKgFull > 0 ? st / f.StockKgFull : (decimal?)null;

            var isLow = (pct is <= 0.2m) || (du > 0 && days is < 14);



            return new FeedStockRowViewModel

            {

                FeedType = f.FeedType,

                DisplayName = f.DisplayName,

                StockKg = st,

                StockKgFull = f.StockKgFull,

                PurchasedKg = purchasedTotals.GetValueOrDefault(f.FeedType),

                UsedKg = usedTotals.GetValueOrDefault(f.FeedType),

                ShortKg = shortTotals.GetValueOrDefault(f.FeedType),

                KgPerDay = du,

                DaysLeft = days,

                DaysLeftText = floorDays.HasValue ? $"{floorDays} days" : "—",

                DaysLeftColor = color,

                StockPercent = pct,

                IsLowStock = isLow,

                AvgCostPerKg = prices.GetValueOrDefault(f.FeedType),

                StatusText = days is null ? "No plan" : days < 7 ? "Order now" : days < 14 ? "Watch" : "Good",

                StatusCssClass = days is null ? "" : days < 7 ? "chip-exp" : days < 14 ? "chip-warn" : "chip-milk"

            };

        }).ToList();

    }



    private async Task AdjustFeedStockAsync(

        string feedType,

        decimal deltaKg,

        bool setFullLevel = false,

        CancellationToken cancellationToken = default)

    {

        if (deltaKg == 0) return;

        var price = await _context.FeedPrices.FirstOrDefaultAsync(p => p.FeedType == feedType, cancellationToken);

        if (price is null) return;

        price.StockKg = Math.Max(0, price.StockKg + deltaKg);

        if (setFullLevel || price.StockKg > price.StockKgFull)

            price.StockKgFull = price.StockKg;

        price.UpdatedDate = DateTime.UtcNow;

    }



    private IReadOnlyList<FeedBuyingRowViewModel> BuildBuyingList(
        IReadOnlyList<FeedPlan> plans,
        IReadOnlyDictionary<string, Dictionary<string, decimal>> allRecipes,
        IReadOnlyDictionary<string, decimal> prices,
        IReadOnlyList<string> mixFeedKeys,
        IReadOnlyList<HerdSnap> herd,
        IReadOnlyList<CustomFeedingGroup> customGroups,
        IReadOnlyList<FeedPrice> catalog,
        Dictionary<string, Dictionary<string, decimal>> directPlans,
        DateOnly asOfDate,
        IReadOnlyDictionary<string, int[]>? activeMonthsByFeed = null,
        IReadOnlyDictionary<string, decimal>? stockKgByType = null,
        IReadOnlyDictionary<string, decimal>? dailyUseOverride = null)
    {
        var daily = dailyUseOverride ?? AugmentDailyUseWithKidDiet(
            BuildDailyUseMap(plans, allRecipes, mixFeedKeys, herd, customGroups, catalog, directPlans, asOfDate, activeMonthsByFeed),
            herd, [], allRecipes, mixFeedKeys);
        var nameByType = catalog.ToDictionary(f => f.FeedType, f => f.DisplayName, StringComparer.OrdinalIgnoreCase);
        stockKgByType ??= new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<FeedBuyingRowViewModel>();

        void AddRow(string key, string fallback, bool ownLand)
        {
            var d = daily.GetValueOrDefault(key);
            if (d <= 0) return;
            var grossMonth = d * 30;
            var stockOnHand = stockKgByType.GetValueOrDefault(key);
            var m = ownLand ? grossMonth : Math.Max(0, grossMonth - stockOnHand);
            if (!ownLand && m <= 0) return;
            rows.Add(new FeedBuyingRowViewModel
            {
                DisplayName = nameByType.GetValueOrDefault(key, fallback),
                KgPerDay = d,
                KgPerMonth = m,
                CostPerMonth = ownLand ? 0 : m * prices.GetValueOrDefault(key),
                PriceMissing = !ownLand && prices.GetValueOrDefault(key) <= 0,
                IsOwnLand = ownLand
            });
        }

        foreach (var k in mixFeedKeys)
            AddRow(k, k, false);
        foreach (var f in catalog.Where(x => FeedTypes.IsDirectUse(x.UseType)))
            AddRow(f.FeedType, f.DisplayName, false);
        AddRow(FeedTypes.FodderDry, "Dry fodder (toori / bhoosa)", false);
        AddRow(FeedTypes.MilkPowder, "Powder milk (kids)", false);
        AddRow(FeedTypes.Fodder, "Green fodder (chaara)", true);
        return rows;
    }

    public async Task<object> AddFeedingGroupAsync(AddFeedingGroupViewModel model, CancellationToken cancellationToken = default)
    {
        var name = (model.Name ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException("Enter a group name.");
        if (await _context.CustomFeedingGroups.AnyAsync(g => g.Name.ToLower() == name.ToLower(), cancellationToken))
            throw new InvalidOperationException("A feeding group called \"" + name + "\" already exists.");

        var recipeFrom = string.IsNullOrWhiteSpace(model.RecipeFrom) ? "milking" : model.RecipeFrom.Trim();
        var copyStatus = DisplayHelper.ParseStatusKey(recipeFrom);
        var src = await _context.FeedPlans.AsNoTracking().FirstOrDefaultAsync(p => p.StatusKey == copyStatus, cancellationToken);
        var group = new CustomFeedingGroup
        {
            Name = name,
            RecipeFrom = recipeFrom,
            MixKgPerDay = src?.MixKgPerDay ?? 0,
            FodderKgPerDay = src?.FodderKgPerDay ?? 0,
            FodderDryKgPerDay = src?.FodderDryKgPerDay ?? 0
        };
        _context.CustomFeedingGroups.Add(group);
        await _context.SaveChangesAsync(cancellationToken);
        return new { id = group.Id, key = FeedGroupKey(group.Id), name = group.Name };
    }

    public async Task<bool> DeleteFeedingGroupAsync(int id, CancellationToken cancellationToken = default)
    {
        var group = await _context.CustomFeedingGroups.FirstOrDefaultAsync(g => g.Id == id, cancellationToken);
        if (group is null) return false;
        var goats = await _context.Goats.Where(g => g.CustomFeedingGroupId == id).ToListAsync(cancellationToken);
        foreach (var g in goats)
            g.CustomFeedingGroupId = null;
        var directs = await LoadDirectPlansAsync(cancellationToken);
        directs.Remove(FeedGroupKey(id));
        await SaveDirectPlansAsync(directs, cancellationToken);
        _context.CustomFeedingGroups.Remove(group);
        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task UpdateFeedActiveMonthsAsync(UpdateFeedActiveMonthsViewModel model, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(model.FeedType))
            throw new InvalidOperationException("Choose a feed type.");
        var feedType = model.FeedType.Trim();
        var exists = await _context.FeedPrices.AnyAsync(p => p.FeedType == feedType, cancellationToken);
        if (!exists)
            throw new InvalidOperationException("Feed type not found.");

        var incoming = (model.Months ?? []).Where(m => m is >= 1 and <= 12).Distinct().ToArray();
        if (incoming.Length == 0)
            throw new InvalidOperationException("Choose at least one month.");
        var normalized = FeedSeasonHelper.NormalizeMonthsForSave(incoming);

        var settings = await LoadFeedSettingsDtoAsync(cancellationToken);
        if (normalized.Length == 0)
            settings.ActiveMonthsByFeed.Remove(feedType);
        else
            settings.ActiveMonthsByFeed[feedType] = normalized;
        await SaveFeedSettingsDtoAsync(settings, cancellationToken);
    }

    public async Task UpdateDirectPlanAsync(UpdateDirectPlanViewModel model, CancellationToken cancellationToken = default)
    {
        var directs = await LoadDirectPlansAsync(cancellationToken);
        if (!directs.TryGetValue(model.GroupKey, out var map))
        {
            map = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            directs[model.GroupKey] = map;
        }
        map[model.FeedType] = Math.Max(0, model.KgPerGoatPerDay);
        await SaveDirectPlansAsync(directs, cancellationToken);
    }

    public async Task<KidMilkDietViewModel> GetKidMilkDietAsync(CancellationToken cancellationToken = default)
    {
        await CatchUpKidMilkAsync(cancellationToken);
        var herd = await LoadHerdSnapshotAsync(cancellationToken);
        return await BuildKidMilkDietViewAsync(herd, cancellationToken);
    }

    public async Task<KidMilkDietViewModel> SaveKidMilkDietAsync(SaveKidMilkDietViewModel model, CancellationToken cancellationToken = default)
    {
        var state = await LoadKidMilkDietAsync(cancellationToken);
        state.Months = KidMilkDietHelper.Normalize(new KidMilkDietViewModel { Months = model.Months }).Months;
        if (string.IsNullOrWhiteSpace(state.AutoStartDate))
            state.AutoStartDate = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");
        await SaveKidMilkDietStateAsync(state, cancellationToken);
        await CatchUpKidMilkAsync(cancellationToken);
        var herd = await LoadHerdSnapshotAsync(cancellationToken);
        return await BuildKidMilkDietViewAsync(herd, cancellationToken);
    }

    private static string GenerateFeedKey(string name)
    {
        var k = new string(name.ToLowerInvariant()
            .Select(c => char.IsLetterOrDigit(c) ? c : '_')
            .ToArray());
        k = string.Join('_', k.Split('_', StringSplitOptions.RemoveEmptyEntries));
        return string.IsNullOrWhiteSpace(k) ? "feed" : k;
    }

    private sealed record HerdSnap(
        int Id, GoatStatus Status, DateOnly? WeanDate, YoungGoatClass YoungClass,
        int? CustomFeedingGroupId, DateOnly EventDate, DateOnly? DateOfBirth, GoatSource Source, KidMilkType KidMilkType);

    private async Task<List<HerdSnap>> LoadHerdSnapshotAsync(CancellationToken cancellationToken) =>
        await _context.Goats.AsNoTracking()
            .Where(g => !g.IsArchived)
            .Select(g => new HerdSnap(g.Id, g.Status, g.WeanDate, g.YoungClass, g.CustomFeedingGroupId, g.EventDate, g.DateOfBirth, g.Source, g.KidMilkType))
            .ToListAsync(cancellationToken);

    private static bool OnMilkDiet(HerdSnap g) => g.Status == GoatStatus.Kid && g.WeanDate is null;
    private static bool InCustomGroup(HerdSnap g) => g.CustomFeedingGroupId is > 0 && !OnMilkDiet(g);
    private static string FeedGroupKey(int id) => "fg:" + id;
    private static bool TryParseFeedGroupId(string? key, out int id)
    {
        id = 0;
        if (string.IsNullOrWhiteSpace(key)) return false;
        if (key.StartsWith("fg:", StringComparison.OrdinalIgnoreCase))
            return int.TryParse(key[3..], out id);
        return false;
    }

    private static int CountFeedPlan(IReadOnlyList<HerdSnap> herd, GoatStatus st)
    {
        return st switch
        {
            GoatStatus.Kid => herd.Count(g => !InCustomGroup(g) && g.Status == GoatStatus.Kid && g.WeanDate is not null && g.YoungClass != YoungGoatClass.Meat),
            GoatStatus.Meat => herd.Count(g => !InCustomGroup(g) && (g.Status == GoatStatus.Meat || (g.Status == GoatStatus.Kid && g.YoungClass == YoungGoatClass.Meat))),
            _ => herd.Count(g => !InCustomGroup(g) && g.Status == st)
        };
    }

    private static int CountCustomGroup(IReadOnlyList<HerdSnap> herd, int groupId) =>
        herd.Count(g => g.CustomFeedingGroupId == groupId && !OnMilkDiet(g));

    private static int FeedPlanHeadcount(IReadOnlyList<HerdSnap> herd, IReadOnlyList<CustomFeedingGroup> groups) =>
        StatusOrder.Sum(st => CountFeedPlan(herd, st)) + groups.Sum(g => CountCustomGroup(herd, g.Id));

    private static decimal DirectQty(string groupKey, string feedType, Dictionary<string, Dictionary<string, decimal>> plans)
    {
        if (!plans.TryGetValue(groupKey, out var map)) return 0;
        return map.GetValueOrDefault(feedType);
    }

    private static IReadOnlyDictionary<string, decimal> DirectKgFor(
        string groupKey, IReadOnlyList<FeedPrice> catalog, Dictionary<string, Dictionary<string, decimal>> plans,
        IReadOnlyDictionary<string, int[]>? activeMonths, DateOnly asOf) =>
        catalog.Where(f => FeedTypes.IsDirectUse(f.UseType))
            .ToDictionary(f => f.FeedType, f =>
            {
                var q = DirectQty(groupKey, f.FeedType, plans);
                return FeedSeasonHelper.IsActive(f.FeedType, asOf, activeMonths) ? q : 0;
            }, StringComparer.OrdinalIgnoreCase);

    private static decimal DirectCostPerGoat(
        string groupKey, IReadOnlyList<FeedPrice> catalog, IReadOnlyDictionary<string, decimal> prices,
        Dictionary<string, Dictionary<string, decimal>> plans,
        IReadOnlyDictionary<string, int[]>? activeMonths, DateOnly asOf) =>
        catalog.Where(f => FeedTypes.IsDirectUse(f.UseType))
            .Sum(f =>
            {
                var q = DirectQty(groupKey, f.FeedType, plans);
                if (!FeedSeasonHelper.IsActive(f.FeedType, asOf, activeMonths)) return 0;
                return q * prices.GetValueOrDefault(f.FeedType);
            });

    private async Task<Dictionary<string, Dictionary<string, decimal>>> LoadDirectPlansAsync(CancellationToken cancellationToken)
    {
        var setting = await _context.AppSettings.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == AppSettingKeys.FeedDirectPlans, cancellationToken);
        if (setting is null || string.IsNullOrWhiteSpace(setting.Value))
            return new Dictionary<string, Dictionary<string, decimal>>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var parsed = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, decimal>>>(setting.Value);
            return parsed is null
                ? new Dictionary<string, Dictionary<string, decimal>>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, Dictionary<string, decimal>>(parsed, StringComparer.OrdinalIgnoreCase);
        }
        catch { return new Dictionary<string, Dictionary<string, decimal>>(StringComparer.OrdinalIgnoreCase); }
    }

    private async Task SaveDirectPlansAsync(Dictionary<string, Dictionary<string, decimal>> plans, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(plans);
        var setting = await _context.AppSettings.FirstOrDefaultAsync(s => s.Key == AppSettingKeys.FeedDirectPlans, cancellationToken);
        if (setting is null)
            _context.AppSettings.Add(new AppSetting { Key = AppSettingKeys.FeedDirectPlans, Value = json });
        else
        {
            setting.Value = json;
            setting.UpdatedDate = DateTime.UtcNow;
        }
        await _context.SaveChangesAsync(cancellationToken);
    }

    private async Task EnsureMilkPowderAsync(CancellationToken cancellationToken)
    {
        if (await _context.FeedPrices.AnyAsync(p => p.FeedType == FeedTypes.MilkPowder, cancellationToken))
            return;
        _context.FeedPrices.Add(new FeedPrice
        {
            FeedType = FeedTypes.MilkPowder,
            DisplayName = "Powder milk (kids)",
            PricePerKg = 0,
            StockKg = 0,
            StockKgFull = 0,
            UseType = FeedTypes.UseRecipe
        });
        await _context.SaveChangesAsync(cancellationToken);
    }

    private async Task<List<FeedMoneyAccountViewModel>> LoadMoneyAccountsAsync(CancellationToken cancellationToken)
    {
        var accounts = await _context.MoneyAccounts.AsNoTracking().Where(a => a.IsActive).OrderBy(a => a.Name).ToListAsync(cancellationToken);
        var txs = await _context.LedgerTransactions.AsNoTracking().ToListAsync(cancellationToken);
        var map = accounts.ToDictionary(a => a.Id, a => a.OpeningBalance);
        foreach (var t in txs)
        {
            if (t.AccountId is null || !map.ContainsKey(t.AccountId.Value)) continue;
            map[t.AccountId.Value] += t.Kind switch
            {
                LedgerTransactionKind.Income or LedgerTransactionKind.InvoicePayment => t.Amount,
                LedgerTransactionKind.Expense or LedgerTransactionKind.PayablePayment => -t.Amount,
                LedgerTransactionKind.Transfer => t.Amount,
                _ => 0
            };
        }
        return accounts.Select(a => new FeedMoneyAccountViewModel
        {
            Id = a.Id,
            Name = a.Name,
            Kind = a.Kind.ToString(),
            Balance = map.GetValueOrDefault(a.Id)
        }).ToList();
    }

    private static FeedPurchaseViewModel MapPurchase(
        FeedPurchase p, IReadOnlyDictionary<string, string> nameMap, IReadOnlyDictionary<int, string> acctName) =>
        new()
        {
            Id = p.Id,
            Date = p.Date,
            FeedType = p.FeedType,
            FeedDisplayName = nameMap.GetValueOrDefault(p.FeedType, p.FeedType),
            Kg = p.Kg,
            RatePerKg = p.RatePerKg,
            Amount = p.Amount,
            Comment = p.Comment,
            UseAs = string.IsNullOrWhiteSpace(p.UseAs) ? FeedTypes.UseRecipe : p.UseAs,
            PaymentStatus = string.IsNullOrWhiteSpace(p.PaymentStatus) ? "paid" : p.PaymentStatus,
            PaidAmount = p.PaidAmount,
            AccountId = p.AccountId,
            AccountName = p.AccountId is > 0 && acctName.TryGetValue(p.AccountId.Value, out var n) ? n : ((p.PaidAmount > 0) ? "Account not recorded" : "—"),
            Supplier = p.Supplier,
            DueDate = p.DueDate,
            AllocationMonths = p.AllocationMonths <= 0 ? 1 : p.AllocationMonths
        };

    private async Task<FeedPurchaseViewModel> ToPurchaseVmAsync(FeedPurchase entity, CancellationToken cancellationToken)
    {
        var displayName = await _context.FeedPrices.AsNoTracking()
            .Where(p => p.FeedType == entity.FeedType)
            .Select(p => p.DisplayName)
            .FirstOrDefaultAsync(cancellationToken) ?? entity.FeedType;
        var acctName = entity.AccountId is > 0
            ? await _context.MoneyAccounts.AsNoTracking().Where(a => a.Id == entity.AccountId).Select(a => a.Name).FirstOrDefaultAsync(cancellationToken)
            : null;
        return MapPurchase(entity, new Dictionary<string, string> { [entity.FeedType] = displayName },
            entity.AccountId is > 0 && acctName is not null ? new Dictionary<int, string> { [entity.AccountId.Value] = acctName } : new Dictionary<int, string>());
    }

    private (decimal Amount, decimal Paid, string Status, string UseAs, int? AccountId, string? Supplier, int AllocMonths)
        MapPurchasePayment(CreateFeedPurchaseViewModel model)
    {
        if (model.Kg <= 0)
            throw new InvalidOperationException("Enter the kg bought.");
        if (model.RatePerKg <= 0)
            throw new InvalidOperationException("Enter the price per kg — a purchase cannot be Rs 0.");
        var amount = Math.Round(model.Kg * model.RatePerKg);
        var status = (model.PaymentStatus ?? "paid").Trim().ToLowerInvariant();
        if (status is not "paid" and not "partial" and not "credit") status = "paid";
        var paid = status == "paid" ? amount : status == "credit" ? 0 : Math.Clamp(model.PaidAmount, 0, amount);
        if (paid >= amount) status = "paid";
        else if (paid > 0) status = "partial";
        else status = "credit";
        if (paid > 0 && model.AccountId is not > 0)
            throw new InvalidOperationException("Select Paid from: Cash in Hand or a Bank account.");
        var useAs = FeedTypes.IsDirectUse(model.UseAs) ? FeedTypes.UseDirect : FeedTypes.UseRecipe;
        var supplier = string.IsNullOrWhiteSpace(model.Supplier) ? "Feed supplier" : model.Supplier.Trim();
        var alloc = Math.Clamp(model.AllocationMonths <= 0 ? 1 : model.AllocationMonths, 1, 12);
        return (amount, paid, status, useAs, paid > 0 ? model.AccountId : null, supplier, alloc);
    }

    private async Task ApplyFeedUseTypeAsync(string feedType, string useAs, CancellationToken cancellationToken)
    {
        if (FeedTypes.IsGreenFodder(feedType) || FeedTypes.IsMilkPowder(feedType) ||
            string.Equals(feedType, FeedTypes.FodderDry, StringComparison.OrdinalIgnoreCase))
            return;
        var price = await _context.FeedPrices.FirstOrDefaultAsync(p => p.FeedType == feedType, cancellationToken);
        if (price is null) return;
        var want = FeedTypes.IsDirectUse(useAs) ? FeedTypes.UseDirect : FeedTypes.UseRecipe;
        if (string.Equals(price.UseType, want, StringComparison.OrdinalIgnoreCase)) return;
        price.UseType = want;
        price.UpdatedDate = DateTime.UtcNow;
        if (want == FeedTypes.UseDirect)
        {
            var recipes = await GetAllMixRecipesAsync(cancellationToken);
            foreach (var recipe in recipes.Values)
                recipe.Remove(feedType);
            await SaveAllMixRecipesAsync(recipes, cancellationToken);
        }
        else
        {
            var recipes = await GetAllMixRecipesAsync(cancellationToken);
            foreach (var recipe in recipes.Values)
                if (!recipe.ContainsKey(feedType)) recipe[feedType] = 0;
            await SaveAllMixRecipesAsync(recipes, cancellationToken);
        }
    }

    private async Task RefreshPurchaseRateAsync(string feedType, CancellationToken cancellationToken)
    {
        var rows = await _context.FeedPurchases.AsNoTracking().Where(p => p.FeedType == feedType).ToListAsync(cancellationToken);
        var kg = rows.Sum(p => p.Kg);
        var amt = rows.Sum(p => p.Amount);
        if (kg <= 0) return;
        var price = await _context.FeedPrices.FirstOrDefaultAsync(p => p.FeedType == feedType, cancellationToken);
        if (price is null) return;
        price.PricePerKg = Math.Round(amt / kg, 2);
        price.UpdatedDate = DateTime.UtcNow;
    }

    private static string? FodderItemIdFromReference(string reference)
    {
        if (!reference.StartsWith("fodder_pool:", StringComparison.OrdinalIgnoreCase)) return null;
        var rest = reference["fodder_pool:".Length..];
        var split = rest.IndexOf(':');
        return split < 0 ? rest : rest[..split];
    }

    private async Task SyncFodderPoolFinanceAsync(FodderPoolDto dto, CancellationToken cancellationToken)
    {
        const string feedNote = "from Feed › Green fodder cost";

        var activeIds = dto.Items.Select(i => i.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var orphanTxs = await _context.LedgerTransactions
            .Where(t => t.Reference != null && t.Reference.StartsWith("fodder_pool:"))
            .ToListAsync(cancellationToken);
        foreach (var t in orphanTxs)
        {
            var id = FodderItemIdFromReference(t.Reference!);
            if (id is null || !activeIds.Contains(id))
                _context.LedgerTransactions.Remove(t);
        }

        var orphanExpenses = await _context.Expenses
            .Where(e => e.Comment != null && e.Comment.StartsWith("fodder_pool:"))
            .ToListAsync(cancellationToken);
        foreach (var e in orphanExpenses)
        {
            var id = FodderItemIdFromReference(e.Comment!);
            if (id is null || !activeIds.Contains(id))
                _context.Expenses.Remove(e);
        }

        foreach (var item in dto.Items)
        {
            var cashRef = "fodder_pool:" + item.Id;
            var txs = await _context.LedgerTransactions
                .Where(t => t.Reference != null && (t.Reference == cashRef || t.Reference.StartsWith(cashRef + ":pl:", StringComparison.Ordinal)))
                .ToListAsync(cancellationToken);
            _context.LedgerTransactions.RemoveRange(txs);
            var spread = await _context.Expenses
                .Where(e => e.Comment != null && e.Comment.StartsWith(cashRef + ":pl:", StringComparison.Ordinal))
                .ToListAsync(cancellationToken);
            _context.Expenses.RemoveRange(spread);

            var cashTotal = item.Amount > 0 ? item.Amount : item.PaidAmount;
            item.PaidAmount = cashTotal;

            if (cashTotal <= 0 || !item.PaidDate.HasValue || item.AccountId is not > 0)
                continue;

            var account = await _context.MoneyAccounts.FirstOrDefaultAsync(a => a.Id == item.AccountId && a.IsActive, cancellationToken)
                ?? throw new InvalidOperationException($"{item.Label}: the Paid from account was not found. Choose Cash or Bank again.");

            var months = FodderPoolHelper.EffectiveMonths(item.AllocateMonths);
            var parts = FodderPoolHelper.SpreadOverMonths(cashTotal, months);

            _context.LedgerTransactions.Add(new LedgerTransaction
            {
                Date = item.PaidDate.Value,
                Kind = LedgerTransactionKind.Expense,
                AccountId = account.Id,
                Amount = cashTotal,
                Category = "Green fodder",
                Reference = cashRef,
                Notes = $"Fodder land · {item.Label} · {feedNote}"
            });
            account.OpeningBalanceLocked = true;

            var spreadType = string.Equals(item.Id, "rent", StringComparison.OrdinalIgnoreCase)
                ? "Land rent"
                : "Green fodder";
            for (var i = 0; i < months; i++)
            {
                _context.Expenses.Add(new Expense
                {
                    Type = spreadType,
                    Amount = parts[i],
                    Date = item.PaidDate.Value.AddMonths(i),
                    Comment = $"{cashRef}:pl:{i} · {item.Label} · {feedNote}",
                    SourceType = FinanceSourceTypes.FodderPl
                });
            }
        }

        await SyncFodderRentRecurringAsync(dto, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Keep Finance › Fixed costs in step with Feed › Land rent (display + accrual when not paid via fodder pool).</summary>
    private async Task SyncFodderRentRecurringAsync(FodderPoolDto dto, CancellationToken cancellationToken)
    {
        var rent = dto.Items.FirstOrDefault(i => string.Equals(i.Id, "rent", StringComparison.OrdinalIgnoreCase));
        if (rent is null || rent.Amount <= 0) return;

        const string name = "Land rent (cultivated land)";
        var row = await _context.RecurringCosts
            .FirstOrDefaultAsync(r => r.Name == name || r.Name == "Land rent", cancellationToken);
        if (row is null)
        {
            row = new RecurringCost { Name = name, CreatedDate = DateTime.UtcNow };
            _context.RecurringCosts.Add(row);
        }

        row.Amount = rent.Amount;
        row.Period = RecurringCostPeriod.Year;
        row.UpdatedDate = DateTime.UtcNow;
    }

    private async Task ReversePurchaseMoneyAsync(int purchaseId, CancellationToken cancellationToken)
    {
        var key = "feed_purchase:" + purchaseId;
        var txs = await _context.LedgerTransactions.Where(t => t.Reference == key).ToListAsync(cancellationToken);
        _context.LedgerTransactions.RemoveRange(txs);
        var spread = await _context.Expenses
            .Where(e => e.Comment != null && e.Comment.StartsWith(key + ":pl:", StringComparison.Ordinal))
            .ToListAsync(cancellationToken);
        _context.Expenses.RemoveRange(spread);
    }

    /// <summary>
    /// Keeps the one SupplierPayable for a credit feed purchase in step with the purchase.
    /// Payments made later from Finance › Payables stay on the bill (they have their own ledger rows).
    /// </summary>
    private async Task SyncPurchasePayableAsync(FeedPurchase entity, bool deleted, CancellationToken cancellationToken)
    {
        var sid = entity.Id.ToString();
        var bills = await _context.SupplierPayables
            .Where(p => p.SourceType == FeedPurchasePayableSource && p.SourceId == sid)
            .OrderBy(p => p.Id)
            .ToListAsync(cancellationToken);
        var bill = bills.FirstOrDefault();
        if (bills.Count > 1) _context.SupplierPayables.RemoveRange(bills.Skip(1));

        decimal laterPaid = 0;
        if (bill is not null)
        {
            var billRef = $"payable:{bill.Id}";
            laterPaid = await _context.LedgerTransactions
                .Where(t => t.Reference == billRef && t.Kind == LedgerTransactionKind.PayablePayment)
                .SumAsync(t => (decimal?)t.Amount, cancellationToken) ?? 0;
        }

        if (deleted || entity.PaidAmount + laterPaid >= entity.Amount - 0.005m && laterPaid <= 0)
        {
            if (bill is null) return;
            if (laterPaid > 0)
            {
                bill.Status = PayableStatus.Void;
                bill.UpdatedDate = DateTime.UtcNow;
            }
            else
                _context.SupplierPayables.Remove(bill);
            return;
        }

        if (bill is null)
        {
            bill = new SupplierPayable { SourceType = FeedPurchasePayableSource, SourceId = sid, CreatedDate = DateTime.UtcNow };
            _context.SupplierPayables.Add(bill);
        }
        bill.SupplierName = entity.Supplier ?? "Feed supplier";
        bill.Date = entity.Date;
        bill.DueDate = entity.DueDate;
        bill.Description = $"Feed purchase · {entity.FeedType} · {entity.Kg:0.##} kg";
        bill.Amount = entity.Amount;
        bill.PaidAmount = Math.Min(entity.Amount, entity.PaidAmount + laterPaid);
        bill.Status = bill.PaidAmount >= bill.Amount - 0.005m ? PayableStatus.Paid
            : bill.PaidAmount > 0 ? PayableStatus.Partial : PayableStatus.Open;
        bill.UpdatedDate = DateTime.UtcNow;
    }

    private const string FeedPurchasePayableSource = "feed_purchase";

    private async Task SyncFeedPurchasePlExpensesAsync(FeedPurchase entity, CancellationToken cancellationToken)
    {
        var prefix = $"feed_purchase:{entity.Id}:pl:";
        var existing = await _context.Expenses
            .Where(e => e.Comment != null && e.Comment.StartsWith(prefix, StringComparison.Ordinal))
            .ToListAsync(cancellationToken);
        _context.Expenses.RemoveRange(existing);

        if (entity.Amount <= 0) return;

        var months = Math.Clamp(entity.AllocationMonths <= 0 ? 1 : entity.AllocationMonths, 1, 12);
        var parts = FodderPoolHelper.SpreadOverMonths(entity.Amount, months);
        var name = await _context.FeedPrices.AsNoTracking()
            .Where(p => p.FeedType == entity.FeedType)
            .Select(p => p.DisplayName)
            .FirstOrDefaultAsync(cancellationToken) ?? entity.FeedType;
        const string feedNote = "from Feed › Purchases";

        for (var i = 0; i < months; i++)
        {
            _context.Expenses.Add(new Expense
            {
                Type = "Feed",
                Amount = parts[i],
                Date = entity.Date.AddMonths(i),
                Comment = $"{prefix}{i} · {name} · {feedNote}",
                SourceType = FinanceSourceTypes.FeedPurchasePl,
                SourceId = entity.Id
            });
        }
    }

    private async Task PostPurchaseMoneyAsync(FeedPurchase entity, CancellationToken cancellationToken)
    {
        if (entity.PaidAmount > 0 && entity.AccountId is > 0)
        {
            var acct = await _context.MoneyAccounts.FirstOrDefaultAsync(a => a.Id == entity.AccountId && a.IsActive, cancellationToken)
                ?? throw new InvalidOperationException("That payment account was not found. Set up accounts under Finance → Bank & Cash.");
            _context.LedgerTransactions.Add(new LedgerTransaction
            {
                Date = entity.Date,
                Kind = LedgerTransactionKind.Expense,
                AccountId = acct.Id,
                Amount = entity.PaidAmount,
                Category = "Feed purchase",
                Reference = "feed_purchase:" + entity.Id,
                Notes = $"Feed purchase · {entity.FeedType} · {entity.Supplier}"
            });
            acct.OpeningBalanceLocked = true;
        }
        await SyncPurchasePayableAsync(entity, deleted: false, cancellationToken);
    }

    private async Task<KidMilkDietViewModel> LoadKidMilkDietAsync(CancellationToken cancellationToken)
    {
        var setting = await _context.AppSettings.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == AppSettingKeys.KidMilkDiet, cancellationToken);
        if (setting is null || string.IsNullOrWhiteSpace(setting.Value))
            return KidMilkDietHelper.Default();
        try
        {
            return KidMilkDietHelper.Normalize(JsonSerializer.Deserialize<KidMilkDietViewModel>(setting.Value));
        }
        catch { return KidMilkDietHelper.Default(); }
    }

    private async Task SaveKidMilkDietStateAsync(KidMilkDietViewModel state, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(state);
        var setting = await _context.AppSettings.FirstOrDefaultAsync(s => s.Key == AppSettingKeys.KidMilkDiet, cancellationToken);
        if (setting is null)
            _context.AppSettings.Add(new AppSetting { Key = AppSettingKeys.KidMilkDiet, Value = json });
        else
        {
            setting.Value = json;
            setting.UpdatedDate = DateTime.UtcNow;
        }
        await _context.SaveChangesAsync(cancellationToken);
    }

    private async Task<KidMilkDietViewModel> BuildKidMilkDietViewAsync(IReadOnlyList<HerdSnap> herd, CancellationToken cancellationToken)
    {
        var state = await LoadKidMilkDietAsync(cancellationToken);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var kids = herd.Where(OnMilkDiet).ToList();
        var months = state.Months.ToList();
        var counts = new[] { 0, 0, 0 };
        decimal powder = 0, mother = 0, mix = 0, green = 0, dry = 0;
        var started = KidMilkDietHelper.IsStarted(state);
        foreach (var g in kids)
        {
            var age = AgeDaysOn(g, today);
            var i = KidMilkDietHelper.BandForAge(age);
            counts[i]++;
            if (!started) continue;
            var m = months[i];
            var (powderG, motherMl) = KidMilkDietHelper.KidDailyMilk(m, g.KidMilkType, age);
            powder += powderG / 1000m;
            mother += motherMl / 1000m;
            mix += m.MixG / 1000m;
            green += m.GreenG / 1000m;
            dry += m.DryG / 1000m;
        }
        var powderStock = await _context.FeedPrices.AsNoTracking()
            .Where(p => p.FeedType == FeedTypes.MilkPowder)
            .Select(p => p.StockKg)
            .FirstOrDefaultAsync(cancellationToken);
        var starter = await GetMixRecipeForStatusAsync(FeedTypes.KidStarter, cancellationToken);
        return new KidMilkDietViewModel
        {
            Months = months,
            Logs = state.Logs.Take(15).ToList(),
            AutoStartDate = state.AutoStartDate,
            LastAutoDate = state.LastAutoDate,
            NotStarted = !started,
            UnweanedKids = kids.Count,
            PowderTodayKg = powder,
            MotherTodayL = mother,
            MixTodayKg = mix,
            GreenTodayKg = green,
            DryTodayKg = dry,
            PowderStockKg = powderStock,
            Counts = counts,
            StarterRecipe = starter
        };
    }

    private static int AgeDaysOn(HerdSnap g, DateOnly date)
    {
        var goat = new Goat { Source = g.Source, EventDate = g.EventDate, DateOfBirth = g.DateOfBirth };
        var born = BreedingRules.BirthDate(goat) ?? g.EventDate;
        return Math.Max(0, date.DayNumber - born.DayNumber);
    }

    private async Task CatchUpKidMilkAsync(CancellationToken cancellationToken)
    {
        var state = await LoadKidMilkDietAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(state.AutoStartDate) || !DateOnly.TryParse(state.AutoStartDate, out var start))
            return;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var last = DateOnly.TryParse(state.LastAutoDate, out var lastDate) ? lastDate : start.AddDays(-1);
        if (last >= today) return;

        var months = state.Months.ToList();
        var logs = state.Logs.ToList();
        var herdAll = await _context.Goats.AsNoTracking()
            .Where(g => g.Status == GoatStatus.Kid || g.WeanDate != null)
            .ToListAsync(cancellationToken);
        var recipes = await GetAllMixRecipesAsync(cancellationToken);
        var catalog = await GetFeedCatalogAsync(cancellationToken);
        var mixKeys = MixRecipeHelper.MixFeedKeys(catalog.Where(f => !FeedTypes.IsDirectUse(f.UseType)).Select(f => f.FeedType)).ToList();
        var starter = recipes.GetValueOrDefault(FeedTypes.KidStarter) ?? new Dictionary<string, decimal>(MixRecipeHelper.DefaultKidStarterRecipe);
        var starterTotal = MixRecipeHelper.MixTotalKg(starter, mixKeys);

        var day = last.AddDays(1);
        var applied = 0;
        while (day <= today && applied < 370)
        {
            var dateStr = day.ToString("yyyy-MM-dd");
            if (logs.Any(l => l.Date == dateStr && l.AutoDaily))
            {
                state.LastAutoDate = dateStr;
                day = day.AddDays(1);
                applied++;
                continue;
            }

            var counts = new[] { 0, 0, 0 };
            decimal powder = 0, mother = 0, mix = 0, green = 0, dry = 0;
            int kids = 0;
            foreach (var g in herdAll)
            {
                if (!EligibleKidOn(g, day)) continue;
                var goatSnap = new HerdSnap(g.Id, g.Status, g.WeanDate, g.YoungClass, g.CustomFeedingGroupId, g.EventDate, g.DateOfBirth, g.Source, g.KidMilkType);
                var age = AgeDaysOn(goatSnap, day);
                var i = KidMilkDietHelper.BandForAge(age);
                var m = months[i];
                var (powderG, motherMl) = KidMilkDietHelper.KidDailyMilk(m, g.KidMilkType, age);
                kids++;
                counts[i]++;
                powder += powderG / 1000m;
                mother += motherMl / 1000m;
                mix += m.MixG / 1000m;
                green += m.GreenG / 1000m;
                dry += m.DryG / 1000m;
            }

            logs.Insert(0, new KidMilkLogViewModel
            {
                Date = dateStr, Kids = kids, Powder = powder, Mother = mother, Mix = mix, Green = green, Dry = dry,
                Counts = counts, AutoDaily = true
            });

            if (powder > 0)
                await RecordKidUsageAsync(day, FeedTypes.MilkPowder, powder, cancellationToken);
            if (dry > 0)
                await RecordKidUsageAsync(day, FeedTypes.FodderDry, dry, cancellationToken);
            if (mix > 0 && starterTotal > 0)
            {
                foreach (var k in mixKeys)
                {
                    var part = mix * (starter.GetValueOrDefault(k) / starterTotal);
                    if (part > 0) await RecordKidUsageAsync(day, k, part, cancellationToken);
                }
            }

            state.LastAutoDate = dateStr;
            day = day.AddDays(1);
            applied++;
        }

        state.Logs = logs.Take(90).ToList();
        await SaveKidMilkDietStateAsync(state, cancellationToken);
    }

    private static bool EligibleKidOn(Goat g, DateOnly date)
    {
        if (g.IsArchived && g.ArchivedDate is { } ad && ad <= date) return false;
        if (g.WeanDate is { } w && w <= date) return false;
        var born = BreedingRules.BirthDate(g) ?? g.EventDate;
        if (born > date) return false;
        return g.Status == GoatStatus.Kid || g.WeanDate is null;
    }

    private async Task RecordKidUsageAsync(DateOnly date, string feedType, decimal kg, CancellationToken cancellationToken)
    {
        var needKg = Math.Round(kg, 3);
        var price = _context.FeedPrices.Local.FirstOrDefault(p => p.FeedType == feedType)
            ?? await _context.FeedPrices.FirstOrDefaultAsync(p => p.FeedType == feedType, cancellationToken);
        var takeKg = Math.Min(needKg, Math.Max(0, price?.StockKg ?? 0));
        _context.FeedUsageRecords.Add(new FeedUsageRecord
        {
            Date = date,
            FeedType = feedType,
            Kg = takeKg,
            ShortfallKg = needKg - takeKg,
            IsAutomatic = true
        });
        await AdjustFeedStockAsync(feedType, -takeKg, cancellationToken: cancellationToken);
        if (needKg > takeKg)
        {
            await FarmAlertStore.RaiseAsync(_context, new FarmAlert
            {
                Key = ShortageAlertKey(feedType),
                Severity = "critical",
                Message = $"{price?.DisplayName ?? feedType}: short {needKg - takeKg:0.#} kg today – not in store",
                Href = "/Feed?tab=purchases"
            }, cancellationToken);
        }
    }
}



