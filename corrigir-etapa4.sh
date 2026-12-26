#!/usr/bin/env bash
# ITACHI - correcao da etapa 4: trecho selecionado no VS Code. Rode na pasta do projeto: bash corrigir-etapa4.sh
set -euo pipefail
S=src/Itachi.Service
[ -f $S/DevTools.cs ] || { echo "ERRO: rode na pasta raiz do projeto, depois da etapa 4."; exit 1; }
tmp=$(mktemp -d); trap 'rm -rf "$tmp"' EXIT
for f in $S/Voice/Conversation.cs $S/DevTools.cs; do mkdir -p "$tmp/$(dirname $f)"; cp $f "$tmp/$f"; done
troca() {
  NAME="$1" OLD="$2" NEW="$3" MARK="$4" perl -0pi -e '
    BEGIN { $n = 0; $skip = 0 }
    if (index($_, $ENV{MARK}) >= 0) { $skip = 1 } else { $n = s/\Q$ENV{OLD}\E/$ENV{NEW}/ }
    END { if (!$skip && !$n) { print STDERR "ERRO: trecho nao encontrado em $ENV{NAME}. Nada foi alterado.\n"; $? = 1 } }' "$tmp/$1"
}
troca $S/Voice/Conversation.cs 'For files, search yourself with file_find' 'When they speak of "this excerpt", "this code", "this file", "the selection" or "this error" (in Portuguese "esse trecho", "esse código", "esse arquivo", "esse erro"), call editor_context at once. They have selected it in VS Code, so never ask which one before calling it. To change it, use file_edit with the selected text as the old passage, or code_write.
            For files, search yourself with file_find' 'call editor_context at once'
troca $S/DevTools.cs "Call it first for 'this file', 'this code', 'the selection' or 'this error'." "Call it first, without asking which one, for 'this file', 'this code', 'this excerpt', 'the selection', 'this error', 'esse trecho', 'esse código' or 'esse erro'." 'esse trecho'
mkdir -p vscode-extension
cat > "$tmp/extension.js" <<'FIM_JS'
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
  // Output panels, the terminal and the proposals must not replace the file being worked on.
  const keep = e => { if (e && e.document.uri.scheme === 'file' && !e.document.fileName.startsWith(proposals)) editor = e; write(); };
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
FIM_JS
cat > "$tmp/package.json" <<'FIM_PK'
{
  "name": "itachi-bridge",
  "displayName": "ITACHI Bridge",
  "description": "Tells ITACHI which file and selection you are on, and shows its changes as a diff.",
  "version": "0.1.1",
  "publisher": "itachi",
  "license": "MIT",
  "repository": { "type": "git", "url": "https://github.com/RafaelQueirozViana/ItachiDesktopAssistant" },
  "engines": { "vscode": "^1.80.0" },
  "activationEvents": ["onStartupFinished"],
  "main": "./extension.js",
  "extensionKind": ["ui"]
}
FIM_PK
base64 -d > "$tmp/itachi-bridge.vsix" <<'FIM_VSIX'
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
FIM_VSIX
cp -r "$tmp/src/." src/
cp "$tmp/extension.js" "$tmp/package.json" "$tmp/itachi-bridge.vsix" vscode-extension/
if command -v code >/dev/null 2>&1 && code --install-extension vscode-extension/itachi-bridge.vsix --force; then
  echo "Extensao atualizada. No VS Code: Ctrl+Shift+P > Developer: Reload Window."
else
  echo "Instale pelo VS Code: Ctrl+Shift+P > Extensions: Install from VSIX > vscode-extension/itachi-bridge.vsix"
fi
echo "Agora rode: ./dist/app/itachi-cli.exe quit && ./run.sh"
