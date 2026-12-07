using Pimpolho.Core.Brain;

namespace Pimpolho.Core.Tests;

/// <summary>
/// O disco do Render grátis é apagado a cada reinício: o app guarda uma cópia da
/// memória e da conversa recente e devolve quando conecta.
/// </summary>
public class MemoryBackupTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private MemoryStore New(string name) => new(Path.Combine(_dir.Path, name, "memoria.json"));

    [Fact]
    public void Servidor_zerado_volta_com_a_copia_do_app()
    {
        var before = New("antes");
        before.Add("O dono se chama Pedro");
        before.RecordExchange("meu time é o Santos", "Boa! Peixe!");
        var backup = before.Backup();

        var after = New("depois");  // disco novo, vazio
        Assert.True(after.Restore(backup));

        Assert.Contains("O dono se chama Pedro", after.Facts);
        Assert.Single(after.Recent);
        Assert.Contains("Santos", after.RecentBlock());
        Assert.Equal(1, after.Restores);
    }

    [Fact]
    public void Restaurar_de_novo_nao_duplica()
    {
        var store = New("a");
        store.Add("gosta de café");
        store.RecordExchange("oi", "oi!");
        var backup = store.Backup();

        Assert.False(store.Restore(backup));
        Assert.Single(store.Facts);
        Assert.Single(store.Recent);
        Assert.Equal(0, store.Restores);
    }

    [Fact]
    public void Junta_o_que_cada_lado_tem()
    {
        var phone = New("celular");
        phone.Add("mora em SP");
        var server = New("servidor");
        server.Add("trabalha com .NET");

        Assert.True(server.Restore(phone.Backup()));
        Assert.Equal(2, server.Facts.Count);
    }

    [Fact]
    public void Conversa_guarda_so_as_ultimas()
    {
        var store = New("a");
        for (var i = 0; i < MemoryStore.MaxExchanges + 5; i++) store.RecordExchange($"msg {i}", "ok");
        Assert.Equal(MemoryStore.MaxExchanges, store.Recent.Count);
        Assert.Equal($"msg {MemoryStore.MaxExchanges + 4}", store.Recent[^1].Voce);
    }

    [Fact]
    public void Copia_estragada_e_ignorada()
    {
        var store = New("a");
        var bad = new System.Text.Json.Nodes.JsonObject { ["memoria"] = 42 };
        Assert.False(store.Restore(bad));
        Assert.False(store.Restore(null));
    }

    [Fact]
    public void Sobrevive_a_reabrir_o_arquivo()
    {
        var store = New("a");
        store.RecordExchange("lembra disso", "lembro!");
        var reopened = New("a");
        Assert.Single(reopened.Recent);
    }
}
