using OpenTK.Mathematics;

namespace Graphs3D.Render.OpenGL;

public sealed record GraphStyle(Vector3 Background, Vector3 Haze, Vector3 Reachable, Vector3 Dead,
    Vector3 Unknown, Vector3 Completed, Vector3 Ahead, float EdgeOpacity = 1, float Glow = 1, float NodeScale = 1,
    float LinkFraction = 1, bool Flat = false, float NodeOpacity = 1, float DeadOpacity = 1,
    float DeadEdgeOpacity = 1, float NodeFraction = 1, bool PreserveBranches = false, float CrossLinkOpacity = 1)
{
    public Vector3 Alternative { get; init; } = new(1, .77f, .03f);
    public Vector3 Alternative2 { get; init; } = new(.04f, .96f, 1);

    public static readonly GraphStyle Harbor = new(
        new(.012f, .027f, .060f), new(.053f, .124f, .192f), new(.16f, .88f, .86f),
        new(.94f, .38f, .38f), new(.33f, .64f, .91f), new(1, .83f, .47f), new(1, .51f, .12f))
        { Alternative = new(1, .3f, .82f) };

    public static readonly GraphStyle Aurora = new(
        new(.018f, .014f, .060f), new(.088f, .090f, .208f), new(.12f, .94f, .83f),
        new(.97f, .29f, .57f), new(.48f, .54f, 1), new(1, .76f, .31f), new(1, .39f, .17f))
        { Alternative = new(.38f, 1, .12f) };

    private static GraphStyle FlatPalette(int background, int blue, int red, int path, int ahead)
    {
        static Vector3 Rgb(int rgb) => new Vector3(rgb >> 16, rgb >> 8 & 255, rgb & 255) / 255;
        return new(Rgb(background), Rgb(background), Rgb(blue), Rgb(red), Rgb(blue),
            Rgb(path), Rgb(ahead), Flat: true, Glow: .08f);
    }

    public static readonly GraphStyle Signal = FlatPalette(0x020408, 0x1347C8, 0xFF1822, 0x21FF48, 0x00A83F);
    public static readonly GraphStyle Voltage = FlatPalette(0x060610, 0x244DFF, 0xFF203D, 0xFFE000, 0xF89700)
        with { Alternative = new(.22f, 1, .32f) };
    public static readonly GraphStyle Laser = FlatPalette(0x030312, 0x5032C9, 0xFF0054, 0x00F5FF, 0x0096D9)
        with { Alternative2 = new(.34f, 1, .12f) };

    internal void Apply(GpuProgram shader)
    {
        shader.Set("backgroundColor", Background);
        shader.Set("hazeColor", Haze);
        shader.Set("reachableColor", Reachable);
        shader.Set("deadColor", Dead);
        shader.Set("unknownColor", Unknown);
        shader.Set("completedColor", Completed);
        shader.Set("aheadColor", Ahead);
        shader.Set("edgeOpacity", EdgeOpacity);
        shader.Set("glowAmount", Glow);
        shader.Set("nodeScale", NodeScale);
        shader.Set("flatStyle", Flat ? 1 : 0);
        shader.Set("nodeOpacity", NodeOpacity);
        shader.Set("deadOpacity", DeadOpacity);
        shader.Set("deadEdgeOpacity", DeadEdgeOpacity);
        shader.Set("crossLinkOpacity", PreserveBranches ? CrossLinkOpacity : 1f);
    }
}
