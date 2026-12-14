using GoatFarm.Domain.Entities;
using GoatFarm.Domain.Enums;

namespace GoatFarm.Application.Common;

/// <summary>B2 — Second group extra-feed window (matches BreedingService.ApplyFlushingPlan).</summary>
public static class ExtraFeedHelper
{
    public static bool IsInSecondGroupBuildWindow(Goat goat, BreedingSeasonSettings? season, DateOnly today)
    {
        if (goat.IsArchived || goat.Gender != GoatGender.Female || goat.Status == GoatStatus.Kid)
            return false;
        if (season?.Batches is not { Count: > 0 })
            return false;
        var second = FlushingFeedHelper.FindSecondGroup(season);
        if (second is null || string.IsNullOrWhiteSpace(goat.BirthBatchName))
            return false;
        if (!string.Equals(goat.BirthBatchName, FlushingFeedHelper.SecondBatchName, StringComparison.OrdinalIgnoreCase))
            return false;
        var plan = BreedingSeasonHelper.SeasonPlan(second, season, today);
        return today >= plan.BuildFrom && today < plan.CrossFrom;
    }
}