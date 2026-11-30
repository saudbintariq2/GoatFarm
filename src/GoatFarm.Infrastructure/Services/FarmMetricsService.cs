using System.Text.Json;
using GoatFarm.Application.Common;
using GoatFarm.Application.Interfaces;
using GoatFarm.Application.ViewModels.Breeding;
using GoatFarm.Domain.Constants;
using GoatFarm.Domain.Entities;
using GoatFarm.Domain.Enums;
using GoatFarm.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoatFarm.Infrastructure.Services;

public class FarmMetricsService : IFarmMetricsService
{
    private readonly GoatFarmDbContext _db;
    private readonly IGoatService _goats;
    private readonly IServiceProvider _services;

    public FarmMetricsService(GoatFarmDbContext db, IGoatService goats, IServiceProvider services)
    {
        _db = db;
        _goats = goats;
        _services = services;
    }

    public async Task<IReadOnlyDictionary<int, DoeStageResult>> DoeStagesAsync(
        DateOnly? today = null,
        IReadOnlyCollection<int>? onlyDoeIds = null,
        CancellationToken cancellationToken = default)
    {
        var day = today ?? DateOnly.FromDateTime(DateTime.Today);
        var query = _db.Goats.AsNoTracking()
            .Include(g => g.HeatEvents)
            .Where(g => !g.IsArchived && g.Gender == GoatGender.Female && g.Status != GoatStatus.Kid);
        if (onlyDoeIds is { Count: > 0 })
            query = query.Where(g => onlyDoeIds.Contains(g.Id));
        var does = await query.ToListAsync(cancellationToken);
        return await DoeStagesForGoatsAsync(does, day, cancellationToken);
    }

    public Task<IReadOnlyDictionary<int, DoeStageResult>> DoeStagesForGoatsAsync(
        IReadOnlyList<Goat> does,
        DateOnly? today = null,
        CancellationToken cancellationToken = default)
    {
        var day = today ?? DateOnly.FromDateTime(DateTime.Today);
        return ResolveDoeStagesAsync(does, day, cancellationToken);
    }

    private async Task<IReadOnlyDictionary<int, DoeStageResult>> ResolveDoeStagesAsync(
        IReadOnlyList<Goat> does,
        DateOnly day,
        CancellationToken cancellationToken)
    {
        if (does.Count == 0)
            return new Dictionary<int, DoeStageResult>();

        var ids = does.Select(d => d.Id).ToList();

        var crosses = await _db.BreedingEvents.AsNoTracking()
            .Where(b => ids.Contains(b.DoeId) && b.Outcome != BreedingOutcome.Cancelled)
            .GroupBy(b => b.DoeId)
            .Select(g => g.OrderByDescending(x => x.MatedDate).ThenByDescending(x => x.Id).First())
            .ToDictionaryAsync(x => x.DoeId, cancellationToken);

        var kiddings = await _db.KiddingRecords.AsNoTracking()
            .Where(k => ids.Contains(k.DoeId))
            .GroupBy(k => k.DoeId)
            .Select(g => g.OrderByDescending(x => x.KiddingDate).ThenByDescending(x => x.Id).First())
            .ToDictionaryAsync(x => x.DoeId, cancellationToken);

        var rescanDue = await _db.FarmTasks.AsNoTracking()
            .Where(t => t.Status == FarmTaskStatus.ToDo && t.Title.StartsWith("Rescan") && t.GoatId != null)
            .Where(t => ids.Contains(t.GoatId!.Value))
            .GroupBy(t => t.GoatId!.Value)
            .Select(g => new { GoatId = g.Key, Due = g.Min(x => x.DueDate) })
            .ToDictionaryAsync(x => x.GoatId, x => x.Due ?? day, cancellationToken);

        var goatsById = does.ToDictionary(d => d.Id);
        var groups = await LoadBreedingGroupsAsync(cancellationToken);
        var buckIn = BreedingGroupHelper.DoesWithBuckIn(groups, goatsById, day);

        var kiddingsHere = await _db.KiddingRecords.AsNoTracking()
            .Where(k => ids.Contains(k.DoeId))
            .GroupBy(k => k.DoeId)
            .Select(g => new { DoeId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.DoeId, x => x.Count, cancellationToken);

        var seasonCross = await NextSeasonCrossByBatchAsync(day, cancellationToken);

        return does.ToDictionary(
            d => d.Id,
            d => DoeStageResolver.Resolve(
                d,
                crosses.GetValueOrDefault(d.Id),
                kiddings.GetValueOrDefault(d.Id),
                day,
                buckIn,
                rescanDue.TryGetValue(d.Id, out var due) ? due : (DateOnly?)null,
                kiddingsHere.GetValueOrDefault(d.Id),
                NextSeasonCross(seasonCross, d.BirthBatchName)));
    }

    private static DateOnly? NextSeasonCross(
        (Dictionary<string, DateOnly> ByBatch, DateOnly? Earliest) season, string? birthBatchName) =>
        !string.IsNullOrWhiteSpace(birthBatchName) && season.ByBatch.TryGetValue(birthBatchName, out var own)
            ? own
            : season.Earliest;

    /// <summary>Start of each season batch's next crossing window that has not ended yet.</summary>
    private async Task<(Dictionary<string, DateOnly> ByBatch, DateOnly? Earliest)> NextSeasonCrossByBatchAsync(
        DateOnly day, CancellationToken cancellationToken)
    {
        var byBatch = new Dictionary<string, DateOnly>(StringComparer.OrdinalIgnoreCase);
        var row = await _db.AppSettings.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == AppSettingKeys.BreedingSeason, cancellationToken);
        if (row?.Value is null) return (byBatch, null);
        BreedingSeasonSettings? season;
        try { season = JsonSerializer.Deserialize<BreedingSeasonSettings>(row.Value); }
        catch (JsonException) { return (byBatch, null); }
        if (season is null || season.Batches.Count == 0) return (byBatch, null);

        foreach (var batch in season.Batches)
        {
            var plan = BreedingSeasonHelper.SeasonPlan(batch, season, day);
            if (plan.CrossTo < day) continue;
            var start = plan.CrossFrom < day ? day : plan.CrossFrom;
            if (!string.IsNullOrWhiteSpace(batch.Name))
                byBatch[batch.Name] = start;
        }
        return (byBatch, byBatch.Count == 0 ? null : byBatch.Values.Min());
    }

