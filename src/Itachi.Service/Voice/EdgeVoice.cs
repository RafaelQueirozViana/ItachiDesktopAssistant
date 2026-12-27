using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Itachi.Voice;

/// <summary>
/// Microsoft Edge's neural voices: free, no key, online. Microsoft publishes no API for them, so this runs the
/// open source edge-tts package in a small Python helper, which is updated with pip when the service changes.
/// </summary>
public sealed class EdgeVoice(Func<string> voice, Func<string?> python, Func<byte[], CancellationToken, Task<float[]>> decode) : ITalk, IDisposable
{
    public const string Default = "pt-BR-AntonioNeural";
    public const string Install = "py -m pip install --upgrade edge-tts";
    const string Helper = """
        import sys, json, asyncio
        try:
            import edge_tts
        except ImportError:
            edge_tts = None
        out = sys.stdout.buffer
        def reply(head, body=b""):
            out.write(head.encode("utf-8", "replace") + b"\n" + body); out.flush()
        async def main():
            for line in sys.stdin.buffer:
                try:
                    q = json.loads(line.decode("utf-8"))
                    if edge_tts is None:
                        reply("MISSING"); continue
                    audio = bytearray()
                    async for c in edge_tts.Communicate(q["text"], q["voice"]).stream():
                        if c["type"] == "audio":
                            audio += c["data"]
                    reply("OK %d" % len(audio), bytes(audio))
                except Exception as e:
                    reply("ERR " + " ".join(str(e).split())[:200])
        asyncio.run(main())
        """;

    readonly SemaphoreSlim _one = new(1);
    Process? _p; DateTime _rest;
    public TimeSpan Patience { get; set; } = TimeSpan.FromSeconds(15);
    public string Id => "edge";
    public bool Available => DateTime.UtcNow >= _rest && Python() != null;
    public void Reset() => _rest = default;

    /// <summary>The configured Python, or the one on PATH. The Store's empty "python" alias doesn't count.</summary>
    string? Python()
    {
        if (python() is { Length: > 0 } own) return File.Exists(own) ? own : null;
        string[] names = OperatingSystem.IsWindows() ? ["py.exe", "python.exe"] : ["python3", "python"];
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(d => Path.IsPathFullyQualified(d) && !d.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase)).ToList();
        return names.SelectMany(n => dirs.Select(d => Path.Combine(d, n))).FirstOrDefault(File.Exists);
    }

    /// <summary>Sentence by sentence, so the first words come quickly and the next are fetched while these play.</summary>
    public static List<string> Sentences(string text)
    {
        text = Regex.Replace(text, @"https?://\S+", "");
        text = Regex.Replace(text, @"[*_`#>|]+", " ");
        var parts = new List<string>();
        foreach (var s in Regex.Split(text, @"(?<=[.!?…।:;])\s+|\n+").Select(x => Regex.Replace(x, @"\s+", " ").Trim()).Where(x => x.Any(char.IsLetterOrDigit)))
        {
            if (parts.Count > 1 && parts[^1].Length + s.Length < 200) parts[^1] += " " + s;
            else parts.Add(s);
        }
        return parts;
    }

    public async IAsyncEnumerable<float[]> Speak(string text, string lang, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken c)
    {
        var name = lang == "hi" ? "hi-IN-MadhurNeural" : voice();
        var parts = Sentences(text);
        Task<float[]>? next = null;
        for (var i = 0; i < parts.Count; i++)
        {
            var now = next ?? One(parts[i], name, c);
            next = i + 1 < parts.Count ? One(parts[i + 1], name, c) : null;
            _ = next?.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            yield return await now;
        }
    }

    async Task<float[]> One(string text, string name, CancellationToken c) => await decode(await Fetch(text, name, c), c);

    async Task<byte[]> Fetch(string text, string name, CancellationToken c)
    {
        await _one.WaitAsync(c);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(c);
        limit.CancelAfter(Patience);
        var clean = false;
        try
        {
            var p = Running();
            var line = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { text, voice = name }) + "\n");
            await p.StandardInput.BaseStream.WriteAsync(line, limit.Token);
            await p.StandardInput.BaseStream.FlushAsync(limit.Token);
            var output = p.StandardOutput.BaseStream;
            var head = new List<byte>(); var one = new byte[1];
            while (true)
            {
                if (await output.ReadAsync(one, limit.Token) == 0) throw new InvalidOperationException("O auxiliar da voz do Edge parou. Confira se o Python funciona neste PC.");
                if (one[0] == '\n') break;
                head.Add(one[0]);
            }
            var said = Encoding.UTF8.GetString([.. head]).TrimEnd('\r');
            if (said == "MISSING") { clean = true; _rest = DateTime.UtcNow.AddMinutes(5); throw new InvalidOperationException($"Falta o pacote da voz do Edge. Rode no terminal: {Install}"); }
            if (!said.StartsWith("OK ") || !int.TryParse(said[3..], out var length) || length is <= 0 or > 20_000_000)
            {
                clean = true; _rest = DateTime.UtcNow.AddMinutes(1);
                throw new InvalidOperationException($"A voz do Edge falhou{(said.StartsWith("ERR ") ? ": " + said[4..] : "")}. Se continuar, atualize com: {Install}");
            }
            var audio = new byte[length];
            await output.ReadExactlyAsync(audio, limit.Token);
            clean = true;
            return audio;
        }
        catch (OperationCanceledException) when (!c.IsCancellationRequested) { _rest = DateTime.UtcNow.AddMinutes(1); throw new TimeoutException("A voz do Edge demorou demais. Confira sua internet."); }
        catch (System.ComponentModel.Win32Exception e) { _rest = DateTime.UtcNow.AddMinutes(5); throw new InvalidOperationException("Não consegui iniciar o Python: " + e.Message); }
        finally
        {
            if (!clean) Stop(); // a half-read answer would corrupt the next one
            _one.Release();
        }
    }

    Process Running()
    {
        if (_p is { HasExited: false }) return _p;
        var start = new ProcessStartInfo(Python() ?? throw new InvalidOperationException("Instale o Python (python.org) para usar a voz do Edge."))
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add("-u"); start.ArgumentList.Add("-c"); start.ArgumentList.Add(Helper);
        _p?.Dispose();
        _p = Process.Start(start)!;
        _p.ErrorDataReceived += (_, _) => { }; _p.BeginErrorReadLine();
        return _p;
    }

    void Stop()
    {
        try { _p?.Kill(true); } catch (InvalidOperationException) { }
        _p?.Dispose(); _p = null;
    }

    public void Dispose() => Stop();
}
