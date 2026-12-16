using GoatFarm.Domain.Entities;
using GoatFarm.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoatFarm.Infrastructure.Services;

/// <summary>Maps legacy “Shareholder 1/2” funding and un-partnered opening herd into named partners (Sandeel A2).</summary>
internal static class FinanceLegacyPartnerHeal
{
    private static readonly Dictionary<string, string> ShareholderRemap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Shareholder 1"] = "Shazib",
        ["Shareholder 2"] = "Ishtiaq"
    };

    public static async Task HealAsync(GoatFarmDbContext db, CancellationToken cancellationToken = default)
    {
        var partners = await db.ProfitSharePartners.AsNoTracking()
            .Where(p => p.IsActive)
            .OrderBy(p => p.Id)
            .ToListAsync(cancellationToken);
        if (partners.Count == 0)
            return;

        var shareByName = partners.ToDictionary(p => p.Name, p => p.SharePercent, StringComparer.OrdinalIgnoreCase);
        var investments = await db.OwnerInvestments.ToListAsync(cancellationToken);
        var changed = false;

        foreach (var row in investments)
        {
            if (TryRemapShareholderNote(row, out var mapped))
            {
                row.Note = mapped;
                changed = true;
            }

            if (IsOpeningHerdWithoutPartner(row.Note))
            {
                await SplitOpeningHerdAsync(db, row, shareByName, cancellationToken);
                changed = true;
            }
        }

        if (changed)
            await db.SaveChangesAsync(cancellationToken);
    }

    private static bool TryRemapShareholderNote(OwnerInvestment row, out string mapped)
    {
        mapped = row.Note ?? "";
        if (string.IsNullOrWhiteSpace(row.Note))
            return false;

        foreach (var (legacy, partner) in ShareholderRemap)
        {
            if (row.Note.StartsWith(legacy + " ·", StringComparison.OrdinalIgnoreCase)
                || row.Note.Equals(legacy, StringComparison.OrdinalIgnoreCase))
            {
                mapped = partner + row.Note[legacy.Length..];
                return !string.Equals(mapped, row.Note, StringComparison.Ordinal);
            }
        }

        return false;
    }

    private static bool IsOpeningHerdWithoutPartner(string? note) =>
        !string.IsNullOrWhiteSpace(note)
        && note.StartsWith("Opening herd", StringComparison.OrdinalIgnoreCase);

    private static async Task SplitOpeningHerdAsync(
        GoatFarmDbContext db,
        OwnerInvestment row,
        IReadOnlyDictionary<string, decimal> shareByName,
        CancellationToken cancellationToken)
    {
        if (row.Amount <= 0)
            return;

        var totalShares = shareByName.Values.Sum();
        if (totalShares <= 0)
            return;

        var fragments = new List<OwnerInvestment>();
        decimal allocated = 0;
        var ordered = shareByName.OrderByDescending(kv => kv.Value).ToList();
        for (var i = 0; i < ordered.Count; i++)
        {
            var (name, pct) = ordered[i];
            var amount = i == ordered.Count - 1
                ? row.Amount - allocated
                : Math.Round(row.Amount * pct / totalShares, 0);
            allocated += amount;
            if (amount <= 0) continue;
            fragments.Add(new OwnerInvestment
            {
                Amount = amount,
                Date = row.Date,
                IsNonCash = true,
                Note = $"{name} · Opening herd · Livestock contribution (non-cash)"
            });
        }

        if (fragments.Count == 0)
            return;

        db.OwnerInvestments.Remove(row);
        await db.SaveChangesAsync(cancellationToken);

        foreach (var f in fragments)
            db.OwnerInvestments.Add(f);
    }
}