    public async Task<IReadOnlyDictionary<FarmDoeStage, int>> DoeStageCountsAsync(
        DateOnly? today = null,
        CancellationToken cancellationToken = default)
    {
        var stages = await DoeStagesAsync(today, cancellationToken: cancellationToken);
        return stages.Values
            .GroupBy(v => v.Stage)
            .ToDictionary(g => g.Key, g => g.Count());
    }

    public async Task<Dictionary<string, int>> DoeFlowKeyCountsAsync(
        DateOnly? today = null,
        CancellationToken cancellationToken = default)
    {
        var stages = await DoeStagesAsync(today, cancellationToken: cancellationToken);
        var counts = BreedingDoeFlowHelper.Steps.ToDictionary(s => s.Key, _ => 0);
        foreach (var r in stages.Values)
        {
            if (counts.ContainsKey(r.StatusKey))
                counts[r.StatusKey]++;
        }
        return counts;
    }

    public async Task<BreedingStageCountSummary> BreedingStageSummaryAsync(
        DateOnly? today = null,
        CancellationToken cancellationToken = default)
    {
        var counts = await DoeStageCountsAsync(today, cancellationToken);
        return DoeStageResolver.SummarizeCounts(counts);
    }

    public async Task<decimal> MilkLitresAsync(DateOnly from, DateOnly toInclusive, CancellationToken cancellationToken = default)
    {
        var legacy = await _db.MilkProductions.AsNoTracking()
            .Where(m => m.Date >= from && m.Date <= toInclusive)
            .SumAsync(m => m.Liters, cancellationToken);
        var sessions = await _db.MilkingSessions.AsNoTracking()
            .Where(s => s.Date >= from && s.Date <= toInclusive)
            .Select(s => Math.Max(0, s.Liters - s.RejectedLiters))
            .SumAsync(cancellationToken);
        return legacy + sessions;
    }

