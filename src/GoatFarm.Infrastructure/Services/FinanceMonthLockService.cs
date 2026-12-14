using System.Text.Json;
using GoatFarm.Domain.Entities;
using GoatFarm.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoatFarm.Infrastructure.Services;

/// <summary>§6 — closed accounting months block edits until admin re-opens.</summary>
public sealed class FinanceMonthCashCount
{
    public decimal FarmCashCounted { get; set; }
    public decimal BankStatementBalance { get; set; }
    public string? Note { get; set; }
}

public sealed class FinanceMonthLockService
{
    public const string SettingKey = "Finance.ClosedMonths";
    public const string CashCountSettingKey = "Finance.MonthCashCounts";

    private readonly GoatFarmDbContext _db;

    public FinanceMonthLockService(GoatFarmDbContext db) => _db = db;

    public static string MonthKey(DateOnly date) => $"{date.Year:0000}-{date.Month:00}";

    public async Task<IReadOnlySet<string>> LoadClosedMonthsAsync(CancellationToken cancellationToken = default)
    {
        var row = await _db.AppSettings.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == SettingKey, cancellationToken);
        if (row is null || string.IsNullOrWhiteSpace(row.Value))
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var list = JsonSerializer.Deserialize<List<string>>(row.Value) ?? [];
            return list.ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public async Task EnsureEditableAsync(DateOnly date, CancellationToken cancellationToken = default)
    {
        var closed = await LoadClosedMonthsAsync(cancellationToken);
        var key = MonthKey(date);
        if (closed.Contains(key))
            throw new InvalidOperationException(
                $"Month {key} is closed. Re-open it under Finance › Monthly closing before changing entries.");
    }

    public async Task<FinanceMonthCashCount?> GetCashCountAsync(string monthKey, CancellationToken cancellationToken = default)
    {
        var all = await LoadCashCountsAsync(cancellationToken);
        return all.TryGetValue(monthKey, out var row) ? row : null;
    }

    public async Task SaveCashCountAsync(string monthKey, FinanceMonthCashCount count, CancellationToken cancellationToken = default)
    {
        var all = await LoadCashCountsAsync(cancellationToken);
        all[monthKey] = count;
        var json = JsonSerializer.Serialize(all);
        var row = await _db.AppSettings.FirstOrDefaultAsync(s => s.Key == CashCountSettingKey, cancellationToken);
        if (row is null)
            _db.AppSettings.Add(new AppSetting { Key = CashCountSettingKey, Value = json });
        else
            row.Value = json;
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task EnsureCashCountBeforeCloseAsync(string monthKey, CancellationToken cancellationToken = default)
    {
        var count = await GetCashCountAsync(monthKey, cancellationToken);
        if (count is null)
            throw new InvalidOperationException(
                "Enter the monthly cash count (Farm Cash counted and Bank statement balance) before closing the month.");
    }

    public async Task CloseMonthAsync(string monthKey, CancellationToken cancellationToken = default)
    {
        await EnsureCashCountBeforeCloseAsync(monthKey, cancellationToken);
        var set = (await LoadClosedMonthsAsync(cancellationToken)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        set.Add(monthKey);
        await SaveAsync(set, cancellationToken);
    }

    private async Task<Dictionary<string, FinanceMonthCashCount>> LoadCashCountsAsync(CancellationToken cancellationToken)
    {
        var row = await _db.AppSettings.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == CashCountSettingKey, cancellationToken);
        if (row is null || string.IsNullOrWhiteSpace(row.Value))
            return new Dictionary<string, FinanceMonthCashCount>(StringComparer.OrdinalIgnoreCase);
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, FinanceMonthCashCount>>(row.Value)
                   ?? new Dictionary<string, FinanceMonthCashCount>(StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            return new Dictionary<string, FinanceMonthCashCount>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public async Task ReopenMonthAsync(string monthKey, CancellationToken cancellationToken = default)
    {
        var set = (await LoadClosedMonthsAsync(cancellationToken)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        set.Remove(monthKey);
        await SaveAsync(set, cancellationToken);
    }

    private async Task SaveAsync(HashSet<string> months, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(months.OrderBy(m => m, StringComparer.Ordinal).ToList());
        var row = await _db.AppSettings.FirstOrDefaultAsync(s => s.Key == SettingKey, cancellationToken);
        if (row is null)
            _db.AppSettings.Add(new AppSetting { Key = SettingKey, Value = json });
        else
            row.Value = json;
        await _db.SaveChangesAsync(cancellationToken);
    }
}