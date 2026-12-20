using OpenTK.Graphics.OpenGL4;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;

namespace Graphs3D.Render.OpenGL;

/// <summary>One hidden context on the calling thread. Image size is determined by the framebuffer.</summary>
public sealed class OffscreenContext : IDisposable
{
    private readonly NativeWindow window;
    public string Device => $"{GL.GetString(StringName.Renderer)} / OpenGL {GL.GetString(StringName.Version)}";

    public OffscreenContext()
    {
        try
        {
            window = new NativeWindow(new NativeWindowSettings
            {
                API = ContextAPI.OpenGL,
                APIVersion = new Version(4, 5),
                Profile = ContextProfile.Core,
                Flags = ContextFlags.ForwardCompatible,
                StartVisible = false,
                StartFocused = false,
                ClientSize = new(16, 16),
                Title = "g3d offscreen"
            });
            window.MakeCurrent();
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Could not create an OpenGL 4.5 context. {ex.Message}", ex);
        }
    }

    public void Dispose() => window.Dispose();
}
