using Itachi.Core;
using Itachi.Core.Store;

namespace Itachi.Service;

/// <summary>What the agent can do, as the owner sees it: each tool, what it is for, and whether it is on.</summary>
public static class Skills
{
    public const string Setting = "skills.off";
    public static HashSet<string> Off(Settings s) => [.. (s.Get(Setting) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    public static string Group(string tool) => tool switch
    {
        _ when tool.StartsWith("file_") || tool.StartsWith("folder_") => "Files",
        "code_write" or "code_search" or "project_map" or "editor_context" or "editor_file" or "run_command" or "command_output" => "Programming",
        _ when tool.StartsWith("screen_") || tool is "press" or "type_text" or "keys" or "scroll" or "app_open" or "window_manage" => "Screen and apps",
        _ when tool.StartsWith("web_") || tool.StartsWith("news_") || tool.StartsWith("github_") => "Web",
        _ when tool.StartsWith("mail_") || tool.StartsWith("calendar_") || tool.StartsWith("drive_") || tool.StartsWith("videos_") || tool.StartsWith("sheet") => "Connected accounts",
        _ => "Assistant",
    };

    public static object List(Kernel k)
    {
        var off = Off(k.Settings);
        var all = Tools.For(k, k.Assistant, "catalog", "en", new Run(), (_, _) => { }, _ => { }, everything: true);
        return all.DistinctBy(t => t.Name).Select(t => new { name = t.Name, about = t.What, group = Group(t.Name), on = !off.Contains(t.Name) }).OrderBy(t => t.group).ThenBy(t => t.name).ToList();
    }

    public static void Set(Kernel k, string name, bool on)
    {
        if (name.Length is 0 or > 80 || name.Contains(',')) throw new ArgumentException("Unknown skill.");
        var off = Off(k.Settings); if (on) off.Remove(name); else off.Add(name);
        k.Settings.Set(Setting, string.Join(',', off.Order()), Origin.Owner);
    }
}
