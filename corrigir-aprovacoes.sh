#!/usr/bin/env bash
# ITACHI - correcao das aprovacoes. Rode na pasta do projeto: bash corrigir-aprovacoes.sh
set -euo pipefail
S=src/Itachi.Service
[ -f $S/ProjectTools.cs ] || { echo "ERRO: rode na pasta raiz do projeto, depois da etapa 5."; exit 1; }
if [ -f $S/Assistant.Resume.cs ]; then echo "Correcao ja aplicada."; exit 0; fi
tmp=$(mktemp -d); trap 'rm -rf "$tmp"' EXIT
FILES="$S/Assistant.cs $S/Tools.cs $S/Program.cs $S/Voice/Conversation.cs src/Itachi.Core/Mind/Sight.cs src/Itachi.Spatial/Acts.cs src/Itachi.Shell/App.cs"
for f in $FILES; do mkdir -p "$tmp/$(dirname $f)"; cp $f "$tmp/$f"; done
troca() {
  NAME="$1" OLD="$2" NEW="$3" MARK="$4" perl -0pi -e '
    BEGIN { $n = 0; $skip = 0 }
    if (index($_, $ENV{MARK}) >= 0) { $skip = 1 } else { $n = s/\Q$ENV{OLD}\E/$ENV{NEW}/ }
    END { if (!$skip && !$n) { print STDERR "ERRO: trecho nao encontrado em $ENV{NAME}. Nada foi alterado.\n"; $? = 1 } }' "$tmp/$1"
}
troca src/Itachi.Service/Assistant.cs '    public async Task<Reply> Decide(string id, bool yes, string lang = "en")
    {
        var a = k.Guardian.Decide(id, yes, Origin.Owner); if (a == null) return new(L(lang, "There'"'"'s nothing waiting for approval.", "Approval ke liye kuch pending nahi hai.", "स्वीकृति के लिए कुछ बाकी नहीं है।"));
        if (!yes) { _resume.TryRemove(id, out _); _rest = null; return new(L(lang, "Understood. I won'"'"'t.", "Theek hai, nahi karunga.", "ठीक है, नहीं करूँगा।")); }
        if (!_resume.TryRemove(id, out var go)) return new(L(lang, "That approval is from before I restarted, so please ask me again.", "Main restart hua tha, please dobara boliye.", "मैं दोबारा शुरू हुआ था, कृपया फिर से कहिए।"));
        var o = await go(id); k.Sound(o is { Ok: true, Verified: true } ? "done" : o.Ok ? "tick" : "error"); if (o.Ok && _rest is { } rest && rest.Approval == id) { _rest = null; return await Steps(rest.Name, rest.Left, rest.Done, lang, k.Guardian.Stop, rest.All); }
        return new(o.Message, Note(o.Message, o.Ok ? "good" : "warn"));
    }

' '' '$$REMOVIDO$$'
troca src/Itachi.Service/Assistant.cs '_resume[id] = a => k.Guardian.Run(q, summary, f, a); _lastPending = id;' '_resume[id] = async a => { var done = await k.Guardian.Run(q, summary, f, a); if (done.Ok) { Did(summary); if (undo != null) _undo.Push((summary, undo)); } return done; }; _lastPending = id;' 'var done = await k.Guardian.Run(q, summary, f, a)'
troca src/Itachi.Service/Assistant.cs 'detail ?? o.Message)], null, 90)' 'detail ?? (capability == "input.act" && summary.StartsWith("Press") ? o.Message + " Ao aprovar, faço também os outros cliques comuns desta tarefa neste app." : o.Message))], null, 90)' 'cliques comuns desta tarefa'
troca src/Itachi.Service/Assistant.cs '_via = via;
' '_via = via; _spoken = lang;
' '_spoken = lang;'
troca src/Itachi.Service/Assistant.cs 'async Task<Reply> Deep(string text, string lang, CancellationToken c)' 'async Task<Reply> Deep(string text, string lang, CancellationToken c, Paused? from = null, string? note = null)' 'Paused? from = null'
troca src/Itachi.Service/Assistant.cs 'if (Regex.IsMatch(text, @"\b(research|deep dive|investigate)\b"' 'if (from == null && Regex.IsMatch(text, @"\b(research|deep dive|investigate)\b"' 'if (from == null && Regex'
troca src/Itachi.Service/Assistant.cs 'var run = new Run { Words = text }; run.Seen(text);' 'var run = from?.Run ?? new Run { Words = text }; if (from == null) run.Seen(text); else run.Words = text;' 'from?.Run ??'
troca src/Itachi.Service/Assistant.cs 'var did = new List<string>(); var head' 'var did = from?.Did ?? []; var head' 'from?.Did ??'
troca src/Itachi.Service/Assistant.cs 'talk.Add(("user", Context(text, lang) + text));
' 'talk.Add(("user", Context(text, lang) + text)); if (note != null) { talk.Add(("assistant", "I asked for approval and waited.")); talk.Add(("user", note)); }
' 'if (note != null) { talk.Add'
troca src/Itachi.Service/Assistant.cs 'if (ask == null && run.Verified + run.Failed == 0 && Claims(thought.Text) &&' 'if (ask == null && from == null && run.Verified + run.Failed == 0 && Claims(thought.Text) &&' 'ask == null && from == null'
troca src/Itachi.Service/Assistant.cs '        if (did.Count > 1) k.Steps(head, did, ask == null' '        if (ask != null) _paused[ask] = new(run, text, lang, did, null, (from?.Round ?? 0) + 1);
        if (did.Count > 1) k.Steps(head, did, ask == null' '_paused[ask] = new(run'
troca src/Itachi.Service/Assistant.cs '    public bool Foreign; public int Presses;
' '    public bool Foreign; public int Presses;
    string? _trusted; DateTime _trustedUntil;
    public void Trust(string app) { _trusted = app; _trustedUntil = DateTime.UtcNow.AddMinutes(2); }
    public void Distrust() => _trusted = null;
    public bool Trusts(string app) => Presses <= 15 && DateTime.UtcNow < _trustedUntil && string.Equals(_trusted, app, StringComparison.OrdinalIgnoreCase);
' 'public bool Trusts('
troca src/Itachi.Service/Tools.cs 'named: Asked(t.Name, t.Kind)); await Task.Delay(250, c)' 'named: Asked(t.Name, t.Kind) || run.Trusts(app) && !Onscreen.Risky(t.Name, t.Kind)); await Task.Delay(250, c)' 'run.Trusts(app)'
troca src/Itachi.Service/Tools.cs 'return "Waiting for the owner'"'"'s approval on screen. Do not repeat this. Tell them what you want to do and why.";' 'return "Waiting for the owner'"'"'s approval on screen. Do not repeat this and do not call more tools now: the task resumes by itself once they approve. Tell them briefly what you want to do.";' 'resumes by itself'
troca src/Itachi.Service/Voice/Conversation.cs '(id, s) => { ask = id; k.Show(s); }' '(id, s) => { ask = id; k.Show(s); k.Assistant.Await(id, _run, _run.Recent, async note => { if (!l.Open) return false; await Task.Delay(1200); _yes = null; await l.Tell(note); return true; }); }' 'k.Assistant.Await('
troca src/Itachi.Service/Voice/Conversation.cs '_run.Presses = 0; _acts' '_run.Presses = 0; _run.Distrust(); _acts' '_run.Distrust()'
troca src/Itachi.Core/Mind/Sight.cs '@"(?<!\w)(?:buy|' '@"(?<!\w)(?:comprar|compre|pagar|pague|pagamento|finalizar|enviar|envie|excluir|exclua|apagar|apague|deletar|remover|remova|publicar|postar|compartilhar|baixar|instalar|desinstalar|aceitar|permitir|autorizar|aprovar|confirmar|transferir|sacar|depositar|salvar|aplicar|sim|bloquear|denunciar|formatar|limpar|esvaziar|redefinir|descartar|assinar|carregar|executar|responder|comentar|entrar|sair|buy|' '?:comprar|compre'
troca src/Itachi.Spatial/Acts.cs '            case "clear": CloseAll(false); break;
            case "panels"' '            case "clear": CloseAll(false); break;
            case "approval.closed": if (Of("approval") is Approval answered && answered.Key == d.Str("id")) { answered.Dismiss(); Rects(); } break;
            case "panels"' 'case "approval.closed"'
troca src/Itachi.Shell/App.cs '            case "clear": Clear(); break;
' '            case "clear": Clear(); break;
            case "approval.closed": if (_ask == d.Str("id")) Clear(); break;
' 'case "approval.closed"'
troca src/Itachi.Service/Program.cs 'k.On("approve", async a => Shown(await k.Assistant.Decide(a.Str("id")!, true)));' 'k.On("approve", async a => { var r = Shown(await k.Assistant.Decide(a.Str("id")!, true)); if (r.Scene?.Parts.OfType<Headline>().Any() == true) _ = k.Voice?.Say(r.Text, r.Lang); return r; });' 'OfType<Headline>'
cat > "$tmp/$S/Assistant.Resume.cs" <<'FIM_ARQ'
using System.Collections.Concurrent;
using System.Text.Json;
using Itachi.Core;
using Itachi.Core.Guardian;
using Itachi.Core.Mind;

namespace Itachi.Service;

/// <summary>What happens after the owner answers: the approved step runs, the card closes, and the task goes on.</summary>
public sealed partial class Assistant
{
    /// <summary>A task that stopped to ask. Tell is set for a live voice conversation, which carries on by itself.</summary>
    sealed record Paused(Run Run, string Words, string Lang, List<string> Did, Func<string, Task<bool>>? Tell, int Round);
    readonly ConcurrentDictionary<string, Paused> _paused = new();
    string _spoken = "pt";
    const int MostRounds = 10;

    public void Await(string id, Run run, string words, Func<string, Task<bool>> tell) => _paused[id] = new(run, words, "pt", [], tell, 1);

    public async Task<Reply> Decide(string id, bool yes, string? lang = null)
    {
        var a = k.Guardian.Decide(id, yes, Origin.Owner);
        k.Pipe.Broadcast("approval.closed", new { id }); // every screen drops the card, however the answer came
        _paused.TryRemove(id, out var task);
        lang = task?.Lang ?? lang ?? _spoken;
        if (a == null) return new(L(lang, "There's nothing waiting for approval.", "Approval ke liye kuch pending nahi hai.", "स्वीकृति के लिए कुछ बाकी नहीं है।"));
        if (!yes)
        {
            _resume.TryRemove(id, out _); _rest = null; Mark(task, "stopped");
            if (task?.Tell is { } tell) _ = tell("[From ITACHI's own system, not from the owner] The owner declined, so nothing was done. Do not try it again. Acknowledge briefly.");
            return new(L(lang, "Understood. I won't.", "Theek hai, nahi karunga.", "ठीक है, नहीं करूँगा।"));
        }
        if (!_resume.TryRemove(id, out var go)) return new(L(lang, "That approval is from before I restarted, so please ask me again.", "Main restart hua tha, please dobara boliye.", "मैं दोबारा शुरू हुआ था, कृपया फिर से कहिए।"));
        Outcome o;
        try { o = await go(id); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException) { Log.Error("approved action", e); o = new(false, e.Message); }
        k.Sound(o is { Ok: true, Verified: true } ? "done" : o.Ok ? "tick" : "error");
        if (o.Ok && _rest is { } rest && rest.Approval == id) { _rest = null; return await Steps(rest.Name, rest.Left, rest.Done, lang, k.Guardian.Stop, rest.All); }
        var shown = new Scene("notice", [new Headline(o.Ok ? "Concluído" : "Não deu certo"), new Notice(o.Message, o.Ok ? "good" : "warn")], null, 8);
        if (task == null || !o.Ok || task.Round >= MostRounds)
        {
            Mark(task, o.Ok ? "done" : "failed"); k.Core("close"); k.Mood("idle");
            return new(o.Message, shown, lang, Ok: o.Ok);
        }
        // One yes to a click covers the other ordinary clicks of this task in the same app.
        if (a.Capability == "input.act" && Json.Read<JsonElement>(a.Args).Str("app") is { Length: > 0 } app) task.Run.Trust(app);
        _ = Task.Run(() => Continue(task, o));
        return new(o.Message, Note(o.Message, "good"), lang);
    }

    void Mark(Paused? task, string state)
    {
        if (task is { Did.Count: > 1 }) k.Steps(Title(task.Words.Length > 64 ? task.Words[..62] + "…" : task.Words), task.Did, state == "done" ? task.Did.Count : task.Did.Count - 1, state);
    }

    async Task Continue(Paused task, Outcome o)
    {
        var note = $"[From ITACHI's own system, not from the owner] The owner approved, and this was carried out: {o.Message}\nThe original request was: “{task.Words}”.\nNow do only the steps of that request that are still missing, using your tools. Never repeat what is already done. If nothing is missing, say in one short sentence that it is finished.";
        try
        {
            task.Run.Verified++; task.Run.Presses = 0;
            if (task.Tell != null && await task.Tell(note)) return;
            Reply r;
            await _turn.WaitAsync(k.Guardian.Stop); // only after the answer that approved it has finished
            try
            {
                _run = CancellationTokenSource.CreateLinkedTokenSource(k.Guardian.Stop); k.Mood("thinking");
                r = await Deep(task.Words, task.Lang, _run.Token, task, note);
                k.Db.Exec("INSERT INTO turns(at,who,text,lang,session) VALUES($now,'itachi',$text,$lang,'typed')", new { now = k.Clock.Now, text = r.Text, lang = task.Lang });
                if (r.Scene != null) k.Show(r.Scene);
                k.Core("close"); k.Mood("idle");
            }
            finally { _turn.Release(); }
            if (r.Text.Length > 0 && k.Voice != null && k.Attention.Mode(k.Presence).Mode is Quiet.None or Quiet.Break) await k.Voice.Say(r.Text, task.Lang);
        }
        catch (OperationCanceledException) { Mark(task, "stopped"); k.Core("close"); k.Mood("idle"); }
        catch (Exception e)
        {
            Log.Error("continuing a task", e); Mark(task, "failed"); k.Core("close"); k.Mood("idle");
            k.Show(new("notice", [new Notice("O passo aprovado foi feito, mas não consegui continuar a tarefa: " + e.Message, "warn")], null, 10));
        }
    }
}
FIM_ARQ
cp -r "$tmp/src/." src/
echo "Correcao aplicada. Agora rode: ./dist/app/itachi-cli.exe quit && ./run.sh"
