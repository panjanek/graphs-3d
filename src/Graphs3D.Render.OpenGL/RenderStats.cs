using OpenTK.Graphics.OpenGL4;

namespace Graphs3D.Render.OpenGL;

public sealed class RenderStats
{
    public Dictionary<string, double> LayoutGpuMs { get; } = [];
    public long LayoutBufferBytes { get; internal set; }
    public int Bins { get; internal set; }
    public int[] MaxBinOccupancy { get; internal set; } = [];
    public long DrawBufferBytes { get; internal set; }
    public int RouteNodes { get; internal set; }
    public int UploadedLinks { get; internal set; }
    public int UploadedNodes { get; internal set; }
    public int Width { get; internal set; }
    public int Height { get; internal set; }
    public int SamplesPerAxis { get; internal set; }
    public string? CullingMode { get; internal set; }
    public long CullBufferBytes { get; internal set; }
    public long FramebufferBytes { get; internal set; }
    public List<FrameStats> Frames { get; } = [];
}

public sealed class FrameStats
{
    public int Index { get; init; }
    public int Nodes { get; internal set; }
    public int Links { get; internal set; }
    public int? KeptNodes { get; internal set; }
    public int? KeptLinks { get; internal set; }
    public Dictionary<string, double> GpuMs { get; } = [];
    public double GpuTotalMs => GpuMs.Values.Sum();
    public double ReadPixelsWallMs { get; internal set; }
    public double CompositeMs { get; internal set; }
    public double PngMs { get; internal set; }
    public double WallMs { get; internal set; }
}

/// <summary>Timestamp command boundaries. Resolve only after the normal end-of-bake or image readback.</summary>
internal sealed class GpuClock : IDisposable
{
    private readonly List<(int Id, string Stage)> stamps = [];

    public GpuClock() => Mark("");

    public void Mark(string stage)
    {
        int id = GL.GenQuery();
        GL.QueryCounter(id, QueryCounterTarget.Timestamp);
        stamps.Add((id, stage));
    }

    public void Resolve(Dictionary<string, double> times)
    {
        long last = 0;
        foreach (var (id, stage) in stamps)
        {
            GL.GetQueryObject(id, GetQueryObjectParam.QueryResult, out long ns);
            if (stage.Length > 0) times[stage] = times.GetValueOrDefault(stage) + (ns - last) * 1e-6;
            last = ns;
        }
    }

    public void Dispose()
    {
        foreach (var (id, _) in stamps) GL.DeleteQuery(id);
    }
}
