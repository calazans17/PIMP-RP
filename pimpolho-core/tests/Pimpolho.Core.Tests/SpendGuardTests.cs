using Pimpolho.Core.Safety;

namespace Pimpolho.Core.Tests;

public class SpendGuardTests : IDisposable
{
    private readonly TempDir _dir = new();
    private string FilePath => Path.Combine(_dir.Path, "gasto.json");

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Calcula_custo_pelo_preco_do_opus_55()
    {
        var guard = new SpendGuard(FilePath, 1m);
        // 1M in ($4) + 100k out ($2) + 1M cache lido ($0,20) + 0 escrito = $6,20
        var cost = guard.Record(1_000_000, 100_000, 1_000_000, 0);
        Assert.Equal(6.20m, cost);
        Assert.Equal(6.20m, guard.SpentToday);
    }

    [Fact]
    public void Bloqueia_quando_passa_do_teto()
    {
        var guard = new SpendGuard(FilePath, 0.01m);
        Assert.True(guard.CanSpend());
        guard.Record(2_000, 500, 0, 0); // $0,008 + $0,01 = $0,018
        Assert.False(guard.CanSpend());
    }

    [Fact]
    public void Zera_no_dia_seguinte_e_persiste_no_mesmo_dia()
    {
        var day = new DateOnly(2026, 12, 4);
        var guard = new SpendGuard(FilePath, 0.01m, today: () => day);
        guard.Record(10_000, 0, 0, 0);
        Assert.False(guard.CanSpend());

        // Reiniciar o Core no mesmo dia não zera o gasto.
        var restarted = new SpendGuard(FilePath, 0.01m, today: () => day);
        Assert.False(restarted.CanSpend());

        day = day.AddDays(1);
        Assert.True(restarted.CanSpend());
        Assert.Equal(0m, restarted.SpentToday);
    }
}
