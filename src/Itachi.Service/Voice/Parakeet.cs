using Itachi.Core;
using Itachi.Service;
using SherpaOnnx;

namespace Itachi.Voice;

/// <summary>
/// NVIDIA's Parakeet v3 on the processor, through sherpa-onnx. It needs no graphics card, understands
/// Portuguese among other European languages, and nothing leaves this PC.
/// </summary>
public sealed class Parakeet : IDisposable
{
    public const string Folder = "sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8";
    static string At(string file) => Path.Combine(Paths.Models, "asr", Folder, file);
    public static bool Installed => File.Exists(At("encoder.int8.weights")) && File.Exists(At("encoder.int8.onnx")) && File.Exists(At("tokens.txt"));

    readonly object _gate = new(); OfflineRecognizer? _r; long _used;

    OfflineRecognizer Load()
    {
        if (_r != null) return _r;
        if (!Installed) throw new InvalidOperationException("A audição offline não está instalada. Baixe em Settings, Offline.");
        var config = new OfflineRecognizerConfig();
        config.ModelConfig.Transducer.Encoder = At("encoder.int8.onnx");
        config.ModelConfig.Transducer.Decoder = At("decoder.int8.onnx");
        config.ModelConfig.Transducer.Joiner = At("joiner.int8.onnx");
        config.ModelConfig.Tokens = At("tokens.txt");
        config.ModelConfig.ModelType = "nemo_transducer";
        // Half the cores, so that the rest of the PC stays responsive while it listens.
        config.ModelConfig.NumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 6);
        return _r = new OfflineRecognizer(config);
    }

    public Task Ready() => Task.Run(() => { lock (_gate) { _used = Environment.TickCount64; Load(); } });

    public Task<string> Read(float[] samples, int rate, CancellationToken c) => Task.Run(() =>
    {
        lock (_gate)
        {
            c.ThrowIfCancellationRequested();
            var r = Load(); _used = Environment.TickCount64;
            using var stream = r.CreateStream();
            stream.AcceptWaveform(rate, samples);
            r.Decode(stream);
            return stream.Result.Text.Trim();
        }
    }, c);

    public void Trim(TimeSpan idle) { lock (_gate) if (_r != null && Environment.TickCount64 - _used >= idle.TotalMilliseconds) { _r.Dispose(); _r = null; } }
    public void Dispose() { lock (_gate) { _r?.Dispose(); _r = null; } }
}
