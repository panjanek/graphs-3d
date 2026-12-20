using Graphs3D.Render.OpenGL;
using SkiaSharp;

namespace Graphs3D.Cli.Takes;

/// <summary>Render on the context thread, encode on workers. Each pending file owns one bitmap.</summary>
internal sealed class PngQueue(FrameSequence sequence, int width, int height, int slots) : IDisposable
{
    private readonly Task[] tasks = Enumerable.Repeat(Task.CompletedTask, slots).ToArray();
    private readonly SKBitmap?[] buffers = new SKBitmap?[slots];
    private int next;

    public bool Write(int index, Func<SKBitmap, FrameStats?> draw)
    {
        if (sequence.Verified(index)) return false;
        int slot = next++ % tasks.Length;
        tasks[slot].GetAwaiter().GetResult();
        var bitmap = buffers[slot] ??= new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque);
        var stats = draw(bitmap);
        tasks[slot] = Task.Run(() => sequence.Store(index, stream => StillRenderer.Encode(stream, bitmap, stats)));
        return true;
    }

    public void Dispose()
    {
        // Drain even on cancellation. In particular, do not release the directory
        // lease or free pixels underneath an in-progress encoder.
        try { Task.WhenAll(tasks).GetAwaiter().GetResult(); }
        finally
        {
            foreach (var bitmap in buffers) bitmap?.Dispose();
        }
    }
}
