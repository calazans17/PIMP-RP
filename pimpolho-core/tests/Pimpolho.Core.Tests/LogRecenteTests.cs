using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Mvc.Testing;
using Pimpolho.Core.Diagnostico;

namespace Pimpolho.Core.Tests;

public class LogRecenteTests
{
    [Fact]
    public void Guarda_so_as_ultimas_e_filtra()
    {
        var log = new LogRecente();
        for (var i = 0; i < LogRecente.Max + 10; i++) log.Add($"linha {i}");
        Assert.Equal($"linha {LogRecente.Max + 9}", log.Ultimas(1, null).Single());
        log.Add("Alexa ouviu \"oi\"");
        log.Add("Voz da Azure falhou");
        Assert.Equal(2, log.Ultimas(10, "alexa|AZURE").Count);
    }

    [Fact]
    public void Segredo_que_escapa_pro_log_sai_apagado()
    {
        var log = new LogRecente();
        log.Add("token sk-ant-oat01-abcdefghijklmnopqrstuvwxyz0123456789 vazou");
        Assert.DoesNotContain("sk-ant-oat01-abcdefghij", log.Ultimas(1, null).Single());
    }

    [Theory]
    [InlineData("segredo", "Bearer segredo", true)]
    [InlineData("segredo", "bearer segredo", true)]
    [InlineData("segredo", "Bearer outro", false)]
    [InlineData("segredo", null, false)]
    [InlineData("", "Bearer ", false)]
    [InlineData(null, "Bearer qualquer", false)]
    public void So_entra_com_a_senha_do_app(string? senha, string? cabecalho, bool entra) =>
        Assert.Equal(entra, LogRecente.Autorizado(senha, cabecalho));

    private sealed class Factory : WebApplicationFactory<Program>
    {
        public TempDir Dir { get; } = new();

        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
        {
            builder.UseSetting("Pimpolho:Brain", "offline");
            builder.UseSetting("Pimpolho:DataDir", Dir.Path);
            builder.UseSetting("Pimpolho:Token", "senha-do-app");
            builder.UseSetting("Speech:Enabled", "false");
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            Dir.Dispose();
        }
    }

    [Fact]
    public async Task Admin_logs_so_abre_com_a_senha()
    {
        using var factory = new Factory();
        var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/admin/logs")).StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "senha-do-app");
        var resposta = await client.GetAsync("/admin/logs?linhas=50");
        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Contains("text/plain", resposta.Content.Headers.ContentType!.ToString());
    }
}