    public async Task<IReadOnlyDictionary<DateOnly, decimal>> MilkByDayAsync(
        DateOnly from,
        DateOnly toInclusive,
        CancellationToken cancellationToken = default)
    {
        var byDay = new Dictionary<DateOnly, decimal>();
        var legacyRows = await _db.MilkProductions.AsNoTracking()
            .Where(m => m.Date >= from && m.Date <= toInclusive)
            .GroupBy(m => m.Date)
            .Select(g => new { Day = g.Key, Liters = g.Sum(x => x.Liters) })
            .ToListAsync(cancellationToken);
        foreach (var row in legacyRows)
            byDay[row.Day] = row.Liters;

        var sessionRows = await _db.MilkingSessions.AsNoTracking()
            .Where(s => s.Date >= from && s.Date <= toInclusive)
            .GroupBy(s => s.Date)
            .Select(g => new { Day = g.Key, Liters = g.Sum(x => Math.Max(0, x.Liters - x.RejectedLiters)) })
            .ToListAsync(cancellationToken);
        foreach (var row in sessionRows)
            byDay[row.Day] = byDay.GetValueOrDefault(row.Day) + row.Liters;

        return byDay;
    }

    public async Task<decimal> IncomeAsync(DateOnly from, DateOnly toInclusive, CancellationToken cancellationToken = default)
    {
        var finance = _services.GetRequiredService<IFinanceService>();
        var stmt = await finance.GetStatementAsync(from, toInclusive, cancellationToken);
        return stmt.Income;
    }

    public async Task<decimal> ExpenseAsync(DateOnly from, DateOnly toInclusive, CancellationToken cancellationToken = default)
    {
        var finance = _services.GetRequiredService<IFinanceService>();
        var stmt = await finance.GetStatementAsync(from, toInclusive, cancellationToken);
        return stmt.Expense;
    }

    public Task<(decimal PerDay, int GoatCount)> FeedCostPerDayAsync(CancellationToken cancellationToken = default)
    {
        var feed = _services.GetRequiredService<IFeedService>();
        var perDay = feed.CalculateFarmFeedDaily();
        var goats = _goats.GetLiveStatusCounts().Values.Sum();
        return Task.FromResult((perDay, goats));
    }

    public async Task<FeedCostPerLitreResult> FeedCostPerLitreAsync(
        DateOnly monthStart,
        int? productId = null,
        CancellationToken cancellationToken = default)
    {
        var landed = await TryMilkLandedCostAsync(productId, cancellationToken);
        if (landed is > 0)
            return new FeedCostPerLitreResult(Math.Round(landed.Value, 1), IsEstimate: false);

        var today = DateOnly.FromDateTime(DateTime.Today);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        var to = today < monthEnd ? today : monthEnd;
        var byDay = await MilkByDayAsync(monthStart, to, cancellationToken);
        var litres = byDay.Values.Sum();
        if (litres <= 0)
            return new FeedCostPerLitreResult(null, IsEstimate: true);

        var feed = _services.GetRequiredService<IFeedService>();
        var perDay = feed.CalculateMilkingGroupFeedDaily();
        if (perDay <= 0)
            return new FeedCostPerLitreResult(null, IsEstimate: true);

        var calendarDays = to.DayNumber - monthStart.DayNumber + 1;
        var milkingDays = byDay.Count(kv => kv.Value > 0);
        var isEstimate = milkingDays < 7;
        return new FeedCostPerLitreResult(Math.Round(perDay * calendarDays / litres, 1), isEstimate);
    }

    private async Task<decimal?> TryMilkLandedCostAsync(int? productId, CancellationToken cancellationToken)
    {
        async Task<decimal?> LandedForProduct(int id)
        {
            var row = await _db.ProductPricingProfiles.AsNoTracking()
                .FirstOrDefaultAsync(p => p.ProductId == id, cancellationToken);
            if (row is null) return null;
            var landed = row.BaseCost + row.PackagingCost + row.TransportCost + row.StorageCost + row.OtherCost;
            return landed > 0 ? landed : null;
        }

        if (productId is > 0)
        {
            var forProduct = await LandedForProduct(productId.Value);
            if (forProduct.HasValue) return forProduct;
        }

        var milkSkus = await _db.ProductCatalogItems.AsNoTracking()
            .Where(c => c.Sku == "MILK-RAW" || c.Sku == "milk-raw")
            .Select(c => c.Id)
            .ToListAsync(cancellationToken);
        foreach (var id in milkSkus)
        {
            var raw = await LandedForProduct(id);
            if (raw.HasValue) return raw;
        }

        return null;
    }

