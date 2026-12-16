using System.Security;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Pimpolho.Core.Brain;
using Pimpolho.Core.Speech;

namespace Pimpolho.Core.Alexa;

/// <summary>
/// Pimpolho pela Echo: "Alexa, abre o Pimpolho" e a conversa segue com o mesmo cérebro
/// (memória, assinatura, rotinas). Tudo vira só voz: o que era painel ou animação no app
/// não existe aqui. A Alexa corta a resposta em 8 s; se o cérebro demorar mais, a resposta
/// fica guardada e sai no próximo "e aí?".
/// </summary>
public sealed class AlexaBridge(IBrainFactory brains, AlexaOptions options, ILogger<AlexaBridge> logger)
{
    private readonly SemaphoreSlim _turns = new(1, 1);
    private IBrain? _brain;
    private Task<string>? _pending;

    /// <summary>Contexto que vai junto com cada fala: aqui não tem tela.</summary>
    public const string Context = "(Falando pela Alexa, só voz, sem tela nem painel: responda tudo na fala.) ";

    public async Task<JsonObject> HandleAsync(JsonElement root)
    {
        var request = root.GetProperty("request");
        var type = request.GetProperty("type").GetString();
        switch (type)
        {
            case "LaunchRequest":
                if (_pending is { IsCompleted: true }) return Speak(await TakePendingAsync(), keepOpen: true);
                return Speak("Oi! Pode falar.", keepOpen: true);

            case "IntentRequest":
                var intent = request.GetProperty("intent");
                var name = intent.GetProperty("name").GetString();
                switch (name)
                {
                    case "AMAZON.StopIntent" or "AMAZON.CancelIntent" or "AMAZON.NoIntent":
                        return Speak("Tchau! Tô por aqui.", keepOpen: false);
                    case "AMAZON.HelpIntent":
                        return Speak("É só falar comigo normal, do jeito que você fala no app. Pra sair, diz tchau.", keepOpen: true);
                    case "ConversaIntent":
                        var text = Slot(intent, "texto");
                        if (string.IsNullOrWhiteSpace(text)) return Speak("Não entendi. Fala de novo?", keepOpen: true);
                        return Speak(await AskAsync(text), keepOpen: true);
                    default:
                        return Speak("Não entendi. Fala de novo?", keepOpen: true);
                }

            default:
                // SessionEndedRequest e afins: a Alexa só quer um ok.
                return new JsonObject { ["version"] = "1.0", ["response"] = new JsonObject() };
        }
    }

    /// <summary>Pergunta ao cérebro e espera até o limite; passou disso, guarda pro "e aí?".</summary>
    public async Task<string> AskAsync(string text)
    {
        var wait = TimeSpan.FromSeconds(options.EsperaSegundos);
        if (_pending is not null)
        {
            // Já tinha uma resposta a caminho: essa vem primeiro (o "e aí?" cai aqui).
            if (await Finished(_pending, wait)) return await TakePendingAsync();
            return "Ainda tô pensando... pergunta de novo daqui a pouquinho.";
        }
        var turn = RunTurnAsync(text);
        if (await Finished(turn, wait)) return await turn;
        _pending = turn;
        return "Hmm, deixa eu pensar nessa... me pergunta 'e aí?' daqui a pouquinho.";
    }

    private static async Task<bool> Finished(Task task, TimeSpan wait) =>
        await Task.WhenAny(task, Task.Delay(wait)) == task;

    private async Task<string> TakePendingAsync()
    {
        var pending = _pending!;
        _pending = null;
        return await pending;
    }

    private async Task<string> RunTurnAsync(string text)
    {
        await _turns.WaitAsync();
        try
        {
            _brain ??= brains.Create();
            var sink = new SpeechSink();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            await _brain.HandleAsync(new BrainTurn(Context + text, new Protocol.PimpolhoStatus { State = "alexa" }), sink, timeout.Token);
            return sink.Answer();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Pimpolho pela Alexa falhou");
            return "Minha cabeça deu um nó agora. Tenta de novo daqui a pouco?";
        }
        finally
        {
            _turns.Release();
        }
    }

    private static string? Slot(JsonElement intent, string slot) =>
        intent.TryGetProperty("slots", out var slots) && slots.TryGetProperty(slot, out var s)
            && s.TryGetProperty("value", out var v) ? v.GetString() : null;

    /// <summary>A resposta da Alexa em SSML (com a voz escolhida, se tiver).</summary>
    public JsonObject Speak(string text, bool keepOpen)
    {
        var body = SecurityElement.Escape(Laugh.Has(text) ? Laugh.Strip(text) : text);
        if (!string.IsNullOrWhiteSpace(options.Voz))
            body = $"<voice name=\"{SecurityElement.Escape(options.Voz.Trim())}\">{body}</voice>";
        var response = new JsonObject
        {
            ["outputSpeech"] = new JsonObject { ["type"] = "SSML", ["ssml"] = $"<speak>{body}</speak>" },
            ["shouldEndSession"] = !keepOpen,
        };
        if (keepOpen)
            response["reprompt"] = new JsonObject
            {
                ["outputSpeech"] = new JsonObject { ["type"] = "PlainText", ["text"] = "Mais alguma coisa?" },
            };
        return new JsonObject { ["version"] = "1.0", ["response"] = response };
    }

    /// <summary>Junta o que o cérebro "falaria" no app; o resto (animação, tela) não tem na Echo.</summary>
    private sealed class SpeechSink : IActionSink
    {
        private readonly List<string> _said = [];

        public Task SendActionAsync(string name, JsonObject args, CancellationToken ct)
        {
            if (name == "falar" && args["texto"]?.ToString() is { Length: > 0 } fala) _said.Add(fala);
            else if (name == "mostrar_painel" && args["texto"]?.ToString() is { Length: > 0 } painel) _said.Add(Plain(painel));
            return Task.CompletedTask;
        }

        /// <summary>Confirmar (mandar e-mail, mexer em projeto) só pelo app, vendo na tela.</summary>
        public Task<bool> RequestConfirmationAsync(string title, string summary, CancellationToken ct)
        {
            _said.Add("Isso eu só faço pelo app, pra você conferir na tela antes.");
            return Task.FromResult(false);
        }

        public string Answer() => _said.Count == 0 ? "Hmm, fiquei sem palavras." : string.Join(" ", _said);

        /// <summary>Painel vira fala: sem markdown nem links, e curtinho.</summary>
        private static string Plain(string text)
        {
            var clean = Regex.Replace(text, @"https?://\S+", "");
            clean = Regex.Replace(clean, @"[*_#`>\[\]()|-]+", " ");
            clean = Regex.Replace(clean, @"\s+", " ").Trim();
            return clean.Length <= 400 ? clean : clean[..400].TrimEnd() + "...";
        }
    }
}
