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
