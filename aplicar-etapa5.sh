#!/usr/bin/env bash
# ITACHI - etapa 5: entender o projeto inteiro e modelo separado para codigo. Rode na pasta do projeto: bash aplicar-etapa5.sh
set -euo pipefail
S=src/Itachi.Service
[ -f $S/DevTools.cs ] || { echo "ERRO: rode na pasta raiz do projeto, depois da etapa 4."; exit 1; }
tmp=$(mktemp -d); trap 'rm -rf "$tmp"' EXIT
FILES="$S/Cloud.cs $S/FileTools.cs $S/Tools.cs $S/Assistant.cs $S/Voice/Conversation.cs src/Itachi.Control/Setup.cs"
for f in $FILES; do mkdir -p "$tmp/$(dirname $f)"; cp $f "$tmp/$f"; done
troca() {
  NAME="$1" OLD="$2" NEW="$3" MARK="$4" perl -0pi -e '
    BEGIN { $n = 0; $skip = 0 }
    if (index($_, $ENV{MARK}) >= 0) { $skip = 1 } else { $n = s/\Q$ENV{OLD}\E/$ENV{NEW}/ }
    END { if (!$skip && !$n) { print STDERR "ERRO: trecho nao encontrado em $ENV{NAME}. Nada foi alterado.\n"; $? = 1 } }' "$tmp/$1"
}
C=$S/Cloud.cs
troca $C 'JsonNode? schema, bool must, CancellationToken c)
    {
        var model = Model(p);' 'JsonNode? schema, bool must, CancellationToken c, string? over = null)
    {
        var model = over ?? Model(p);' 'string? over = null'
troca $C 'if ((int)r.StatusCode is 429 or >= 500) _rest' 'if (over == null && (int)r.StatusCode is 429 or >= 500) _rest' 'over == null && (int)r.StatusCode'
troca $C '    /// <summary>What a refusal means in plain words.' '    /// <summary>The model for writing code. Empty means the same one as for talking.</summary>
    public string? CodeModel => (settings.Get("cloud.code." + Chosen.Id) is { Length: > 0 } m ? m : Chosen.Id == "gemini" ? "gemini-3.8-flash" : null) is { } x && x != Model(Chosen) ? x : null;

    /// <summary>One long answer from the code model. Its limits don'"'"'t put the talking model to rest.</summary>
    public async Task<string> WriteCode(string system, string ask, string model, CancellationToken c)
    {
        var messages = new JsonArray { new JsonObject { ["role"] = "system", ["content"] = system }, new JsonObject { ["role"] = "user", ["content"] = ask } };
        var d = await Chat(Chosen, messages, null, true, 18000, null, false, c, model);
        return d.GetProperty("choices")[0].GetProperty("message").Str("content") ?? "";
    }

    /// <summary>What a refusal means in plain words.' 'Task<string> WriteCode'
F=$S/FileTools.cs
troca $F '    public static List<Tool> For(' '    sealed record Written(string Text, string Provider);

    /// <summary>The code model first; the talking model when it is unavailable or out of quota.</summary>
    static async Task<Written> Author(Kernel k, string system, string ask, CancellationToken c)
    {
        if (k.Cloud.Available && k.Cloud.CodeModel is { } model)
            try { return new(await k.Cloud.WriteCode(system, ask, model, c), model); }
            catch (Exception e) when (!c.IsCancellationRequested)
            {
                Log.Info($"code model {model}: {e.Message}");
                k.Show(new("notice", [new Notice($"O modelo de código ({model}) falhou: {e.Message} Usando o modelo de conversa.", "warn")], null, 12));
            }
        var t = await k.Cortex.Think(system, [("user", ask)], [], true, false, null, c, maxSteps: 0);
        return new(t.Text, t.Provider);
    }

    public static List<Tool> For(' 'sealed record Written'
troca $F 'var thought = await k.Cortex.Think(system, [("user", ask)], [], true, false, null, c, maxSteps: 0);
                Log.Info' 'var related = e.TryGetProperty("related", out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().Take(4).Select(x => x.ToString()).ToList() : [];
                foreach (var item in related)
                {
                    var other = disk.Resolve(item); var text = disk.Read(other);
                    ask += $"\n\nRelated file, for reference only, do not repeat it: {other}\n{(text.Length > 12000 ? text[..12000] : text)}";
                }
                var thought = await Author(k, system, ask, c);
                Log.Info' 'await Author(k, system, ask, c)'
troca $F 'S("everything the owner wants, in detail, with their own requirements") }, "path", "instructions")' 'S("everything the owner wants, in detail, with their own requirements"), related = new { type = "array", items = new { type = "string" }, description = "up to 4 full paths of files this one must agree with" } }, "path", "instructions")' 'related = new'
T=$S/Tools.cs
troca $T 'list.AddRange(DevTools.For(' 'list.AddRange(ProjectTools.For(k, run, Wrap));
        list.AddRange(DevTools.For(' 'ProjectTools.For'
troca $T '"editor_context", "command_output"];' '"editor_context", "command_output", "project_map", "code_search"];' '"project_map", "code_search"'
troca $T '"command_output" => "Reading the result",' '"command_output" => "Reading the result", "project_map" or "code_search" => "Looking through the project",' '"project_map" or'
troca $S/Assistant.cs 'call editor_context first' 'call editor_context first (for questions about the whole project, such as where something is done or how to add a feature, use project_map and code_search, read the files found, and only then answer or change them)' 'use project_map and code_search'
troca $S/Voice/Conversation.cs '            For files, search yourself with file_find' '            For questions about their code project, such as where something is done or adding a feature, use code_search or project_map, then file_read what you found. Never guess about code you have not read. When writing code that depends on other files, pass them to code_write as related.
            For files, search yourself with file_find' 'use code_search or project_map'
troca src/Itachi.Control/Setup.cs '            var acts = new StackPanel { Orientation' '            In(Row("Model for code", id == "gemini" ? "A stronger model used only to write code. Empty means gemini-3.8-flash. Press Enter to save." : "Used only to write code. Empty means the same model as above. Press Enter to save.", Field("Model for code", V("cloud.code." + id, ""), Keep("cloud.code." + id), 260)));
            var acts = new StackPanel { Orientation' '"Model for code"'
cat > "$tmp/src/Itachi.Service/ProjectIndex.cs" <<'FIM_ARQ'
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
FIM_ARQ
cat > "$tmp/src/Itachi.Service/ProjectTools.cs" <<'FIM_ARQ'
using System.Text.Json;
using Itachi.Core;

namespace Itachi.Service;

/// <summary>Finding the way around a whole project.</summary>
public static class ProjectTools
{
    static object S(string d) => new { type = "string", description = d };

    static string Folder(Kernel k, JsonElement e)
    {
        var said = e.Str("folder") is { Length: > 0 } f ? f : EditorBridge.Default.Windows().FirstOrDefault(w => w.Workspace != null)?.Workspace
            ?? throw new ArgumentException("No project is open in VS Code. Ask which folder.");
        var path = new SafeFiles(Files.Roots(k), "").Resolve(said);
        return Directory.Exists(path) ? path : throw new ArgumentException("There is no folder at " + path);
    }

    public static List<Tool> For(Kernel k, Run run, Func<string, string, string> wrap) =>
    [
        new("project_map", "Overview of a whole project: its files and what each defines. Call it for questions about how the project is organised, and before adding a feature. Leave folder empty for the project open in VS Code.",
            new { type = "object", properties = new { folder = S("full path, or empty"), page = new { type = "integer" } } }, (e, c) =>
        {
            var root = Folder(k, e); run.Private = true; var page = (int)(e.Num("page") ?? 1);
            return Task.Run(() => wrap("a project", $"Project: {root}\n{ProjectIndex.Map(root, page)}"), c);
        }),
        new("code_search", "Search every file of a project. Use it to find where something is done, then file_read the best files before answering or changing them. Give several likely code words, in English and in the project's language, e.g. 'login auth password'.",
            new { type = "object", properties = new { query = S("words to look for"), folder = S("full path, or empty for the project open in VS Code") }, required = new[] { "query" } }, (e, c) =>
        {
            var root = Folder(k, e); run.Private = true; var query = e.Str("query") ?? "";
            return Task.Run(() => wrap("a project", $"Project: {root}\n{ProjectIndex.Search(root, query)}"), c);
        }),
    ];
}
FIM_ARQ
cp -r "$tmp/src/." src/
echo "Etapa 5 aplicada. Agora rode: ./dist/app/itachi-cli.exe quit && ./run.sh"
