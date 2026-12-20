using System.Security.Cryptography;
using System.Text.Json;

namespace Graphs3D.Cli.Takes;

internal sealed record RenderManifest(int Version, string TakeHash, string Renderer, string Device,
    string Profile, int Width, int Height, int Samples, int Fps, int FrameCount, string Cull = "Auto");

/// <summary>Exclusive directory lease. PNGs can finish out of order. Serialize only access to the digest index.</summary>
internal sealed class FrameSequence : IDisposable
{
    private readonly string directory;
    private readonly FileStream hashes;
    private const int DigestBytes = 32;

    public FrameSequence(string directory, RenderManifest settings, bool resume)
    {
        this.directory = directory;
        Directory.CreateDirectory(directory);
        const string name = "manifest.json";
        string manifest = Path.Combine(directory, name);
        string index = Path.Combine(directory, "frames.sha256");
        hashes = new FileStream(index, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        try
        {
            if (File.Exists(manifest))
            {
                if (!resume) throw new InvalidDataException("This output already contains a take. Use --resume or another directory.");
                if (JsonSerializer.Deserialize<RenderManifest>(File.ReadAllText(manifest), Recipe.Json) != settings)
                    throw new InvalidDataException("The take, renderer or profile changed. Choose a new output directory.");
            }
            else
            {
                if (hashes.Length > 0 || Directory.EnumerateFiles(directory, "frame-*.png").Any())
                    throw new InvalidDataException("Found frames without a matching manifest. Choose a new output directory.");
                Export.WriteFile(directory, name, stream => JsonSerializer.Serialize(stream, settings, Recipe.Json));
            }
        }
        catch
        {
            hashes.Dispose();
            throw;
        }
    }

    private static byte[] Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return SHA256.HashData(stream);
    }

    public bool Write(int index, Action<Stream> render)
    {
        if (Verified(index)) return false;
        Store(index, render);
        return true;
    }

    public bool Verified(int index)
    {
        string name = $"frame-{index:D6}.png";
        string file = Path.Combine(directory, name);
        long offset = (long)index * DigestBytes;
        if (!File.Exists(file)) return false;
        Span<byte> expected = stackalloc byte[DigestBytes];
        lock (hashes)
        {
            if (hashes.Length < offset + DigestBytes) return false;
            hashes.Position = offset;
            hashes.ReadExactly(expected);
        }
        return expected.SequenceEqual(Hash(file));
    }

    public void Store(int index, Action<Stream> render)
    {
        string name = $"frame-{index:D6}.png";
        Export.WriteFile(directory, name, render);
        var digest = Hash(Path.Combine(directory, name));
        lock (hashes)
        {
            hashes.Position = (long)index * DigestBytes;
            hashes.Write(digest);
            hashes.Flush();
        }
    }

    public void Dispose() => hashes.Dispose();
}
