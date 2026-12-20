using System.Diagnostics;
using System.Text.Json;
using Graphs3D.Render.OpenGL;

namespace Graphs3D.Cli;

internal sealed class RunStats
{
    private readonly Stopwatch timer = Stopwatch.StartNew();
    private readonly string path;
    public string Format => "g3d-stats-1";
    public string? Device { get; set; }
    public int Nodes { get; set; }
    public int Links { get; set; }
    public int Iterations { get; set; }
    public bool Cached { get; set; }
    public double SolveMs { get; set; }
    public double GraphMs { get; set; }
    public double LayoutMs { get; set; }
    public double LoadMs { get; set; }
    public double TotalMs { get; private set; }
    public double SequenceMs { get; set; }
    public int Writers { get; set; }
    public int Skipped { get; set; }
    public double FramesPerSecond => SequenceMs > 0 ? Graphics.Frames.Count * 1000 / SequenceMs : 0;
    public long PeakWorkingSetBytes { get; private set; }
    public RenderStats Graphics { get; } = new();
    public static Culling ParseCull(string mode) => mode switch
    {
        "auto" => Culling.Auto,
        "on" => Culling.On,
        "off" => Culling.Off,
        _ => throw new ArgumentException("Use --cull auto, on or off.")
    };

    public RunStats(string file)
    {
        path = Path.GetFullPath(file);
        if (!Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Specify --stats with a .json filename.");
        CheckDestination();
    }

    private void CheckDestination()
    {
        if (Path.GetFileName(path).Equals("manifest.json", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Choose a statistics filename other than manifest.json.");
        if (File.Exists(path))
        {
            using var stream = File.OpenRead(path);
            using var prior = JsonDocument.Parse(stream);
            if (prior.RootElement.ValueKind != JsonValueKind.Object ||
                !prior.RootElement.TryGetProperty("format", out var tag) || tag.ToString() != Format)
                throw new ArgumentException($"Refusing to overwrite an unrelated file at {path}.");
        }
    }

    public void Save(Scene scene, TextWriter output)
    {
        CheckDestination();
        TotalMs = timer.Elapsed.TotalMilliseconds;
        using var process = Process.GetCurrentProcess();
        PeakWorkingSetBytes = process.PeakWorkingSet64;
        Nodes = scene.Points.Length;
        Links = scene.Links.Length;
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        Export.WriteFile(directory, Path.GetFileName(path), stream => JsonSerializer.Serialize(stream, this,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true }));
        if (Graphics.Frames.Count > 0)
        {
            var f = Graphics.Frames;
            output.WriteLine($"Mean over {f.Count} frames: GPU {f.Average(x => x.GpuTotalMs):F2} ms, " +
                $"PNG {f.Average(x => x.PngMs):F2} ms, frame work {f.Average(x => x.WallMs):F2} ms.");
            if (SequenceMs > 0) output.WriteLine($"Throughput {FramesPerSecond:F2} frames/s using {Writers} PNG writers.");
        }
        output.WriteLine($"Saved statistics to {path}");
    }
}
