using System.Text;
using System.Text.RegularExpressions;

namespace Itachi.Service;

/// <summary>A quick look over a whole project: what files exist, what they define and where words appear.</summary>
public static class ProjectIndex
{
    static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase) { "node_modules", ".git", "bin", "obj", "dist", "build", "out", ".nuget", ".venv", "venv", "__pycache__", ".next", "target", "coverage", "vendor", "data", "models" };
    static readonly HashSet<string> Code = new(StringComparer.OrdinalIgnoreCase) { ".cs", ".js", ".jsx", ".ts", ".tsx", ".mjs", ".py", ".java", ".kt", ".go", ".rs", ".rb", ".php", ".c", ".h", ".cpp", ".hpp", ".swift", ".dart", ".lua", ".sql", ".html", ".css", ".scss", ".vue", ".svelte", ".json", ".yml", ".yaml", ".toml", ".xml", ".csproj", ".md", ".txt", ".sh" };
    static readonly Regex Symbol = new(@"^\s*(?:(?:export|default|public|internal|protected|private|static|sealed|abstract|partial|async)\s+)*(?:class|interface|record|struct|enum|function|def|fn|func|type)\s+([A-Za-z_]\w*)");
    static readonly Regex Secret = new(@"(api[_-]?key|secret|token|passw(or)?d|connectionstring)[""']?\s*[:=]\s*[""'][^""']{6,}|AIza[\w\-]{20,}|sk-[\w\-]{20,}|gh[pousr]_\w{20,}|-----BEGIN [A-Z ]*PRIVATE KEY", RegexOptions.IgnoreCase);

    public static IEnumerable<string> Files(string root)
    {
        var queue = new Queue<string>(); queue.Enqueue(root); var count = 0; var clock = System.Diagnostics.Stopwatch.StartNew();
        var how = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System | FileAttributes.Hidden };
        while (queue.Count > 0 && count < 3000 && clock.Elapsed.TotalSeconds < 6)
        {
            var dir = queue.Dequeue(); string[] files, folders;
            try { files = Directory.GetFiles(dir, "*", how); folders = Directory.GetDirectories(dir, "*", how); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var f in files.Order(StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(f);
                if (!Code.Contains(Path.GetExtension(f)) || name.StartsWith(".env") || name.EndsWith(".min.js") || name.EndsWith("-lock.json") || new FileInfo(f).Length > 300_000) continue;
                count++; yield return f;
            }
            foreach (var d in folders.Order(StringComparer.OrdinalIgnoreCase)) if (!Skip.Contains(Path.GetFileName(d))) queue.Enqueue(d);
        }
    }

    static string[] Lines(string file)
    {
        try { return File.ReadAllLines(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    static string Name(string root, string file) => Path.GetRelativePath(root, file).Replace('\\', '/');

    /// <summary>Every file with its size and the main things it defines, in pages that fit one tool answer.</summary>
    public static string Map(string root, int page, int size = 6000)
    {
        var pages = new List<StringBuilder> { new() };
        foreach (var f in Files(root))
        {
            var lines = Lines(f);
            var names = lines.Select(l => Symbol.Match(l)).Where(m => m.Success).Select(m => m.Groups[1].Value).Distinct().Take(8);
            var row = $"{Name(root, f)} ({lines.Length}) {string.Join(", ", names)}".TrimEnd() + "\n";
            if (pages[^1].Length + row.Length > size) pages.Add(new());
            pages[^1].Append(row);
        }
        if (pages[0].Length == 0) return "No code or text files here.";
        page = Math.Clamp(page, 1, pages.Count);
        return $"Page {page} of {pages.Count}. Each line: file (lines) definitions.\n{pages[page - 1]}";
    }

    /// <summary>Lines containing any of the words, from the files that match the most of them first.</summary>
    public static string Search(string root, string query, int size = 6000)
    {
        var words = query.Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length > 1).Distinct(StringComparer.OrdinalIgnoreCase).Take(8).ToArray();
        if (words.Length == 0) return "Give one or more words to look for.";
        var found = new List<(int Score, string File, List<(int Weight, string Row)> Rows)>();
        foreach (var f in Files(root))
        {
            var rows = new List<(int, string)>(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var name = Name(root, f);
            var lines = Lines(f);
            for (var i = 0; i < lines.Length; i++)
            {
                var hit = words.Where(w => lines[i].Contains(w, StringComparison.OrdinalIgnoreCase)).ToList();
                if (hit.Count == 0) continue;
                seen.UnionWith(hit);
                var text = Secret.IsMatch(lines[i]) ? "(line with a secret, hidden)" : lines[i].Trim();
                if (text.Length > 160) text = text[..160] + "…";
                rows.Add((hit.Count * 2 + (Symbol.IsMatch(lines[i]) ? 3 : 0), $"  {i + 1}: {text}"));
            }
            var inName = words.Count(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));
            if (rows.Count > 0 || inName > 0) found.Add((seen.Count * 100 + inName * 50 + Math.Min(rows.Count, 40), name, rows));
        }
        if (found.Count == 0) return "Nothing matches. Try other words, such as the English names a programmer would use.";
        var all = new StringBuilder(); var shown = 0;
        foreach (var x in found.OrderByDescending(x => x.Score))
        {
            var block = x.File + "\n" + string.Concat(x.Rows.OrderByDescending(r => r.Weight).Take(5).Select(r => r.Row + "\n"));
            if (all.Length + block.Length > size) break;
            all.Append(block); shown++;
        }
        return $"{found.Count} files match; the best {shown}:\n{all}";
    }
}
