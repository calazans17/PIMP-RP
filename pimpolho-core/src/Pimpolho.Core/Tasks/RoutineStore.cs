using System.Globalization;
using System.Text.Json;

namespace Pimpolho.Core.Tasks;

/// <summary>
/// Uma rotina: algo que o Pimpolho faz sozinho todo dia num horário (ex: 08:00,
/// seg-sex, "procure vagas novas de dev .NET remoto e me mande as 5 melhores").
/// </summary>
public sealed record Routine
{
    public required string Name { get; init; }
    /// <summary>"HH:mm", no fuso do dono.</summary>
    public required string Time { get; init; }
    /// <summary>"todos", "seg-sex" ou "fim-de-semana".</summary>
    public string Days { get; init; } = "todos";
    public required string Request { get; init; }
    /// <summary>Última vez que rodou (hora local do dono).</summary>
    public DateTime? LastRun { get; init; }
}

/// <summary>As rotinas, num JSON em {DataDir}/rotinas.json.</summary>
public sealed class RoutineStore(string path)
{
    public static readonly string[] DayOptions = ["todos", "seg-sex", "fim-de-semana"];
    public const int MaxRoutines = 10;

    private readonly object _gate = new();

    public List<Routine> All()
    {
        lock (_gate) return Load();
    }

    /// <summary>Cria ou troca (mesmo nome) uma rotina. Devolve o erro, ou null se deu certo.</summary>
    public string? Upsert(Routine routine)
    {
        if (!TryParseTime(routine.Time, out _)) return $"Horário inválido: '{routine.Time}' (use HH:mm, ex: 08:30).";
        if (!DayOptions.Contains(routine.Days)) return $"Dias inválidos: '{routine.Days}'.";
        lock (_gate)
        {
            var all = Load();
            var existing = all.FindIndex(r => SameName(r.Name, routine.Name));
            if (existing >= 0) all[existing] = routine;
            else if (all.Count >= MaxRoutines) return $"Já tem {MaxRoutines} rotinas; apague alguma antes.";
            else all.Add(routine);
            Save(all);
            return null;
        }
    }

    public bool Remove(string name)
    {
        lock (_gate)
        {
            var all = Load();
            var removed = all.RemoveAll(r => SameName(r.Name, name)) > 0;
            if (removed) Save(all);
            return removed;
        }
    }

    public void MarkRun(string name, DateTime localNow)
    {
        lock (_gate)
        {
            var all = Load();
            var i = all.FindIndex(r => SameName(r.Name, name));
            if (i < 0) return;
            all[i] = all[i] with { LastRun = localNow };
            Save(all);
        }
    }

    /// <summary>Atraso máximo pra ainda rodar (servidor reiniciou, dormiu): depois disso, espera o próximo dia.</summary>
    public static readonly TimeSpan CatchUp = TimeSpan.FromHours(3);

    /// <summary>Deve rodar agora? Hoje é dia dela, passou do horário há pouco e ainda não rodou desde esse horário.</summary>
    public static bool IsDue(Routine routine, DateTime localNow)
    {
        if (!TryParseTime(routine.Time, out var time)) return false;
        if (!DayMatches(routine.Days, localNow.DayOfWeek)) return false;
        var slot = localNow.Date + time;
        return localNow >= slot && localNow - slot <= CatchUp && (routine.LastRun is null || routine.LastRun < slot);
    }

    public static string Describe(Routine r) => $"- {r.Name}: {r.Days} às {r.Time} — {r.Request}";

    private static bool DayMatches(string days, DayOfWeek day) => days switch
    {
        "seg-sex" => day is >= DayOfWeek.Monday and <= DayOfWeek.Friday,
        "fim-de-semana" => day is DayOfWeek.Saturday or DayOfWeek.Sunday,
        _ => true,
    };

    private static bool TryParseTime(string text, out TimeSpan time) =>
        TimeSpan.TryParseExact(text.Trim(), ["hh\\:mm", "h\\:mm"], CultureInfo.InvariantCulture, out time)
        && time < TimeSpan.FromDays(1);

    private static bool SameName(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    private List<Routine> Load()
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<List<Routine>>(File.ReadAllText(path)) ?? [] : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private void Save(List<Routine> all)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(all, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }));
        File.Move(tmp, path, overwrite: true);
    }
}
