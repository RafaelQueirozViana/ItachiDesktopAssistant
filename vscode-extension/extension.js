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
