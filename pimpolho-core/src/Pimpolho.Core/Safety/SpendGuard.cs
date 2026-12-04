using System.Text.Json;

namespace Pimpolho.Core.Safety;

/// <summary>
/// Teto de gasto diário da API (ideia do jarvis-assistant, que por padrão
/// não tem teto — aqui tem). Guarda o total do dia em {DataDir}/gasto.json.
/// Preços por milhão de tokens; o padrão é o do Claude Opus 5.5.
/// </summary>
public sealed class SpendGuard
{
    public sealed record Prices(decimal Input, decimal Output, decimal CacheRead, decimal CacheWrite);

    public static readonly Prices Opus55 = new(4.00m, 20.00m, 0.20m, 5.00m);

    private readonly object _lock = new();
    private readonly string _path;
    private readonly decimal _dailyBudget;
    private readonly Prices _prices;
    private readonly Func<DateOnly> _today;
    private DateOnly _day;
    private decimal _spent;

    public SpendGuard(string path, decimal dailyBudgetUsd, Prices? prices = null, Func<DateOnly>? today = null)
    {
        _path = path;
        _dailyBudget = dailyBudgetUsd;
        _prices = prices ?? Opus55;
        _today = today ?? (() => DateOnly.FromDateTime(DateTime.Now));
        Load();
    }

    public decimal SpentToday
    {
        get { lock (_lock) { RollDay(); return _spent; } }
    }

    public decimal DailyBudget => _dailyBudget;

    public bool CanSpend()
    {
        lock (_lock)
        {
            RollDay();
            return _spent < _dailyBudget;
        }
    }

    public decimal Record(long input, long output, long cacheRead, long cacheWrite)
    {
        var cost = (input * _prices.Input + output * _prices.Output +
                    cacheRead * _prices.CacheRead + cacheWrite * _prices.CacheWrite) / 1_000_000m;
        lock (_lock)
        {
            RollDay();
            _spent += cost;
            Save();
        }
        return cost;
    }

    private void RollDay()
    {
        var today = _today();
        if (today != _day)
        {
            _day = today;
            _spent = 0;
        }
    }

    private sealed record Stored(string Day, decimal Usd);

    private void Load()
    {
        _day = _today();
        try
        {
            if (!File.Exists(_path)) return;
            var stored = JsonSerializer.Deserialize<Stored>(File.ReadAllText(_path));
            if (stored is not null && stored.Day == _day.ToString("yyyy-MM-dd"))
                _spent = stored.Usd;
        }
        catch (Exception)
        {
            // Arquivo corrompido: começa o dia do zero em vez de derrubar o Core.
        }
    }

    private void Save()
    {
        var dir = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(new Stored(_day.ToString("yyyy-MM-dd"), _spent)));
        File.Move(tmp, _path, overwrite: true);
    }
}
