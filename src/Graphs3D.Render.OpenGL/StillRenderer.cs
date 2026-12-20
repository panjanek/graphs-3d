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
    private readonly GpuProgram sky = new("sky.vert", "sky.frag");
    private readonly GpuProgram edges = new("edge.vert", "edge.frag");
    private readonly GpuProgram nodes = new("node.vert", "node.frag");
    private readonly Storage points;
    private readonly Storage links;
    private readonly Storage births;
    private readonly int vao = GL.GenVertexArray();
    private Framebuffer? buffer;
    private SKBitmap? pixels, frame;

    public StillRenderer(Scene scene, GraphStyle? style = null, float[]? birthTimes = null, float fadeSeconds = 0)
    {
        this.scene = scene;
        points = Storage.Upload(scene.Points);
        links = Storage.Upload(scene.Links);
        births = Storage.Upload(birthTimes ?? Array.Empty<float>());
        foreach (var shader in new[] { sky, nodes, edges })
        {
            (style ?? GraphStyle.Harbor).Apply(shader);
            shader.Set("growing", birthTimes == null ? 0 : 1);
            shader.Set("fadeSeconds", fadeSeconds);
        }
    }

    public void WritePng(Stream stream, StillOptions options, IBoardOverlay? board = null)
    {
        using var pixmap = Draw(options, board).PeekPixels();
        if (!pixmap.Encode(stream, new SKPngEncoderOptions(SKPngEncoderFilterFlags.Sub, 2)))
            throw new IOException("PNG encoding failed.");
    }

    /// <summary>The renderer owns the returned bitmap. Consume it before the next draw.</summary>
    public SKBitmap Draw(StillOptions options, IBoardOverlay? board = null)
    {
        int width = options.Width, height = options.Height;
        int w = checked(width * options.Samples), h = checked(height * options.Samples);
        GL.GetInteger(GetPName.MaxRenderbufferSize, out int limit);
        if (w > limit || h > limit || (long)w * h > 67_108_864)
            throw new ArgumentException($"Image at {w}x{h} exceeds framebuffer limits. Reduce size or --ss.");
        if (!options.ShowBoard) board = null;
        var camera = Camera.Frame(scene, options, board?.Footprint(width, height) ?? default);
        if (buffer == null || pixels?.Width != w || pixels.Height != h || frame?.Width != width || frame.Height != height)
        {
            buffer?.Dispose();
            pixels?.Dispose();
            frame?.Dispose();
            buffer = new Framebuffer(w, h);
            pixels = new SKBitmap(w, h, SKColorType.Rgba8888, SKAlphaType.Opaque);
            frame = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque);
        }
        buffer.Bind();
        GL.Viewport(0, 0, w, h);
        GL.BindVertexArray(vao);
        points.Bind(0);
        links.Bind(1);
        births.Bind(2);
        GL.Disable(EnableCap.DepthTest);
        GL.Disable(EnableCap.Blend);
        camera.Apply(sky, options, scene);
        GL.DrawArrays(PrimitiveType.Triangles, 0, 3);

        GL.Enable(EnableCap.Blend);
        GL.BlendFuncSeparate(BlendingFactorSrc.SrcAlpha, BlendingFactorDest.OneMinusSrcAlpha,
            BlendingFactorSrc.One, BlendingFactorDest.OneMinusSrcAlpha);
        camera.Apply(nodes, options, scene);
        camera.Apply(edges, options, scene);
        GL.Enable(EnableCap.DepthTest);
        for (int pass = 0; pass <= (options.ShowRoute ? 1 : 0); pass++)
        {
            // Keep the solution readable through the surrounding graph. Its spheres
            // still occlude one another according to their actual surface depth.
            GL.Clear(ClearBufferMask.DepthBufferBit);
            nodes.Use();
            nodes.Set("highlight", pass);
            GL.DrawArraysInstanced(PrimitiveType.Triangles, 0, 6, scene.Points.Length);
            GL.DepthMask(false);
            edges.Use();
            edges.Set("highlight", pass);
            GL.DrawArraysInstanced(PrimitiveType.Triangles, 0, 6, scene.Links.Length);
            if (pass == 1)
            {
                // Transparent halos must never populate the depth buffer.
                nodes.Use();
                nodes.Set("highlight", 2);
                GL.DrawArraysInstanced(PrimitiveType.Triangles, 0, 6, scene.Points.Length);
                GL.Disable(EnableCap.DepthTest);
                nodes.Set("highlight", 3);
                if (options.ShowMarker) GL.DrawArrays(PrimitiveType.Triangles, 0, 6);
            }
            GL.DepthMask(true);
        }

        GL.ReadPixels(0, 0, w, h, PixelFormat.Rgba, PixelType.UnsignedByte, pixels.GetPixels());
        pixels.NotifyPixelsChanged();
        var error = GL.GetError();
        if (error != ErrorCode.NoError) throw new InvalidOperationException($"Rendering failed ({error}).");

        using var image = SKImage.FromBitmap(pixels);
        using (var canvas = new SKCanvas(frame))
        {
            canvas.Save();
            canvas.Translate(0, height);
            canvas.Scale(1, -1);
            canvas.DrawImage(image, SKRect.Create(width, height), new SKSamplingOptions(SKFilterMode.Linear));
            canvas.Restore();
            board?.Draw(canvas, width, height, options.Push);
        }

        return frame;
    }

    public void Dispose()
    {
        GL.DeleteVertexArray(vao);
        buffer?.Dispose();
        pixels?.Dispose();
        frame?.Dispose();
        points.Dispose();
        links.Dispose();
        births.Dispose();
        sky.Dispose();
        edges.Dispose();
        nodes.Dispose();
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
