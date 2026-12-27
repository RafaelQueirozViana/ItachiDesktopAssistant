using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage.Streams;

namespace Itachi.Voice;

/// <summary>MP3 to the speaker's samples, with the decoder Windows already has.</summary>
static class Mp3
{
    public static async Task<float[]> Decode(byte[] mp3, CancellationToken c)
    {
        using var input = new InMemoryRandomAccessStream();
        var write = input.AsStreamForWrite();
        await write.WriteAsync(mp3, c); await write.FlushAsync(c); input.Seek(0);
        using var output = new InMemoryRandomAccessStream();
        var wav = MediaEncodingProfile.CreateWav(AudioEncodingQuality.Medium);
        wav.Audio = AudioEncodingProperties.CreatePcm(Speaker.Rate, 1, 16);
        var job = await new MediaTranscoder().PrepareStreamTranscodeAsync(input, output, wav);
        if (!job.CanTranscode) throw new InvalidOperationException("O Windows não conseguiu decodificar o áudio.");
        await job.TranscodeAsync();
        output.Seek(0);
        using var all = new MemoryStream();
        await output.AsStreamForRead().CopyToAsync(all, c);
        return Pcm(all.ToArray());
    }

    static float[] Pcm(byte[] wav)
    {
        var at = wav.AsSpan().IndexOf("data"u8);
        var start = at < 0 ? 44 : at + 8;
        var s = new float[Math.Max(0, wav.Length - start) / 2];
        for (var i = 0; i < s.Length; i++) s[i] = BitConverter.ToInt16(wav, start + i * 2) / 32768f;
        return s;
    }
}
