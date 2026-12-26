#!/usr/bin/env bash
# ITACHI - etapa 3: voz natural, erros visiveis e progresso. Rode na pasta do projeto: bash aplicar-etapa3.sh
set -euo pipefail
S=src/Itachi.Service
[ -f src/Itachi.Core/Mind/Portuguese.cs ] || { echo "ERRO: rode na pasta raiz do projeto, depois das etapas 1 e 2."; exit 1; }
tmp=$(mktemp -d); trap 'rm -rf "$tmp"' EXIT
FILES="$S/FileTools.cs $S/Voice/Conversation.cs $S/Voice/Audio.cs"
for f in $FILES; do mkdir -p "$tmp/$(dirname $f)"; cp $f "$tmp/$f"; done
troca() {
  NAME="$1" OLD="$2" NEW="$3" MARK="$4" perl -0pi -e '
    BEGIN { $n = 0; $skip = 0 }
    if (index($_, $ENV{MARK}) >= 0) { $skip = 1 } else { $n = s/\Q$ENV{OLD}\E/$ENV{NEW}/ }
    END { if (!$skip && !$n) { print STDERR "ERRO: trecho nao encontrado em $ENV{NAME}. Nada foi alterado.\n"; $? = 1 } }' "$tmp/$1"
}
V=$S/Voice/Conversation.cs
# voz natural para mensagens digitadas
troca $V 'readonly WindowsVoice _last = new();' 'readonly WindowsVoice _last = new(); readonly GeminiVoice _natural; DateTime _warned;' 'readonly GeminiVoice _natural'
troca $V '_asr = new(k.Settings); _local = new(k.Settings);' '_asr = new(k.Settings); _local = new(k.Settings);
        _natural = new(() => k.Secrets.Get("gemini"), () => k.Settings.Get("voice.gemini", "Charon"), () => k.Settings.Get("voice.tts.model", "gemini-3.8-flash-lite-tts"));
        if (sp is Speaker heard) heard.Failed += m => Warn("Não consegui usar o alto-falante: " + m);' '_natural = new('
troca $V 'using var r = c.Register(Hush); await Answer(text, lang, null);' 'using var r = c.Register(Hush); await Answer(text, lang, System.Diagnostics.Stopwatch.StartNew(), natural: true);' 'natural: true'
troca $V 'async Task Answer(string text, string lang, Stopwatch? since)' 'async Task Answer(string text, string lang, Stopwatch? since, bool natural = false)' 'bool natural = false'
troca $V 'foreach (var v in new ITalk[] { _local, _last })' 'foreach (var v in natural && Cloud ? new ITalk[] { _natural, _local, _last } : new ITalk[] { _local, _last })' '{ _natural, _local, _last }'
troca $V 'catch (Exception e) when (e is not OperationCanceledException && !started) { Log.Error("speaking with " + v.Id, e); }' 'catch (Exception e) when (e is not OperationCanceledException) { Log.Error("speaking with " + v.Id, e); if (v == _natural) { _why = e.Message; Warn(e.Message + " Usando a voz deste PC."); } if (started) break; }' 'if (v == _natural) { _why'
# avisos na tela
troca $V '    /// <summary>Says text with the best voice available here' '    /// <summary>Failures are shown, not only logged, but not over and over.</summary>
    void Warn(string text) { if (DateTime.UtcNow - _warned < TimeSpan.FromMinutes(1)) return; _warned = DateTime.UtcNow; k.Show(new("notice", [new Notice(text, "warn")], null, 9)); }

    /// <summary>Says text with the best voice available here' 'void Warn(string text)'
troca $V '// carry on locally and try again later' '// carry on locally and try again later
        if (_why.Length > 0) Warn("A conversa ao vivo do Gemini não conectou: " + _why);' 'ao vivo do Gemini não conectou'
troca $S/Voice/Audio.cs 'public sealed class Speaker(Func<string?> device, Func<double> volume) : ISpeaker
{' 'public sealed class Speaker(Func<string?> device, Func<double> volume) : ISpeaker
{
    public event Action<string>? Failed;' 'event Action<string>? Failed'
troca $S/Voice/Audio.cs 'catch (Exception e) { Log.Error("speaker", e);' 'catch (Exception e) { Log.Error("speaker", e); Failed?.Invoke(e.Message);' 'Failed?.Invoke'
# progresso e velocidade ao programar
F=$S/FileTools.cs
troca $F 'var thought = await k.Cortex.Think(system' 'k.Show(new("notice", [new Notice($"Escrevendo {Path.GetFileName(path)}… vou pedir sua autorização quando terminar.")], null, 20));
                var timer = System.Diagnostics.Stopwatch.StartNew();
                var thought = await k.Cortex.Think(system' 'var timer = System.Diagnostics'
troca $F 'var cut = thought.Text.LastIndexOf' 'Log.Info($"code_write: {timer.ElapsedMilliseconds} ms com {thought.Provider}");
                var cut = thought.Text.LastIndexOf' 'Log.Info($"code_write'
troca $F 'Never type code into an editor with type_text.' 'Never type code into an editor with type_text. For a small change to an existing file, use file_read and file_edit instead: it is much faster.' 'it is much faster'
troca $F 'using Itachi.Core.Guardian;' 'using Itachi.Core.Guardian;
using Itachi.Core.Mind;' 'using Itachi.Core.Mind;'
cat > "$tmp/$S/Voice/GeminiVoice.cs" <<'FIM_GV'
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Itachi.Voice;

/// <summary>
/// Gemini's text to speech, for what ITACHI says outside a live conversation. The audio arrives in pieces,
/// so it starts speaking before the whole sentence is ready.
/// </summary>
public sealed class GeminiVoice(Func<string?> key, Func<string> voice, Func<string> model, HttpMessageHandler? handler = null) : ITalk
{
    readonly HttpClient _http = handler == null ? new() : new(handler);
    DateTime _rest;
    public TimeSpan Patience { get; set; } = TimeSpan.FromSeconds(12);

    public string Id => "gemini-tts";
    public bool Available => key() is { Length: > 0 } && DateTime.UtcNow >= _rest;

    public async IAsyncEnumerable<float[]> Speak(string text, string lang, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken c)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(c);
        limit.CancelAfter(Patience);
        using var reply = await Guard(() => Ask(text, limit.Token), c);
        using var body = await Guard(() => reply.Content.ReadAsStreamAsync(limit.Token), c);
        using var lines = new StreamReader(body);
        var any = false; var odd = Array.Empty<byte>();
        while (true)
        {
            limit.CancelAfter(Patience); // the limit is for silence, not for a long text
            var line = await Guard(() => lines.ReadLineAsync(limit.Token).AsTask(), c);
            if (line == null) break;
            if (!line.StartsWith("data:")) continue;
            foreach (var chunk in Audio(line[5..]))
            {
                var samples = Samples(chunk, ref odd);
                if (samples.Length == 0) continue;
                any = true;
                yield return samples;
            }
        }
        if (!any) throw new InvalidOperationException("O Gemini respondeu sem áudio.");
    }

    // A wait that ran out is a failure to fall back from, not the owner asking for silence.
    static async Task<T> Guard<T>(Func<Task<T>> work, CancellationToken owner)
    {
        try { return await work(); }
        catch (OperationCanceledException) when (!owner.IsCancellationRequested) { throw new TimeoutException("O Gemini demorou demais para responder."); }
    }

    async Task<HttpResponseMessage> Ask(string text, CancellationToken c)
    {
        var body = new JsonObject
        {
            ["contents"] = new JsonArray(new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = text }) }),
            ["generationConfig"] = new JsonObject
            {
                ["responseModalities"] = new JsonArray("AUDIO"),
                ["speechConfig"] = new JsonObject { ["voiceConfig"] = new JsonObject { ["prebuiltVoiceConfig"] = new JsonObject { ["voiceName"] = voice() } } },
            },
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model())}:streamGenerateContent?alt=sse")
        { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        request.Headers.Add("x-goog-api-key", key());
        var reply = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, c);
        if (reply.IsSuccessStatusCode) return reply;
        var status = reply.StatusCode; reply.Dispose();
        // Don't keep knocking on a door that just said no.
        _rest = DateTime.UtcNow.AddMinutes(status == HttpStatusCode.TooManyRequests ? 10 : 2);
        throw new InvalidOperationException(status switch
        {
            HttpStatusCode.TooManyRequests => "A cota de voz do Gemini acabou por enquanto.",
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "O Gemini recusou a chave da API.",
            HttpStatusCode.NotFound => $"O modelo de voz {model()} não está disponível para a sua chave.",
            _ => $"A voz do Gemini falhou (erro {(int)status}).",
        });
    }

    static IEnumerable<byte[]> Audio(string json)
    {
        using var d = JsonDocument.Parse(json);
        if (!d.RootElement.TryGetProperty("candidates", out var all) || all.GetArrayLength() == 0) yield break;
        if (!all[0].TryGetProperty("content", out var content) || !content.TryGetProperty("parts", out var parts)) yield break;
        foreach (var p in parts.EnumerateArray())
            if (p.TryGetProperty("inlineData", out var inline) && inline.TryGetProperty("data", out var data))
                yield return data.GetBytesFromBase64();
    }

    /// <summary>16-bit mono at 24 kHz, with or without a WAV header, to the speaker's samples.</summary>
    static float[] Samples(byte[] chunk, ref byte[] odd)
    {
        var start = 0;
        if (chunk.Length > 12 && chunk.AsSpan(0, 4).SequenceEqual("RIFF"u8))
        {
            var at = chunk.AsSpan().IndexOf("data"u8);
            if (at >= 0) start = at + 8;
        }
        byte[] all = [.. odd, .. chunk.AsSpan(start)];
        var s = new float[all.Length / 2];
        for (var i = 0; i < s.Length; i++) s[i] = BitConverter.ToInt16(all, i * 2) / 32768f;
        odd = all.Length % 2 == 1 ? [all[^1]] : [];
        return s;
    }
}
FIM_GV
cp -r "$tmp/src/." src/
echo "Etapa 3 aplicada. Agora rode: ./dist/app/itachi-cli.exe quit && ./run.sh"