    public async Task<(int Scanned, int Pregnant, int Waiting, decimal? Rate)> PregnancyRateAsync(
        int? buckId = null,
        string? birthBatchName = null,
        CancellationToken cancellationToken = default)
    {
        var q = _db.BreedingEvents.AsNoTracking().AsQueryable();
        if (buckId.HasValue)
            q = q.Where(b => b.BuckId == buckId.Value);
        if (!string.IsNullOrWhiteSpace(birthBatchName))
        {
            var batchDoes = await _db.Goats.AsNoTracking()
                .Where(g => g.BirthBatchName == birthBatchName)
                .Select(g => g.Id)
                .ToListAsync(cancellationToken);
            q = q.Where(b => batchDoes.Contains(b.DoeId));
        }

        var r = PregnancyRateCalculator.Compute(await q.ToListAsync(cancellationToken));
        return (r.Scanned, r.Pregnant, r.Waiting, r.Rate);
    }

    public async Task<IReadOnlyDictionary<string, BuckSireDoeCounts>> BuckSireCountsByTagAsync(
        DateOnly? today = null,
        CancellationToken cancellationToken = default)
    {
        var day = today ?? DateOnly.FromDateTime(DateTime.Today);
        var does = await _db.Goats.AsNoTracking()
            .Where(g => !g.IsArchived && g.Gender == GoatGender.Female && g.Status != GoatStatus.Kid)
            .ToListAsync(cancellationToken);
        if (does.Count == 0)
            return new Dictionary<string, BuckSireDoeCounts>(StringComparer.OrdinalIgnoreCase);

        var stages = await DoeStagesForGoatsAsync(does, day, cancellationToken);
        var ids = does.Select(d => d.Id).ToList();
        var crosses = await _db.BreedingEvents.AsNoTracking()
            .Where(b => ids.Contains(b.DoeId) && b.Outcome != BreedingOutcome.Cancelled)
            .Select(b => new { b.DoeId, b.BuckId, b.MatedDate, b.Id })
            .ToListAsync(cancellationToken);
        var latestByDoe = crosses
            .GroupBy(c => c.DoeId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.MatedDate).ThenByDescending(x => x.Id).First());
        var buckIds = latestByDoe.Values.Select(c => c.BuckId).Where(id => id is > 0).Select(id => id!.Value).Distinct().ToList();
        var buckTags = buckIds.Count == 0
            ? new Dictionary<int, string>()
            : await _db.Goats.AsNoTracking()
                .Where(g => buckIds.Contains(g.Id))
                .ToDictionaryAsync(g => g.Id, g => g.Tag, cancellationToken);

        var groups = await LoadBreedingGroupsAsync(cancellationToken);
        var doesWithBuck = BreedingGroupHelper.DoesWithBuckIn(groups, does.ToDictionary(d => d.Id), day);

        var result = new Dictionary<string, BuckSireDoeCounts>(StringComparer.OrdinalIgnoreCase);
        foreach (var doe in does)
        {
            if (!stages.TryGetValue(doe.Id, out var st) || st.Stage == FarmDoeStage.KiddedNursing)
                continue;
            if (!latestByDoe.TryGetValue(doe.Id, out var cross) || cross.BuckId is not > 0)
                continue;
            if (!buckTags.TryGetValue(cross.BuckId.Value, out var tag))
                continue;

            if (!result.TryGetValue(tag, out var prev))
                prev = new BuckSireDoeCounts(0, 0, 0);
            var withBuck = prev.WithBuckInPen;
            var waiting = prev.WaitingScan;
            if (st.Stage == FarmDoeStage.Crossed
                && st.Label.Contains("With buck", StringComparison.OrdinalIgnoreCase)
                && doesWithBuck.Contains(doe.Id))
                withBuck++;
            if (st.Stage is FarmDoeStage.WaitingScan or FarmDoeStage.RescanDue)
                waiting++;

            result[tag] = new BuckSireDoeCounts(withBuck, waiting, prev.ActiveCrossTotal + 1);
        }

        return result;
    }

    private async Task<List<BreedingGroupDto>> LoadBreedingGroupsAsync(CancellationToken cancellationToken)
    {
        var row = await _db.AppSettings.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == AppSettingKeys.BreedingGroups, cancellationToken);
        if (row?.Value is null) return [];
        return JsonSerializer.Deserialize<List<BreedingGroupDto>>(row.Value) ?? [];
    }
}