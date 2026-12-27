using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Channels;

namespace Itachi.Service;

/// <summary>
/// A reply on its way to the voice while the model is still writing it. Whole sentences go out as they
/// appear. A sentence that claims something was done is held back until the reply has been checked.
/// </summary>
public sealed class SpeechStream(Func<SpeechStream, Task> play) : IDisposable
{
    public static readonly AsyncLocal<SpeechStream?> Current = new();
    readonly Channel<string> _q = Channel.CreateUnbounded<string>();
    readonly StringBuilder _pending = new(); readonly List<string> _sent = []; readonly object _gate = new();
    bool _held, _done; Task? _playing;
    public bool Started { get { lock (_gate) return _playing != null; } }

    static string Flat(string s) => Regex.Replace(s, @"\s+", " ").Trim();
    static bool Unsure(string s) => s.IndexOfAny(['{', '<', '`']) >= 0 || Assistant.Claims(s) && !Assistant.Admits(s);

    /// <summary>A new answer from the model, for instance after it used a tool.</summary>
    public void NewStep() { lock (_gate) { _pending.Clear(); _sent.Clear(); _held = false; } }

    public void Push(string delta)
    {
        lock (_gate)
        {
            if (_done || _held) return;
            _pending.Append(delta);
            // Not after a digit, so that numbered lists aren't cut apart.
            while (Regex.Match(_pending.ToString(), @"(?<!\d)[.!?…](?=\s)|\n") is { Success: true } m)
            {
                var sentence = Flat(_pending.ToString(0, m.Index + m.Length));
                if (Unsure(sentence)) { _held = true; return; }
                _pending.Remove(0, m.Index + m.Length);
                if (sentence.Any(char.IsLetterOrDigit)) { _sent.Add(sentence); Send(sentence); }
            }
        }
    }

    void Send(string sentence) { _q.Writer.TryWrite(sentence); _playing ??= Task.Run(() => play(this)); }

    /// <summary>The checked reply. Says whatever of it hasn't been said, and completes when it has been heard.</summary>
    public Task Finish(string reply)
    {
        lock (_gate)
        {
            if (_done) return _playing ?? Task.CompletedTask;
            var rest = Flat(reply); var at = 0;
            foreach (var s in _sent)
            {
                var i = rest.IndexOf(s, at, StringComparison.Ordinal);
                if (i < 0) break;
                at = i + s.Length;
            }
            rest = rest[at..].Trim();
            if (rest.Any(char.IsLetterOrDigit)) Send(rest);
            _done = true; _q.Writer.TryComplete();
            return _playing ?? Task.CompletedTask;
        }
    }

    public void Dispose() { lock (_gate) { _done = true; _q.Writer.TryComplete(); } }

    /// <summary>
    /// What to hand to the voice next. After the first sentence, an economical voice (one that counts requests)
    /// gets all the rest at once; the others get whatever has arrived.
    /// </summary>
    public async IAsyncEnumerable<string> Pieces(bool economical, [EnumeratorCancellation] CancellationToken c = default)
    {
        var first = true;
        while (await _q.Reader.WaitToReadAsync(c))
        {
            var text = new StringBuilder();
            do
            {
                while (_q.Reader.TryRead(out var s)) { if (text.Length > 0) text.Append(' '); text.Append(s); if (first) break; }
            }
            while (economical && !first && await _q.Reader.WaitToReadAsync(c));
            first = false;
            if (text.Length > 0) yield return text.ToString();
        }
    }
}
