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

    public void Reset() => _rest = default;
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
