using System.Text.Json;
using GoatFarm.Domain.Constants;
using GoatFarm.Domain.Entities;
using GoatFarm.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoatFarm.Infrastructure.Services;

/// <summary>Profit-sharing partners and funding dropdowns stay aligned after seed and backup restore.</summary>
internal static class FinancePartnerSetup
{
    private static readonly (string Name, decimal Share)[] DefaultPartners =
    [
        ("Shazib", 40m),
        ("Ishtiaq", 40m),
        ("Ummar", 20m)
    ];

    /// <summary>Runs on every app startup — fixes empty/junk partner rows that block Profit sharing after restore or bad saves.</summary>
    public static async Task EnsureValidProfitPartnersOnStartupAsync(GoatFarmDbContext db, CancellationToken cancellationToken = default)
    {
        var all = await db.ProfitSharePartners.ToListAsync(cancellationToken);
        var junk = all.Where(p => string.IsNullOrWhiteSpace(p.Name)).ToList();
        if (junk.Count > 0)
        {
            db.ProfitSharePartners.RemoveRange(junk);
            await db.SaveChangesAsync(cancellationToken);
            all = await db.ProfitSharePartners.ToListAsync(cancellationToken);
        }

        var activeNamed = all.Where(p => p.IsActive && !string.IsNullOrWhiteSpace(p.Name)).ToList();
        var totalOk = activeNamed.Count > 0 && Math.Abs(activeNamed.Sum(p => p.SharePercent) - 100m) < 0.01m;
        if (!totalOk && activeNamed.Count == 0)
        {
            if (all.Count > 0)
            {
                db.ProfitSharePartners.RemoveRange(all);
                await db.SaveChangesAsync(cancellationToken);
            }

            await SeedDefaultPartnersAsync(db, cancellationToken);
        }

        await FinanceLegacyPartnerHeal.HealAsync(db, cancellationToken);
        await SyncFundingShareholdersAsync(db, cancellationToken);
    }

    public static async Task<string?> EnsureAfterRestoreAsync(GoatFarmDbContext db, CancellationToken cancellationToken = default)
    {
        var warnings = new List<string>();
        var anyPartners = await db.ProfitSharePartners.AnyAsync(cancellationToken);
        var active = await db.ProfitSharePartners.AsNoTracking().Where(p => p.IsActive).ToListAsync(cancellationToken);

        if (!anyPartners || active.Count == 0)
        {
            if (!anyPartners)
                await SeedDefaultPartnersAsync(db, cancellationToken);
            else
            {
                foreach (var p in DefaultPartners)
                {
                    if (active.Any(a => string.Equals(a.Name, p.Name, StringComparison.OrdinalIgnoreCase)))
                        continue;
                    db.ProfitSharePartners.Add(new ProfitSharePartner
                    {
                        Name = p.Name,
                        SharePercent = p.Share,
                        IsActive = true
                    });
                }

                await db.SaveChangesAsync(cancellationToken);
            }

            warnings.Add(
                "The backup had no active profit partners — Sandeel defaults were applied (Shazib 40%, Ishtiaq 40%, Ummar 20%). Review Finance › Profit sharing.");
        }
        else
        {
            var total = active.Sum(p => p.SharePercent);
            if (Math.Abs(total - 100m) > 0.01m)
            {
                warnings.Add(
                    $"Active partner shares total {total:N1}% after restore — set them to 100% under Finance › Profit sharing.");
            }
        }

        await FinanceLegacyPartnerHeal.HealAsync(db, cancellationToken);
        await SyncFundingShareholdersAsync(db, cancellationToken);
        return warnings.Count == 0 ? null : string.Join(" ", warnings);
    }

    public static async Task SyncFundingShareholdersAsync(GoatFarmDbContext db, CancellationToken cancellationToken = default)
    {
        var names = await db.ProfitSharePartners.AsNoTracking()
            .Where(p => p.IsActive)
            .OrderBy(p => p.Name)
            .Select(p => p.Name)
            .ToListAsync(cancellationToken);
        if (names.Count == 0)
            return;

        var json = JsonSerializer.Serialize(names);
        var row = await db.AppSettings.FirstOrDefaultAsync(s => s.Key == LookupSettingKeys.FundingShareholders, cancellationToken);
        if (row is null)
            db.AppSettings.Add(new AppSetting { Key = LookupSettingKeys.FundingShareholders, Value = json });
        else
        {
            row.Value = json;
            row.UpdatedDate = DateTime.UtcNow;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private static async Task SeedDefaultPartnersAsync(GoatFarmDbContext db, CancellationToken cancellationToken)
    {
        foreach (var (name, share) in DefaultPartners)
        {
            db.ProfitSharePartners.Add(new ProfitSharePartner
            {
                Name = name,
                SharePercent = share,
                IsActive = true
            });
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}