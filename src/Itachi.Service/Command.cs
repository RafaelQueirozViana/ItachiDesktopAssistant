using System.Diagnostics;
using System.Text;

namespace Itachi.Service;

/// <summary>One developer program, with plain arguments, no shell syntax and a time limit.</summary>
public static class Command
{
    public static readonly string[] Programs = ["dotnet", "npm", "node", "python", "py", "git", "tsc", "pytest"];
    const string Shell = "&|<>^%!\"\r\n\0";

    public static string Check(string program, IReadOnlyList<string> args)
    {
        if (!Programs.Contains(program)) throw new ArgumentException($"I only run these programs: {string.Join(", ", Programs)}.");
        if (args.Any(a => a.IndexOfAny(Shell.ToCharArray()) >= 0)) throw new ArgumentException("Arguments can't contain quotes or shell symbols. Run one plain command at a time.");
        var shown = string.Join(' ', new[] { program }.Concat(args.Select(a => a.Contains(' ') || a.Length == 0 ? $"\"{a}\"" : a)));
        // The owner approves what is on screen, so all of it has to fit there.
        if (shown.Length > 160) throw new ArgumentException("That command is too long to show for approval.");
        return shown;
    }

    /// <summary>Looked up on PATH only, so a file planted in the project folder can't stand in for the real program.</summary>
    static string Find(string program)
    {
        string[] endings = OperatingSystem.IsWindows() ? [".exe", ".cmd"] : [""];
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            if (Path.IsPathFullyQualified(dir))
                foreach (var e in endings) if (File.Exists(Path.Combine(dir, program + e))) return Path.Combine(dir, program + e);
        throw new InvalidOperationException($"I couldn't find {program} on this PC.");
    }

    public sealed record Result(int Code, string Output, bool TimedOut);

    public static async Task<Result> Run(string program, IReadOnlyList<string> args, string folder, TimeSpan limit, CancellationToken c)
    {
        Check(program, args);
        var exe = Find(program);
        var start = new ProcessStartInfo { WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
        if (exe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase))
        {
            start.FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
            start.Arguments = $"/d /s /c \"\"{exe}\" {string.Join(' ', args.Select(a => $"\"{a}\""))}\"";
        }
        else { start.FileName = exe; foreach (var a in args) start.ArgumentList.Add(a); }

        var output = new StringBuilder();
        void Keep(string? line) { if (line == null) return; lock (output) { output.AppendLine(line); if (output.Length > 12000) output.Remove(0, output.Length - 8000); } }
        using var p = new Process { StartInfo = start };
        p.OutputDataReceived += (_, e) => Keep(e.Data); p.ErrorDataReceived += (_, e) => Keep(e.Data);
        p.Start(); p.StandardInput.Close(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
        using var time = CancellationTokenSource.CreateLinkedTokenSource(c); time.CancelAfter(limit);
        var late = false;
        try { await p.WaitForExitAsync(time.Token); }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch (InvalidOperationException) { }
            if (c.IsCancellationRequested) throw;
            late = true;
        }
        lock (output) return new(late ? -1 : p.ExitCode, output.ToString().Trim(), late);
    }
}
