using Itachi.Core;
using Itachi.Service;
using Itachi.Voice;

namespace Itachi.Tests;

/// <summary>The Edge voice and the choice between voices. The helper runs for real, against a stand-in edge_tts.</summary>
public sealed class VoiceTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "itachi-voice-" + Guid.NewGuid().ToString("n"));
    readonly string? _before = Environment.GetEnvironmentVariable("PYTHONPATH");

    public VoiceTests()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "edge_tts.py"), """
            class Communicate:
                def __init__(self, text, voice):
                    self.text, self.voice = text, voice
                async def stream(self):
                    if "falha" in self.text:
                        raise RuntimeError("403 refused")
                    yield {"type": "audio", "data": (self.voice + "|" + self.text).encode("utf-8")}
            """);
        Environment.SetEnvironmentVariable("PYTHONPATH", _dir);
    }
    public void Dispose() { Environment.SetEnvironmentVariable("PYTHONPATH", _before); try { Directory.Delete(_dir, true); } catch (IOException) { } }

    static EdgeVoice Voice(List<string> heard) => new(() => "pt-BR-AntonioNeural", () => null, (mp3, _) => { heard.Add(System.Text.Encoding.UTF8.GetString(mp3)); return Task.FromResult(new[] { .5f }); });
    static async Task<int> Say(EdgeVoice v, string text) { var n = 0; await foreach (var s in v.Speak(text, "pt", default)) n += s.Length; return n; }

    [Fact]
    public async Task Each_sentence_is_spoken_in_order_with_the_chosen_voice()
    {
        var heard = new List<string>(); using var v = Voice(heard);
        Assert.Equal(2, await Say(v, "Olá, senhor. Os sistemas estão prontos! **Algo** mais?"));
        Assert.Equal("pt-BR-AntonioNeural|Olá, senhor.", heard[0]); Assert.DoesNotContain("*", string.Join("", heard));
    }

    [Fact]
    public async Task A_refusal_says_how_to_update_and_the_voice_rests()
    {
        using var v = Voice([]);
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => Say(v, "isto falha"));
        Assert.Contains("pip install", e.Message); Assert.False(v.Available); v.Reset(); Assert.Equal(1, await Say(v, "De volta."));
    }

    [Fact]
    public void Gemini_is_the_default_and_an_offline_choice_stays_offline()
    {
        using var k = new Kernel(Path.Combine(_dir, "data"));
        Assert.Equal("gemini", Conversation.Engine(k.Settings));
        k.Settings.Set("voice.provider", "local", Origin.Owner); Assert.Equal("kokoro", Conversation.Engine(k.Settings));
        k.Settings.Set("voice.engine", "edge", Origin.Owner); Assert.Equal("edge", Conversation.Engine(k.Settings));
    }
}
