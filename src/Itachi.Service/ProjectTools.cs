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
