using System.Diagnostics;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using SkiaSharp;

namespace Graphs3D.Render.OpenGL;

public interface IBoardOverlay
{
    Vector2 Footprint(int width, int height);
    void Draw(SKCanvas canvas, int width, int height, int push);
}

/// <summary>Retain the settled graph and programs on the GPU across camera changes.</summary>
public sealed class StillRenderer : IDisposable
{
    private readonly Scene scene;
    private readonly RenderStats? stats;
    private readonly GpuProgram sky = new("sky.vert", "sky.frag");
    private readonly GpuProgram edges = new("edge.vert", "edge.frag");
    private readonly GpuProgram nodes = new("node.vert", "node.frag");
    private readonly Storage points;
    private readonly Storage links;
    private readonly Storage route;
    private readonly Storage births;
    private readonly List<(Storage Points, int Length, Vector3 Color)> alternatives = [];
    private readonly Playback? playback;
    private readonly GraphStyle style;
    private readonly float fadeSeconds;
    private readonly bool growing;
    private readonly Culling culling;
    private Visibility? visibility;
    private readonly int vao = GL.GenVertexArray();
    private Framebuffer? buffer;
    private SKBitmap? pixels, frame;

    public StillRenderer(Scene scene, GraphStyle? style = null, float[]? birthTimes = null, float fadeSeconds = 0,
        RenderStats? stats = null, Culling culling = Culling.Auto, int[][]? alternativePaths = null,
        LiveExpansion? live = null)
    {
        this.stats = stats;
        this.style = style ?? GraphStyle.Harbor;
        if (live != null)
        {
            if (birthTimes == null) throw new ArgumentException("Live expansion requires discovery times.");
            playback = new Playback(live);
        }
        // Copy only the fork interiors and shared endpoints before sampling.
        // Keeping these separate leaves the context selection and camera intact.
        if (alternativePaths != null)
            foreach (var path in alternativePaths)
            {
                var data = path.Select(id => new Vector4(scene.Points[id].Xyz, birthTimes?[id] ?? 0)).ToArray();
                var color = alternatives.Count == 0 ? this.style.Alternative : this.style.Alternative2;
                alternatives.Add((Storage.Upload(data), data.Length, color));
                playback?.Add(alternatives[^1].Points, data.Length, path, true);
            }
        long start = Stopwatch.GetTimestamp();
        List<int>? originalIds = live != null && this.style.NodeFraction < 1 ? [] : null;
        (scene, birthTimes) = this.style.PreserveBranches
            ? scene.SampleBranches(this.style, birthTimes, originalIds)
            : scene.SampleLinks(this.style.LinkFraction).SampleNodes(this.style.NodeFraction, birthTimes, originalIds);
        if (stats != null)
        {
            stats.SamplingMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            stats.Sampling = this.style.PreserveBranches ? "branches" : "independent";
            stats.MeasureConnectivity(scene);
        }
        this.scene = scene;
        this.fadeSeconds = fadeSeconds;
        this.culling = culling;
        growing = birthTimes != null;
        points = Storage.Upload(scene.Points);
        links = Storage.Upload(PackedLinks.Encode(scene.Points.Length, scene.Links));
        route = Storage.Upload(scene.Route);
        births = Storage.Upload(birthTimes ?? Array.Empty<float>());
        playback?.Add(points, scene.Points.Length, originalIds, false);
        edges.Set("live", live == null ? 0 : 1);
        if (stats != null)
        {
            stats.DrawBufferBytes = points.Bytes + links.Bytes + route.Bytes + births.Bytes
                + alternatives.Sum(a => a.Points.Bytes) + (playback?.Bytes ?? 0);
            stats.AlternativeSegments = alternatives.Select(a => a.Length - 1).ToArray();
            stats.RouteNodes = scene.Route.Length;
            stats.UploadedLinks = scene.Links.Length;
            stats.UploadedNodes = scene.Points.Length;
            stats.CullingMode = culling.ToString();
        }
        foreach (var shader in new[] { sky, nodes, edges })
        {
            this.style.Apply(shader);
            shader.Set("nodeCount", scene.Points.Length);
            shader.Set("linkCount", scene.Links.Length);
            shader.Set("growing", birthTimes == null ? 0 : 1);
            shader.Set("fadeSeconds", fadeSeconds);
        }
    }

    public void WritePng(Stream stream, StillOptions options, IBoardOverlay? board = null)
    {
        var image = Draw(options, board);
        Encode(stream, image, stats?.Frames[^1]);
    }

    /// <summary>CPU-only. The caller must keep the bitmap stable until encoding finishes.</summary>
    public static void Encode(Stream stream, SKBitmap image, FrameStats? sample)
    {
        using var pixmap = image.PeekPixels();
        long start = Stopwatch.GetTimestamp();
        if (!pixmap.Encode(stream, new SKPngEncoderOptions(SKPngEncoderFilterFlags.Sub, 2)))
            throw new IOException("PNG encoding failed.");
        if (sample != null)
        {
            sample.PngMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            sample.WallMs += sample.PngMs;
        }
    }

