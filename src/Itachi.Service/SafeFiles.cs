using System.Security.Cryptography;
using System.Text;

namespace Itachi.Service;

/// <summary>File access limited to the owner's folders, with backups and no half-written files.</summary>
public sealed class SafeFiles(IEnumerable<string> roots, string backups)
{
    public const int Largest = 1_000_000;
    readonly string[] _roots = [.. roots.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => Path.TrimEndingDirectorySeparator(Path.GetFullPath(r)))];
    static readonly StringComparison Same = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    static readonly HashSet<string> Runs = new(StringComparer.OrdinalIgnoreCase) { ".exe", ".dll", ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".wsf", ".hta", ".scr", ".com", ".msi", ".reg", ".lnk", ".url", ".jar", ".cpl" };
    static readonly HashSet<string> Secrets = new(StringComparer.OrdinalIgnoreCase) { ".pem", ".key", ".pfx", ".p12", ".kdbx", ".env" };

    public IReadOnlyList<string> Roots => _roots;

    /// <summary>"Desktop/site/index.html" or a full path, as long as it stays inside an allowed folder.</summary>
    public string Resolve(string said)
    {
        if (string.IsNullOrWhiteSpace(said)) throw new ArgumentException("A path is required.");
        said = said.Trim().Trim('"').Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
        string full;
        if (Path.IsPathFullyQualified(said)) full = Path.GetFullPath(said);
        else
        {
            var parts = said.Split(Path.DirectorySeparatorChar, 2);
            var root = _roots.FirstOrDefault(r => Alias(parts[0], Path.GetFileName(r)));
            var rest = root != null ? (parts.Length > 1 ? parts[1] : "") : said;
            full = Path.GetFullPath(Path.Combine(root ?? _roots.FirstOrDefault() ?? throw new ArgumentException("No folder is allowed."), rest));
        }
        var home = _roots.FirstOrDefault(r => full.Equals(r, Same) || full.StartsWith(r + Path.DirectorySeparatorChar, Same))
            ?? throw new ArgumentException($"That is outside the folders I may touch: {string.Join("; ", _roots)}. The owner can change them with the setting files.folders.");
        var inside = Path.GetRelativePath(home, full);
        if (inside.Contains(':')) throw new ArgumentException("That file name isn't allowed.");
        // A link inside an allowed folder must not lead out of it.
        var at = home;
        foreach (var p in inside.Split(Path.DirectorySeparatorChar).Where(p => p != "."))
        {
            if (p.Equals(".git", Same)) throw new ArgumentException("I don't touch .git folders.");
            at = Path.Combine(at, p);
            FileSystemInfo info = Directory.Exists(at) ? new DirectoryInfo(at) : new FileInfo(at);
            if (info.LinkTarget != null) throw new ArgumentException("I don't follow links or shortcuts to other places.");
        }
        return full;
    }

    static bool Alias(string said, string folder) => said.Equals(folder, StringComparison.OrdinalIgnoreCase) || (folder.ToLowerInvariant(), said.ToLowerInvariant()) switch
    {
        ("desktop", "área de trabalho" or "area de trabalho") => true,
        ("documents", "documentos") => true,
        _ => false,
    };

    static void Plain(string path)
    {
        var name = Path.GetFileName(path).TrimEnd(' ', '.'); var ext = Path.GetExtension(name);
        if (Secrets.Contains(ext) || name.StartsWith(".env", StringComparison.OrdinalIgnoreCase) || name.StartsWith("id_rsa", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("That looks like a file with secrets, so I leave it alone.");
        if (Runs.Contains(ext)) throw new ArgumentException($"I don't create or change {ext} files, because opening one runs it.");
    }

    public static string Hash(string path) => File.Exists(path) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))) : "";

    public string Read(string path)
    {
        Plain(path);
        var f = new FileInfo(path);
        if (!f.Exists) throw new ArgumentException("There is no file at " + path);
        if (f.Length > Largest) throw new ArgumentException("That file is too large to read.");
        var bytes = File.ReadAllBytes(path);
        if (bytes.Contains((byte)0)) throw new ArgumentException("That isn't a UTF-8 text file.");
        try { return new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException) { throw new ArgumentException("That file isn't saved as UTF-8, so changing it could damage it."); }
    }

    /// <summary>The exact new text after replacing one passage, which must appear exactly once.</summary>
    public string Edited(string path, string old, string @new)
    {
        var text = Read(path);
        var crlf = text.Contains("\r\n");
        string Lines(string s) => crlf ? s.Replace("\r\n", "\n").Replace("\n", "\r\n") : s.Replace("\r\n", "\n");
        old = Lines(old); @new = Lines(@new);
        var at = old.Length == 0 ? -1 : text.IndexOf(old, StringComparison.Ordinal);
        if (at < 0) throw new ArgumentException("That passage isn't in the file. Read the file again and copy it exactly.");
        if (text.IndexOf(old, at + 1, StringComparison.Ordinal) >= 0) throw new ArgumentException("That passage appears more than once. Include more surrounding text.");
        return text[..at] + @new + text[(at + old.Length)..];
    }

    public sealed record Change(string Path, string Before, string After, string? Backup);

    /// <summary>A change prepared now and carried out after approval. It refuses if the file changed in between.</summary>
    public Func<Change> Prepare(string path, string content)
    {
        Plain(path);
        if (Directory.Exists(path)) throw new ArgumentException("That is a folder.");
        if (Encoding.UTF8.GetByteCount(content) > Largest) throw new ArgumentException("That content is too large.");
        if (File.Exists(path)) _ = Read(path); // only text is ever overwritten
        var before = Hash(path);
        return () =>
        {
            Resolve(path);
            if (Hash(path) != before) throw new IOException("The file changed after this was prepared, so nothing was written. Ask again.");
            var existed = before.Length > 0; string? backup = null; var bom = false;
            if (existed)
            {
                var old = File.ReadAllBytes(path); bom = old is [0xEF, 0xBB, 0xBF, ..];
                Directory.CreateDirectory(backups);
                backup = Path.Combine(backups, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid().ToString("N")[..6]}-{Path.GetFileName(path)}");
                File.WriteAllBytes(backup, old);
            }
            Put(path, temp => File.WriteAllText(temp, content, new UTF8Encoding(bom)));
            return new(path, before, Hash(path), backup);
        };
    }

    static void Put(string path, Action<string> write)
    {
        var dir = Path.GetDirectoryName(path)!; Directory.CreateDirectory(dir);
        var temp = Path.Combine(dir, $".itachi-{Guid.NewGuid():N}.tmp");
        try { write(temp); File.Move(temp, path, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public static void Undo(Change c)
    {
        if (Hash(c.Path) != c.After) throw new IOException("The file was changed since, so I left it as it is.");
        if (c.Backup == null) File.Delete(c.Path); else Put(c.Path, t => File.Copy(c.Backup, t));
    }

    static readonly string[] Skip = ["node_modules", ".git", "bin", "obj", ".nuget", "__pycache__"];

    /// <summary>Files with this exact name, newest first. Stops after a few seconds.</summary>
    public List<string> Named(string name)
    {
        var found = new List<string>(); var clock = System.Diagnostics.Stopwatch.StartNew();
        var queue = new Queue<(string Dir, int Depth)>(_roots.Where(Directory.Exists).Select(r => (r, 0)));
        var how = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System };
        while (queue.Count > 0 && clock.Elapsed.TotalSeconds < 4)
        {
            var (dir, depth) = queue.Dequeue();
            try
            {
                var file = Path.Combine(dir, name); if (File.Exists(file)) found.Add(file);
                if (depth < 6) foreach (var d in Directory.EnumerateDirectories(dir, "*", how)) if (!Skip.Contains(Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)) queue.Enqueue((d, depth + 1));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return [.. found.Distinct().OrderByDescending(File.GetLastWriteTimeUtc).Take(8)];
    }
}
