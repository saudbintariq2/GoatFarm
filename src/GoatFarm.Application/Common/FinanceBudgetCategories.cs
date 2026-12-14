namespace GoatFarm.Application.Common;

/// <summary>Align Finance › Budget categories with P&amp;L expense line labels (Sandeel F8).</summary>
public static class FinanceBudgetCategories
{
    public static string Normalize(string? category)
    {
        var c = (category ?? "").Trim();
        if (c.Length == 0) return c;

        if (c.Equals("Vaccines", StringComparison.OrdinalIgnoreCase)
            || c.Equals("Vaccines bought", StringComparison.OrdinalIgnoreCase)
            || c.Equals("Doctor / vet visit", StringComparison.OrdinalIgnoreCase)
            || c.Equals("Vet / extra medicine", StringComparison.OrdinalIgnoreCase))
            return "Vaccines & medicine";

        if (c.Equals("Green fodder", StringComparison.OrdinalIgnoreCase)
            || c.Equals("Feed", StringComparison.OrdinalIgnoreCase)
            || c.Equals("Feed purchase", StringComparison.OrdinalIgnoreCase))
            return "Feed bought";

        if (c.StartsWith("Land rent", StringComparison.OrdinalIgnoreCase)
            || c.Equals("Fixed costs", StringComparison.OrdinalIgnoreCase))
            return "Fixed & recurring";

        return c;
    }
}