    /// <summary>Without a caller-owned destination the returned bitmap is valid until the next draw.</summary>
    public SKBitmap Draw(StillOptions options, IBoardOverlay? board = null, SKBitmap? destination = null)
    {
        long start = Stopwatch.GetTimestamp();
        var sample = stats == null ? null : new FrameStats
            { Index = options.Index, Nodes = scene.Points.Length, Links = scene.Links.Length };
        int width = options.Width, height = options.Height;
        int w = checked(width * options.Samples), h = checked(height * options.Samples);
        GL.GetInteger(GetPName.MaxRenderbufferSize, out int limit);
        if (w > limit || h > limit || (long)w * h > 67_108_864)
            throw new ArgumentException($"Image at {w}x{h} exceeds framebuffer limits. Reduce size or --ss.");
        if (!options.ShowBoard) board = null;
        var camera = Camera.Frame(scene, options, board?.Footprint(width, height) ?? default);
        if (buffer == null || pixels?.Width != w || pixels.Height != h)
        {
            buffer?.Dispose();
            pixels?.Dispose();
            buffer = new Framebuffer(w, h);
            pixels = new SKBitmap(w, h, SKColorType.Rgba8888, SKAlphaType.Opaque);
        }
        if (destination == null && (frame?.Width != width || frame.Height != height))
        {
            frame?.Dispose();
            frame = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque);
        }
        destination ??= frame!;
        if (destination.Width != width || destination.Height != height)
            throw new ArgumentException("Output bitmap dimensions do not match the frame.");
        buffer.Bind();
        bool cull = culling == Culling.On || (culling == Culling.Auto && scene.Points.Length >= 16384
            && (options.FollowDistance.HasValue || growing));
        if (cull) visibility ??= new Visibility(scene, style, growing, fadeSeconds);
        using var timer = stats == null ? null : new GpuClock();
        GL.Viewport(0, 0, w, h);
        GL.BindVertexArray(vao);
        if (playback != null)
        {
            playback.Apply(options.Time, births);
            timer?.Mark("live");
        }
        points.Bind(0);
        links.Bind(1);
        births.Bind(2);
        route.Bind(3);
        nodes.Set("culling", cull ? 1 : 0);
        edges.Set("culling", cull ? 1 : 0);
        if (cull)
        {
            visibility!.Build(camera, options, scene, points, links);
            timer?.Mark("cull");
        }
        GL.Disable(EnableCap.DepthTest);
        GL.Disable(EnableCap.Blend);
        camera.Apply(sky, options, scene);
        GL.DrawArrays(PrimitiveType.Triangles, 0, 3);
        timer?.Mark("sky");

        GL.Enable(EnableCap.Blend);
        GL.BlendFuncSeparate(BlendingFactorSrc.SrcAlpha, BlendingFactorDest.OneMinusSrcAlpha,
            BlendingFactorSrc.One, BlendingFactorDest.OneMinusSrcAlpha);
        camera.Apply(nodes, options, scene);
        camera.Apply(edges, options, scene);
        GL.Enable(EnableCap.DepthTest);
        GL.Clear(ClearBufferMask.DepthBufferBit);
        if (style.NodeOpacity < 1 || style.DeadOpacity < 1) GL.DepthMask(false);
        nodes.Use();
        nodes.Set("highlight", 0);
        if (cull) GL.DrawArraysIndirect(PrimitiveType.Triangles, IntPtr.Zero);
        else GL.DrawArraysInstanced(PrimitiveType.Triangles, 0, 6, scene.Points.Length);
        timer?.Mark("nodes");
        GL.DepthMask(false);
        edges.Use();
        edges.Set("highlight", 0);
        if (cull) GL.DrawArraysIndirect(PrimitiveType.Triangles, (IntPtr)16);
        else GL.DrawArraysInstanced(PrimitiveType.Triangles, 0, 6, scene.Links.Length);
        timer?.Mark("links");
        GL.DepthMask(true);

        if (options.ShowRoute)
        {
            // Composite the primary route last so shared nodes keep its color.
            for (int i = alternatives.Count - 1; i >= 0; i--)
            {
                var (data, length, color) = alternatives[i];
                data.Bind(0);
                nodes.Set("alternativeLength", length);
                edges.Set("alternativeLength", length);
                nodes.Set("alternativeColor", color);
                edges.Set("alternativeColor", color);
                DrawRoute(length);
            }
            if (alternatives.Count != 0)
            {
                points.Bind(0);
                nodes.Set("alternativeLength", 0);
                edges.Set("alternativeLength", 0);
            }
            DrawRoute(scene.Route.Length);
            GL.Disable(EnableCap.DepthTest);
            nodes.Set("highlight", 3);
            if (options.ShowMarker) GL.DrawArrays(PrimitiveType.Triangles, 0, 6);
            timer?.Mark("route");
        }

