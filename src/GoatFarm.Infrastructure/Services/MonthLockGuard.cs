using GoatFarm.Infrastructure.Persistence;

namespace GoatFarm.Infrastructure.Services;

/// <summary>Shared guard for closed accounting months (§6).</summary>
public static class MonthLockGuard
{
    public static Task EnsureEditableAsync(GoatFarmDbContext db, DateOnly date, CancellationToken cancellationToken = default) =>
        new FinanceMonthLockService(db).EnsureEditableAsync(date, cancellationToken);
}