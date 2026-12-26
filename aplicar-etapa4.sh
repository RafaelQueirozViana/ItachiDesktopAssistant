#!/usr/bin/env bash
# ITACHI - etapa 4: VS Code, diferenca antes de aprovar e comandos. Rode na pasta do projeto: bash aplicar-etapa4.sh
set -euo pipefail
S=src/Itachi.Service; G=src/Itachi.Core/Guardian/Guardian.cs
[ -f $S/Voice/GeminiVoice.cs ] || { echo "ERRO: rode na pasta raiz do projeto, depois das etapas 1 a 3."; exit 1; }
tmp=$(mktemp -d); trap 'rm -rf "$tmp"' EXIT
for f in $G $S/FileTools.cs $S/Tools.cs $S/Assistant.cs; do mkdir -p "$tmp/$(dirname $f)"; cp $f "$tmp/$f"; done
troca() {
  NAME="$1" OLD="$2" NEW="$3" MARK="$4" perl -0pi -e '
    BEGIN { $n = 0; $skip = 0 }
    if (index($_, $ENV{MARK}) >= 0) { $skip = 1 } else { $n = s/\Q$ENV{OLD}\E/$ENV{NEW}/ }
    END { if (!$skip && !$n) { print STDERR "ERRO: trecho nao encontrado em $ENV{NAME}. Nada foi alterado.\n"; $? = 1 } }' "$tmp/$1"
}
# permissao para rodar comandos: sempre pede aprovacao
troca $G 'new("files.write", Risk.Consequential, "create or move files"),' 'new("files.write", Risk.Consequential, "create or move files"), new("code.run", Risk.Irreversible, "run a developer command"),' '"code.run"'
F=$S/FileTools.cs
troca $F 'var apply = disk.Prepare(path, content); SafeFiles.Change? done = null;' 'var editor = EditorBridge.Default; editor.EnsureSaved(path);
            var apply = disk.Prepare(path, content); SafeFiles.Change? done = null; editor.Propose(path, content);' 'editor.Propose'
