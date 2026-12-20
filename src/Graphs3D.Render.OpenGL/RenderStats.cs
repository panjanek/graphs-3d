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
    public int[] AlternativeSegments { get; internal set; } = [];
    public int UploadedLinks { get; internal set; }
    public int UploadedNodes { get; internal set; }
    public string? Sampling { get; internal set; }
    public double SamplingMs { get; internal set; }
    public int IsolatedNodes { get; private set; }
    public int DisconnectedNodes { get; private set; }

    // Measure the sampled undirected graph once, before any camera/reveal
    // culling. Negative entries store component sizes at their roots.
    internal void MeasureConnectivity(Scene scene)
    {
        var sets = new int[scene.Points.Length];
        Array.Fill(sets, -1);
        int Root(int i)
        {
            while (sets[i] >= 0) i = sets[i];
            return i;
        }
        foreach (var (a, b) in scene.Links)
        {
            int x = Root(a), y = Root(b);
            if (x == y) continue;
            if (sets[x] > sets[y]) (x, y) = (y, x);
            sets[x] += sets[y];
            sets[y] = x;
        }
        IsolatedNodes = sets.Count(size => size == -1);
        DisconnectedNodes = sets.Length + scene.Route.Select(Root).Distinct().Sum(i => sets[i]);
    }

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
