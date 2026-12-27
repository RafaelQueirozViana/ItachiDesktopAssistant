using Itachi.Hands;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Itachi.Service;

/// <summary>The screen as a JPEG small enough to send. Nothing is left on disk.</summary>
static class Screenshot
{
    const uint Widest = 1600;

    public static async Task<byte[]> Jpeg(CancellationToken c)
    {
        var temp = Path.Combine(Path.GetTempPath(), $"itachi-{Guid.NewGuid():N}.png");
        try
        {
            await Ocr.Save(temp);
            using var file = new MemoryStream(await File.ReadAllBytesAsync(temp, c));
            var picture = await BitmapDecoder.CreateAsync(file.AsRandomAccessStream());
            using var bitmap = await picture.GetSoftwareBitmapAsync();
            using var small = new InMemoryRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, small);
            encoder.SetSoftwareBitmap(bitmap);
            if (picture.PixelWidth > Widest)
            {
                encoder.BitmapTransform.ScaledWidth = Widest;
                encoder.BitmapTransform.ScaledHeight = picture.PixelHeight * Widest / picture.PixelWidth;
                encoder.BitmapTransform.InterpolationMode = BitmapInterpolationMode.Fant;
            }
            await encoder.FlushAsync();
            small.Seek(0);
            using var bytes = new MemoryStream();
            await small.AsStreamForRead().CopyToAsync(bytes, c);
            return bytes.ToArray();
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
