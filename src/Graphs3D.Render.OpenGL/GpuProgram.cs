using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;

namespace Graphs3D.Render.OpenGL;

internal sealed class GpuProgram : IDisposable
{
    private readonly int handle = GL.CreateProgram();

    public GpuProgram(params string[] files)
    {
        try
        {
            foreach (var file in files)
            {
                var stage = Path.GetExtension(file) switch
                {
                    ".vert" => ShaderType.VertexShader,
                    ".frag" => ShaderType.FragmentShader,
                    ".comp" => ShaderType.ComputeShader,
                    _ => throw new ArgumentException(file)
                };
                int shader = GL.CreateShader(stage);
                try
                {
                    string source = Read(file);
                    if (source.Contains("#include view.glsl"))
                        source = source.Replace("#include view.glsl", Read("view.glsl"));
                    GL.ShaderSource(shader, source);
                    GL.CompileShader(shader);
                    GL.GetShader(shader, ShaderParameter.CompileStatus, out int compiled);
                    if (compiled == 0) throw new InvalidOperationException($"{file}: {GL.GetShaderInfoLog(shader)}");
                    GL.AttachShader(handle, shader);
                }
                finally { GL.DeleteShader(shader); }
            }
            GL.LinkProgram(handle);
            GL.GetProgram(handle, GetProgramParameterName.LinkStatus, out int linked);
            if (linked == 0) throw new InvalidOperationException(GL.GetProgramInfoLog(handle));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static string Read(string name)
    {
        using var stream = typeof(GpuProgram).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Missing shader {name}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public void Use() => GL.UseProgram(handle);
    public void Set(string name, int value) => GL.ProgramUniform1(handle, GL.GetUniformLocation(handle, name), value);
    public void Set(string name, float value) => GL.ProgramUniform1(handle, GL.GetUniformLocation(handle, name), value);
    public void Set(string name, Vector2 v) => GL.ProgramUniform2(handle, GL.GetUniformLocation(handle, name), v.X, v.Y);
    public void Set(string name, Vector3 v) => GL.ProgramUniform3(handle, GL.GetUniformLocation(handle, name), v.X, v.Y, v.Z);
    public void Dispose() => GL.DeleteProgram(handle);
}

internal sealed class Storage : IDisposable
{
    private const BufferTarget Target = BufferTarget.ShaderStorageBuffer;
    private readonly int handle = GL.GenBuffer();

    public static Storage Upload<T>(T[] data) where T : unmanaged
    {
        var buffer = new Storage();
        GL.BindBuffer(Target, buffer.handle);
        int size = System.Runtime.CompilerServices.Unsafe.SizeOf<T>();
        if (data.Length > 0) GL.BufferData(Target, checked(data.Length * size), data, BufferUsageHint.StaticDraw);
        else GL.BufferData(Target, size, IntPtr.Zero, BufferUsageHint.StaticDraw);
        return buffer;
    }

    public void Bind(int binding) => GL.BindBufferBase(BufferRangeTarget.ShaderStorageBuffer, binding, handle);

    public void Clear()
    {
        GL.BindBuffer(Target, handle);
        GL.ClearBufferData(Target, PixelInternalFormat.R32ui, PixelFormat.RedInteger, PixelType.UnsignedInt, IntPtr.Zero);
    }

    public void Read(Vector4[] result)
    {
        GL.BindBuffer(Target, handle);
        GL.GetBufferSubData(Target, IntPtr.Zero, result.Length * Vector4.SizeInBytes, result);
    }

    public void Dispose() => GL.DeleteBuffer(handle);
}
