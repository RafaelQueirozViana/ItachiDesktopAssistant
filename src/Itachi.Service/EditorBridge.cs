using System.Text.Json;

namespace Itachi.Service;

/// <summary>What the VS Code extension says about its windows, and the diffs ITACHI asks it to show.</summary>
public sealed class EditorBridge(string home)
{
    public static EditorBridge Default => new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ItachiVSCode"));

    public sealed record Window(int Pid, long At, long FocusedAt, string? File, string? Workspace, string? Selection, int? Line, string[]? Errors, string[]? Dirty);

    static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>Open windows, the one used last first. A window that stopped reporting is gone.</summary>
    public List<Window> Windows()
    {
        var found = new List<Window>();
        if (!Directory.Exists(home)) return found;
        var fresh = DateTimeOffset.UtcNow.AddSeconds(-20).ToUnixTimeMilliseconds();
        foreach (var f in Directory.EnumerateFiles(home, "window-*.json"))
            try { if (JsonSerializer.Deserialize<Window>(System.IO.File.ReadAllText(f), Web) is { } w && w.At >= fresh) found.Add(w); }
            catch (Exception e) when (e is IOException or JsonException) { } // being written right now
        return [.. found.OrderByDescending(w => w.FocusedAt)];
    }

    public void EnsureSaved(string path)
    {
        var how = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (Windows().Any(w => w.Dirty?.Any(d => string.Equals(d, path, how)) == true))
            throw new IOException($"{Path.GetFileName(path)} has unsaved changes in VS Code. Ask the owner to save it (Ctrl+S) and then ask again. Nothing was written.");
    }

    /// <summary>Shows current and proposed text side by side. False when no window is there to show it.</summary>
    public bool Propose(string path, string content) => ProposeAll([(path, content)]);

    public bool ProposeAll(IReadOnlyList<(string Path, string Content)> files)
    {
        var w = Windows().FirstOrDefault(); if (w == null || files.Count == 0) return false;
        try
        {
            var all = Path.Combine(home, "proposals"); Directory.CreateDirectory(all);
            foreach (var old in Directory.GetDirectories(all)) if (Directory.GetCreationTimeUtc(old) < DateTime.UtcNow.AddHours(-2)) Directory.Delete(old, true);
            var shown = files.Select(f =>
            {
                var dir = Path.Combine(all, Guid.NewGuid().ToString("N")); var name = Path.GetFileName(f.Path);
                var before = Path.Combine(dir, "atual", name); var after = Path.Combine(dir, "proposta", name);
                Directory.CreateDirectory(Path.GetDirectoryName(before)!); Directory.CreateDirectory(Path.GetDirectoryName(after)!);
                System.IO.File.WriteAllText(before, System.IO.File.Exists(f.Path) ? System.IO.File.ReadAllText(f.Path) : "");
                System.IO.File.WriteAllText(after, f.Content);
                return new { before, after, title = $"ITACHI: {name} (atual ↔ proposta)" };
            }).ToList();
            var title = shown.Count == 1 ? shown[0].title : $"ITACHI: {shown.Count} arquivos propostos";
            System.IO.File.WriteAllText(Path.Combine(home, "diff.json"), JsonSerializer.Serialize(new { pid = w.Pid, before = shown[0].before, after = shown[0].after, title, files = shown }, Web));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
