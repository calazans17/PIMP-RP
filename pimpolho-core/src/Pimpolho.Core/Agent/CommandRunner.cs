using System.Diagnostics;
using System.Text;

namespace Pimpolho.Core.Agent;

public sealed record CommandResult(int ExitCode, string Stdout, string Stderr)
{
    public bool Ok => ExitCode == 0;

    public string Describe() => $"saída {ExitCode}: {(Stderr.Trim().Length > 0 ? Stderr.Trim() : Stdout.Trim())}";
}

public interface ICommandRunner
{
    Task<CommandResult> RunAsync(string command, IReadOnlyList<string> args, string workingDir,
        string? stdin, TimeSpan timeout, CancellationToken ct);
}

/// <summary>
/// Roda um programa sem shell (argumentos passam um a um, nada é
/// reinterpretado). Texto longo, como o pedido pro Claude Code, vai pelo
/// stdin. No Windows, comandos .cmd/.bat (ex: instalados via npm) passam pelo
/// cmd.exe, que é o único jeito de executá-los.
/// </summary>
public sealed class ProcessRunner : ICommandRunner
{
    public async Task<CommandResult> RunAsync(string command, IReadOnlyList<string> args, string workingDir,
        string? stdin, TimeSpan timeout, CancellationToken ct)
    {
        var (file, prefix) = Resolve(command);
        var psi = new ProcessStartInfo(file)
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in prefix) psi.ArgumentList.Add(a);
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var process = new Process { StartInfo = psi };
        try
        {
            process.Start();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            return new CommandResult(-1, "", $"não achei o programa '{command}': {ex.Message}");
        }

        var stdout = process.StandardOutput.ReadToEndAsync(ct);
        var stderr = process.StandardError.ReadToEndAsync(ct);
        if (stdin is not null) await process.StandardInput.WriteAsync(stdin);
        process.StandardInput.Close();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            if (ct.IsCancellationRequested) throw;
            return new CommandResult(-1, "", $"passou do tempo limite ({timeout.TotalMinutes:F0} min)");
        }

        return new CommandResult(process.ExitCode, await stdout, await stderr);
    }

    internal static (string File, string[] Prefix) Resolve(string command)
    {
        if (!OperatingSystem.IsWindows() || Path.HasExtension(command))
            return (command, []);
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (File.Exists(Path.Combine(dir, command + ".exe"))) return (command, []);
            foreach (var ext in new[] { ".cmd", ".bat" })
            {
                var candidate = Path.Combine(dir, command + ext);
                if (File.Exists(candidate)) return ("cmd.exe", ["/d", "/c", candidate]);
            }
        }
        return (command, []);
    }
}
