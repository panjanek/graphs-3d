using SkiaSharp;

namespace Graphs3D.Cli.Takes;

/// <summary>Render evenly spaced, labeled samples without creating a frame sequence.</summary>
internal static class PreviewStrip
{
    internal static int[] Indices(int start, int end, int count) =>
        Enumerable.Range(0, count).Select(i => start + (int)Math.Round((double)i * (end - start - 1) / (count - 1))).ToArray();

    public static void Write(string file, int width, int height, int columns, int[] indices, int fps,
        Func<int, SKBitmap> draw, CancellationToken token)
    {
        const int gap = 6, footer = 28;
        int rows = (indices.Length + columns - 1) / columns;
        int w = gap + columns * (width + gap), h = gap + rows * (height + footer + gap);
        if ((long)w * h > 67_108_864 || w > 16384 || h > 16384)
            throw new ArgumentException("Strip too large. Reduce --width, --count or change --columns.");
        using var sheet = new SKBitmap(w, h, SKColorType.Rgba8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(sheet);
        using var typeface = SKTypeface.FromFamilyName("Consolas");
        using var font = new SKFont(typeface, 14);
        using var ink = new SKPaint { IsAntialias = true };
        canvas.Clear(new SKColor(0xff111c2a));
        for (int i = 0; i < indices.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            int x = gap + i % columns * (width + gap), y = gap + i / columns * (height + footer + gap);
            int index = indices[i];
            canvas.DrawBitmap(draw(index), x, y, new SKSamplingOptions(SKFilterMode.Nearest));
            ink.Color = new SKColor(0xfffcd085);
            canvas.DrawText($"#{index:D6}", x + 5, y + height + 19, SKTextAlign.Left, font, ink);
            ink.Color = new SKColor(0xffc7dae7);
            canvas.DrawText($"{(double)index / fps:F3} s", x + width - 5, y + height + 19, SKTextAlign.Right, font, ink);
        }
        string directory = Path.GetDirectoryName(Path.GetFullPath(file))!;
        Directory.CreateDirectory(directory);
        Export.WriteFile(directory, Path.GetFileName(file), stream =>
        {
            if (!sheet.Encode(stream, SKEncodedImageFormat.Png, 100)) throw new IOException("Strip encoding failed.");
        });
    }
}
