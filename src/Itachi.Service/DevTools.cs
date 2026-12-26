using System.Text.Json;
using Itachi.Core;
using Itachi.Core.Guardian;

namespace Itachi.Service;

/// <summary>Seeing what is open in VS Code, and running developer commands, each one approved.</summary>
public static class DevTools
{
    static string _last = "No command has been run yet.";

    public static List<Tool> For(Kernel k, Run run, FileTools.Gate act, Func<string, string, string> wrap) =>
    [
        new("editor_context", "What the owner has open in VS Code: the file, the selected text, the cursor line and the errors. Call it first, without asking which one, for 'this file', 'this code', 'this excerpt', 'the selection', 'this error', 'esse trecho', 'esse código' or 'esse erro'.", new { type = "object", properties = new { } }, (_, _) =>
        {
            run.Private = true;
            var w = EditorBridge.Default.Windows().FirstOrDefault(x => x.File != null);
            if (w == null) return Task.FromResult("The VS Code extension reports no open file. Use editor_file, or ask for the path.");
            var unsaved = w.Dirty?.Contains(w.File) == true ? "It has UNSAVED changes: ask the owner to save before you read or change it." : "Saved.";
            return Task.FromResult(wrap("VS Code", $"File: {w.File}\nProject folder: {w.Workspace}\nCursor line: {w.Line}\n{unsaved}\nErrors:\n{string.Join("\n", w.Errors ?? [])}\nSelected text:\n{w.Selection ?? "(nothing)"}"));
        }),
        new("run_command", "Run one developer command in a project folder, such as tests or a build. The owner approves each one. No shell syntax. It is stopped after 90 seconds, so never start servers or watchers.",
            new { type = "object", properties = new { program = new { type = "string", @enum = Command.Programs }, args = new { type = "array", items = new { type = "string" } }, folder = new { type = "string", description = "full path of the project folder" } }, required = new[] { "program", "args", "folder" } }, (e, c) =>
        {
            var program = e.Str("program") ?? "";
            var args = e.TryGetProperty("args", out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray().Select(x => x.ToString()).ToList() : [];
            var shown = Command.Check(program, args);
            var folder = new SafeFiles(Files.Roots(k), "").Resolve(e.Str("folder") ?? "");
            if (!Directory.Exists(folder)) throw new ArgumentException("There is no folder at " + folder);
            return act("code.run", new { program, args, folder }, $"Run “{shown}” in {folder}", async x =>
            {
                var r = await Command.Run(program, args, folder, TimeSpan.FromSeconds(90), x);
                _last = $"{shown} in {folder}\nExit code: {r.Code}{(r.TimedOut ? " (stopped after 90 seconds)" : "")}\n{r.Output}";
                var tail = r.Output.Length > 250 ? "…" + r.Output[^250..] : r.Output;
                return new Outcome(r.Code == 0, r.Code == 0 ? $"“{shown}” finished without errors." : $"“{shown}” failed{(r.TimedOut ? " after 90 seconds" : "")}. {tail}", true);
            }, c, null);
        }),
        new("command_output", "The full output of the last command that ran. Call it after an approved command, to explain or fix what it reported.", new { type = "object", properties = new { } }, (_, _) =>
        {
            run.Private = true;
            return Task.FromResult(wrap("a program's output", _last.Length > 6500 ? _last[..300] + "\n…\n" + _last[^6000..] : _last));
        }),
    ];
}
