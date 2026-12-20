using System.Security.Cryptography;
using System.Text.Json;

namespace Graphs3D.Cli.Takes;

internal sealed record RenderManifest(int Version, string TakeHash, string Renderer, string Device,
    string Profile, int Width, int Height, int Samples, int Fps, int FrameCount);

/// <summary>One writer per directory. A frame is complete only after both rename and digest write.</summary>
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
        string name = $"frame-{index:D6}.png";
        string file = Path.Combine(directory, name);
        long offset = (long)index * DigestBytes;
        if (File.Exists(file) && hashes.Length >= offset + DigestBytes)
        {
            Span<byte> expected = stackalloc byte[DigestBytes];
            hashes.Position = offset;
            hashes.ReadExactly(expected);
            if (expected.SequenceEqual(Hash(file))) return false;
        }
        Export.WriteFile(directory, name, render);
        hashes.Position = offset;
        hashes.Write(Hash(file));
        hashes.Flush();
        return true;
    }

    public void Dispose() => hashes.Dispose();
}