troca $F '_ => { done = apply();' '_ => { editor.EnsureSaved(path); done = apply();' 'EnsureSaved(path); done'
T=$S/Tools.cs
troca $T 'list.AddRange(FileTools.For(' 'list.AddRange(DevTools.For(k, run, (cap, args, summary, f, c, undo) => Act(cap, args, summary, f, c, undo), Wrap));
        list.AddRange(FileTools.For(' 'DevTools.For'
troca $T '"file_read", "file_list", "editor_file"];' '"file_read", "file_list", "editor_file", "editor_context", "command_output"];' '"editor_context", "command_output"'
troca $T '"code_write" => "Writing the code",' '"code_write" => "Writing the code", "editor_context" => "Looking at VS Code", "run_command" => "Preparing the command", "command_output" => "Reading the result",' '"run_command" =>'
troca $S/Assistant.cs 'For "this file", call editor_file first.' 'For "this file", the selection or an error in the code, call editor_context first, and editor_file only if it finds nothing. To test or build, use run_command, and after it was approved read command_output before saying what happened.' 'call editor_context first'
mkdir -p "$(dirname "$tmp/src/Itachi.Service/EditorBridge.cs")"
cat > "$tmp/src/Itachi.Service/EditorBridge.cs" <<'FIM_ARQ'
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
    public bool Propose(string path, string content)
    {
        var w = Windows().FirstOrDefault(); if (w == null) return false;
        try
        {
            var all = Path.Combine(home, "proposals"); Directory.CreateDirectory(all);
            foreach (var old in Directory.GetDirectories(all)) if (Directory.GetCreationTimeUtc(old) < DateTime.UtcNow.AddHours(-2)) Directory.Delete(old, true);
            var dir = Path.Combine(all, Guid.NewGuid().ToString("N")); var name = Path.GetFileName(path);
            var before = Path.Combine(dir, "atual", name); var after = Path.Combine(dir, "proposta", name);
            Directory.CreateDirectory(Path.GetDirectoryName(before)!); Directory.CreateDirectory(Path.GetDirectoryName(after)!);
            System.IO.File.WriteAllText(before, System.IO.File.Exists(path) ? System.IO.File.ReadAllText(path) : "");
            System.IO.File.WriteAllText(after, content);
            System.IO.File.WriteAllText(Path.Combine(home, "diff.json"), JsonSerializer.Serialize(new { pid = w.Pid, before, after, title = $"ITACHI: {name} (atual ↔ proposta)" }, Web));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
FIM_ARQ
mkdir -p "$(dirname "$tmp/src/Itachi.Service/Command.cs")"
cat > "$tmp/src/Itachi.Service/Command.cs" <<'FIM_ARQ'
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
FIM_ARQ
mkdir -p "$(dirname "$tmp/src/Itachi.Service/DevTools.cs")"
cat > "$tmp/src/Itachi.Service/DevTools.cs" <<'FIM_ARQ'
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
        new("editor_context", "What the owner has open in VS Code: the file, the selected text, the cursor line and the errors. Call it first for 'this file', 'this code', 'the selection' or 'this error'.", new { type = "object", properties = new { } }, (_, _) =>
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
FIM_ARQ
mkdir -p "$(dirname "$tmp/vscode-extension/package.json")"
cat > "$tmp/vscode-extension/package.json" <<'FIM_ARQ'
{
  "name": "itachi-bridge",
  "displayName": "ITACHI Bridge",
  "description": "Tells ITACHI which file and selection you are on, and shows its changes as a diff.",
  "version": "0.1.0",
  "publisher": "itachi",
  "license": "MIT",
  "repository": { "type": "git", "url": "https://github.com/RafaelQueirozViana/ItachiDesktopAssistant" },
  "engines": { "vscode": "^1.80.0" },
  "activationEvents": ["onStartupFinished"],
  "main": "./extension.js",
  "extensionKind": ["ui"]
}
FIM_ARQ
mkdir -p "$(dirname "$tmp/vscode-extension/extension.js")"
cat > "$tmp/vscode-extension/extension.js" <<'FIM_ARQ'
// Local only: it exchanges small files with ITACHI. No network, no ports.
const vscode = require('vscode');
const fs = require('fs');
const path = require('path');

const home = path.join(process.env.LOCALAPPDATA || require('os').tmpdir(), 'ItachiVSCode');
const mine = path.join(home, `window-${process.pid}.json`);
const request = path.join(home, 'diff.json');
const proposals = path.join(home, 'proposals') + path.sep;
let editor, focusedAt = 0, seen = 0, timers = [];

function write() {
  try {
    const doc = editor && editor.document;
    const local = doc && doc.uri.scheme === 'file';
    const secret = local && /(^|[\\/])(\.env[^\\/]*|id_rsa[^\\/]*|[^\\/]*\.(pem|key|pfx|p12|kdbx))$/i.test(doc.fileName);
    const sel = editor && editor.selection;
    const info = {
      pid: process.pid,
      at: Date.now(),
      focusedAt,
      file: local ? doc.fileName : null,
      workspace: vscode.workspace.workspaceFolders?.[0]?.uri.fsPath ?? null,
      selection: local && !secret && !sel.isEmpty ? doc.getText(sel).slice(0, 6000) : null,
      line: local ? sel.active.line + 1 : null,
      errors: local && !secret ? vscode.languages.getDiagnostics(doc.uri)
        .filter(d => d.severity === vscode.DiagnosticSeverity.Error).slice(0, 15)
        .map(d => `line ${d.range.start.line + 1}: ${d.message.slice(0, 250)}`) : [],
      dirty: vscode.workspace.textDocuments.filter(d => d.isDirty && d.uri.scheme === 'file').map(d => d.fileName),
    };
    fs.mkdirSync(home, { recursive: true });
    fs.writeFileSync(mine, JSON.stringify(info));
  } catch (e) { console.error('ITACHI bridge', e); }
}

async function showDiff() {
  try {
    const stat = fs.statSync(request);
    if (stat.mtimeMs <= seen) return;
    const r = JSON.parse(fs.readFileSync(request, 'utf8'));
    seen = stat.mtimeMs;
    const inside = p => path.resolve(p).startsWith(proposals);
    if (r.pid !== process.pid || !inside(r.before) || !inside(r.after)) return;
    await vscode.commands.executeCommand('vscode.diff', vscode.Uri.file(r.before), vscode.Uri.file(r.after), r.title, { preview: true, preserveFocus: true });
  } catch (e) { if (e.code !== 'ENOENT') console.error('ITACHI bridge', e); }
}

function activate(context) {
  // The proposal shown in a diff must not replace the file being worked on.
  const keep = e => { if (e && !(e.document.uri.scheme === 'file' && e.document.fileName.startsWith(proposals))) editor = e; write(); };
  seen = Date.now();
  if (vscode.window.state.focused) focusedAt = Date.now();
  keep(vscode.window.activeTextEditor);
  context.subscriptions.push(
    vscode.window.onDidChangeActiveTextEditor(keep),
    vscode.window.onDidChangeTextEditorSelection(e => keep(e.textEditor)),
    vscode.window.onDidChangeWindowState(s => { if (s.focused) focusedAt = Date.now(); write(); }),
    vscode.workspace.onDidChangeTextDocument(write),
    vscode.workspace.onDidSaveTextDocument(write),
    vscode.languages.onDidChangeDiagnostics(write),
  );
  timers = [setInterval(write, 4000), setInterval(showDiff, 700)];
}

function deactivate() {
  timers.forEach(clearInterval);
  try { fs.unlinkSync(mine); } catch { }
}

module.exports = { activate, deactivate };
FIM_ARQ
base64 -d > "$tmp/vscode-extension/itachi-bridge.vsix" <<'FIM_VSIX'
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
SwUGAAAAAAQABAANAQAAvwoAAAAA
FIM_VSIX
cp -r "$tmp/src/." src/
mkdir -p vscode-extension && cp -r "$tmp/vscode-extension/." vscode-extension/
if command -v code >/dev/null 2>&1 && code --install-extension vscode-extension/itachi-bridge.vsix --force; then
  echo "Extensao instalada. No VS Code: Ctrl+Shift+P > Developer: Reload Window."
else
  echo "Instale a extensao pelo VS Code: Ctrl+Shift+P > Extensions: Install from VSIX > vscode-extension/itachi-bridge.vsix"
fi
echo "Etapa 4 aplicada. Agora rode: ./dist/app/itachi-cli.exe quit && ./run.sh"