        long read = Stopwatch.GetTimestamp();
        GL.ReadPixels(0, 0, w, h, PixelFormat.Rgba, PixelType.UnsignedByte, pixels.GetPixels());
        if (sample != null)
        {
            sample.ReadPixelsWallMs = Stopwatch.GetElapsedTime(read).TotalMilliseconds;
            timer!.Mark("readback");
            timer.Resolve(sample.GpuMs);
            if (cull)
            {
                visibility!.ReadCounts(sample);
                stats!.CullBufferBytes = visibility.Bytes;
            }
            stats!.FramebufferBytes = 8L * w * h;
            stats.Width = width;
            stats.Height = height;
            stats.SamplesPerAxis = options.Samples;
        }
        long composite = Stopwatch.GetTimestamp();
        pixels.NotifyPixelsChanged();
        var error = GL.GetError();
        if (error != ErrorCode.NoError) throw new InvalidOperationException($"Rendering failed ({error}).");

        using var image = SKImage.FromBitmap(pixels);
        using (var canvas = new SKCanvas(destination))
        {
            canvas.Save();
            canvas.Translate(0, height);
            canvas.Scale(1, -1);
            canvas.DrawImage(image, SKRect.Create(width, height), new SKSamplingOptions(SKFilterMode.Linear));
            canvas.Restore();
            board?.Draw(canvas, width, height, options.Push);
        }

        if (sample != null)
        {
            sample.CompositeMs = Stopwatch.GetElapsedTime(composite).TotalMilliseconds;
            sample.WallMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            stats!.Frames.Add(sample);
        }
        return destination;
    }

    // Each path is visible through context, with depth among its own spheres.
    // Transparent halos and strokes must never populate the depth buffer.
    private void DrawRoute(int length)
    {
        GL.Clear(ClearBufferMask.DepthBufferBit);
        nodes.Use();
        nodes.Set("highlight", 1);
        GL.DrawArraysInstanced(PrimitiveType.Triangles, 0, 6, length);
        GL.DepthMask(false);
        edges.Use();
        edges.Set("highlight", 1);
        GL.DrawArraysInstanced(PrimitiveType.Triangles, 0, 6, length - 1);
        nodes.Use();
        nodes.Set("highlight", 2);
        GL.DrawArraysInstanced(PrimitiveType.Triangles, 0, 6, length);
        GL.DepthMask(true);
    }

    public void Dispose()
    {
        GL.DeleteVertexArray(vao);
        buffer?.Dispose();
        pixels?.Dispose();
        frame?.Dispose();
        points.Dispose();
        links.Dispose();
        route.Dispose();
        visibility?.Dispose();
        births.Dispose();
        playback?.Dispose();
        foreach (var path in alternatives) path.Points.Dispose();
        sky.Dispose();
        edges.Dispose();
        nodes.Dispose();
    }

    // Interpolate before visibility filtering. Culling and all drawing passes
    // then see identical positions, including any independently sampled forks.
    private sealed class Playback(LiveExpansion motion) : IDisposable
    {
        private readonly GpuProgram program = new("live.comp");
        private readonly List<(Storage Points, Storage Track, int Count, bool Overlay)> buffers = [];
        public long Bytes => buffers.Sum(b => (long)b.Track.Bytes);

        public void Add(Storage points, int count, IReadOnlyList<int>? originalIds, bool overlay) =>
            buffers.Add((points, motion.Upload(originalIds), count, overlay));

        public void Apply(float time, Storage births)
        {
            program.Use();
            program.Set("time", time);
            program.Set("settle", motion.SettleSeconds);
            program.Set("knots", LiveExpansion.Knots);
            births.Bind(2);
            foreach (var (points, track, count, overlay) in buffers)
            {
                points.Bind(0);
                track.Bind(1);
                program.Set("count", count);
                program.Set("overlay", overlay ? 1 : 0);
                GL.DispatchCompute((count + 127) / 128, 1, 1);
            }
            GL.MemoryBarrier(MemoryBarrierFlags.ShaderStorageBarrierBit);
        }

        public void Dispose()
        {
            foreach (var b in buffers) b.Track.Dispose();
            program.Dispose();
        }
    }

    private sealed class Framebuffer : IDisposable
    {
        private readonly int fbo = GL.GenFramebuffer();
        private readonly int color = GL.GenRenderbuffer();
        private readonly int depth = GL.GenRenderbuffer();

        public void Bind() => GL.BindFramebuffer(FramebufferTarget.Framebuffer, fbo);

        public Framebuffer(int width, int height)
        {
            Bind();
            Attach(color, RenderbufferStorage.Rgba8, FramebufferAttachment.ColorAttachment0);
            Attach(depth, RenderbufferStorage.DepthComponent24, FramebufferAttachment.DepthAttachment);
            var status = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
            if (status != FramebufferErrorCode.FramebufferComplete)
            {
                Dispose();
                throw new InvalidOperationException($"Framebuffer is incomplete ({status}).");
            }

            void Attach(int id, RenderbufferStorage format, FramebufferAttachment attachment)
            {
                GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, id);
                GL.RenderbufferStorage(RenderbufferTarget.Renderbuffer, format, width, height);
                GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, attachment, RenderbufferTarget.Renderbuffer, id);
            }
        }

        public void Dispose()
        {
            GL.DeleteFramebuffer(fbo);
            GL.DeleteRenderbuffer(color);
            GL.DeleteRenderbuffer(depth);
        }
    }
}
