using System.Globalization;
using System.Text.Json;
using Graphs3D.Render.OpenGL;
using OpenTK.Mathematics;

namespace Graphs3D.Cli.Takes;

internal sealed record RailKey(double? Time, int Anchor, Vector3 Offset, int LookAt, Vector3 LookOffset,
    double Hold, string Ease)
{
    internal static RailKey[] Parse(JsonElement camera, double duration)
    {
        if (camera.TryGetProperty("spline", out var spline))
        {
            Recipe.Fields(spline, "spline", "type", "alpha");
            Recipe.Choice(spline, "type", "catmull-rom");
            if (spline.TryGetProperty("alpha", out var alpha)) Recipe.Number(alpha, "spline.alpha", .5, .5);
        }
        Recipe.Choice(camera, "pace", "arc-length");
        var keys = Recipe.Required(camera, "keys");
        if (keys.ValueKind != JsonValueKind.Array || keys.GetArrayLength() < 2)
            throw new InvalidDataException("A rail needs at least two keys.");
        var result = new RailKey[keys.GetArrayLength()];
        double earliest = 0;
        for (int i = 0; i < result.Length; i++)
        {
            var k = keys[i];
            Recipe.Fields(k, $"camera.keys[{i}]", "t", "anchor", "offset", "lookAt", "lookOffset", "hold", "ease");
            double? t = k.TryGetProperty("t", out var time) ? Recipe.Number(time, "t", 0, duration)
                : i == 0 ? 0 : i == result.Length - 1 ? duration : null;
            double hold = k.TryGetProperty("hold", out var h) ? Recipe.Number(h, "hold", 0, duration) : 0;
            if (i > 0 && t <= earliest) throw new InvalidDataException($"No travel time to rail key {i}.");
            earliest = (t ?? earliest) + hold;
            if (earliest > duration) throw new InvalidDataException($"Hold at key {i} exceeds duration.");
            int anchor = AnchorId(Recipe.Required(k, "anchor"));
            int lookAt = k.TryGetProperty("lookAt", out var look) ? AnchorId(look) : anchor;
            var offset = ReadVector(Recipe.Required(k, "offset"));
            var lookOffset = k.TryGetProperty("lookOffset", out var delta) ? ReadVector(delta) : Vector3.Zero;
            if (lookAt == anchor && (lookOffset - offset).Length < .1f)
                throw new InvalidDataException($"The eye is too close to the target at key {i}.");
            result[i] = new(t, anchor, offset, lookAt, lookOffset, hold,
                Recipe.Choice(k, "ease", "linear", "in", "out", "inout"));
        }
        return result;
    }

    private static int AnchorId(JsonElement e)
    {
        string? text = e.ValueKind == JsonValueKind.String ? e.GetString() : null;
        if (text == "graph.center") return -1;
        if (text != null && text.StartsWith("solution[", StringComparison.Ordinal) && text.EndsWith(']') &&
            int.TryParse(text.AsSpan(9, text.Length - 10), NumberStyles.None, CultureInfo.InvariantCulture, out int id))
            return id;
        throw new InvalidDataException($"Invalid anchor '{text}'. Use graph.center or solution[N].");
    }

    private static Vector3 ReadVector(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Array || e.GetArrayLength() != 3)
            throw new InvalidDataException("Expected a three-component offset.");
        float Component(int i) => (float)Recipe.Number(e[i], "offset", -10000, 10000);
        return new(Component(0), Component(1), Component(2));
    }
}

/// <summary>World-space centripetal Catmull–Rom with an arc-length lookup per segment.</summary>
internal sealed class Rail
{
    private const int Samples = 128;
    private readonly RailKey[] keys;
    private readonly Vector3[] eyes, targets;
    private readonly double[][] lengths;
    private readonly double[] times;
    private readonly double[] speeds;

    public Rail(RailKey[] keys, Scene scene)
    {
        this.keys = keys;
        var center = scene.Center;
        Vector3 Pos(int id) => id < 0 ? center : scene.Points[scene.Route[id]].Xyz;
        eyes = keys.Select(k => Pos(k.Anchor) + k.Offset).ToArray();
        targets = keys.Select(k => Pos(k.LookAt) + k.LookOffset).ToArray();
        times = new double[keys.Length];
        speeds = new double[keys.Length];
        lengths = new double[keys.Length - 1][];
        int pin = 0;
        times[0] = keys[0].Time!.Value;
        for (int i = 0; i < lengths.Length; i++)
        {
            var table = lengths[i] = new double[Samples + 1];
            var previous = eyes[i];
            for (int j = 1; j <= Samples; j++)
            {
                var point = Spline(eyes, i, (float)j / Samples);
                table[j] = table[j - 1] + (point - previous).Length;
                previous = point;
            }
            if (keys[i + 1].Time is not double arrival) continue;
            // Allocate only moving time to the intervening unpinned keys.
            double available = arrival - times[pin], total = 0;
            for (int k = pin; k <= i; k++)
            {
                // A zero-length segment cannot claim time by distance, even
                // when it is the last segment before a pinned arrival.
                if (Length(k) == 0 && targets[k] != targets[k + 1] && pin != i)
                    throw new InvalidDataException("Pin both ends of a stationary pan.");
                available -= keys[k].Hold;
                total += Length(k);
            }
            if (available <= 0) throw new InvalidDataException($"No travel time before key {i + 1}.");
            for (int k = pin; k < i; k++)
            {
                double share = total > 0 ? Length(k) / total : 1d / (i + 1 - pin);
                times[k + 1] = times[k] + keys[k].Hold + available * share;
            }
            times[i + 1] = arrival;
            pin = i + 1;
        }

        // Match speed across adjacent segments, easing to rest at a hold.
        for (int i = 0; i < keys.Length; i++)
        {
            double left = i == 0 ? double.PositiveInfinity : Speed(i - 1);
            double right = i == keys.Length - 1 ? double.PositiveInfinity : Speed(i);
            speeds[i] = keys[i].Hold > 0 ? 0 : Math.Min(left, right);
        }
    }

    private double Length(int i) => lengths[i][^1];
    private double Travel(int i) => times[i + 1] - times[i] - keys[i].Hold;
    private double Speed(int i) => Travel(i) > 0 ? Length(i) / Travel(i) : 0;

    // The target follows eye distance. Using target chord lengths here would
    // change angular velocity abruptly at an unpinned key.
    private Vector3 Aim(int i, float t)
    {
        var a = targets[i];
        var b = targets[i + 1];
        float length = (float)Length(i);
        if (a == b) return a;
        Vector3 Slope(int k)
        {
            if (k == 0 || k == targets.Length - 1) return b - a;
            if (targets[k] == targets[k - 1] || targets[k] == targets[k + 1]) return Vector3.Zero;
            double span = Length(k - 1) + Length(k);
            return span == 0 ? Vector3.Zero : (targets[k + 1] - targets[k - 1]) * (length / (float)span);
        }
        return Vector3.Lerp(a, b, t * t * (3 - 2 * t)) +
            t * (1 - t) * ((1 - t) * Slope(i) - t * Slope(i + 1));
    }

    private static Vector3 Spline(Vector3[] p, int i, float t)
    {
        var a = p[i];
        var b = p[i + 1];
        if (a == b) return a;
        var before = i == 0 ? 2 * a - b : p[i - 1];
        var after = i + 2 == p.Length ? 2 * b - a : p[i + 2];
        // Nonuniform knot spacing |P[i+1] - P[i]|^0.5. Zero tangents at duplicates.
        float span = MathF.Sqrt((b - a).Length);
        Vector3 Tangent(Vector3 u, Vector3 v)
        {
            float h = MathF.Sqrt(u.Length), k = MathF.Sqrt(v.Length);
            return h < 1e-6f || k < 1e-6f ? Vector3.Zero
                : span / (h + k) * (k / h * u + h / k * v);
        }
        var m = Tangent(a - before, b - a);
        var n = Tangent(b - a, after - b);
        return Vector3.Lerp(a, b, t * t * (3 - 2 * t)) + t * (1 - t) * ((1 - t) * m - t * n);
    }

    private (Vector3 Eye, Vector3 Target) Position(double time)
    {
        if (time <= times[0]) return (eyes[0], targets[0]);
        int i = Array.BinarySearch(times, time);
        if (i < 0) i = ~i - 1;
        if (i == keys.Length - 1 || time <= times[i] + keys[i].Hold) return (eyes[i], targets[i]);
        double u = (time - times[i] - keys[i].Hold) / Travel(i);
        double speed = Speed(i);
        double a = speed == 0 || keys[i].Ease is "out" or "inout" ? 0 : speeds[i] / speed;
        double b = speed == 0 || keys[i + 1].Ease is "in" or "inout" ? 0 : speeds[i + 1] / speed;
        double progress = u * u * (3 - 2 * u) + u * (1 - u) * ((1 - u) * a - u * b);
        float t = (float)progress;
        if (Length(i) > 0)
        {
            double s = progress * Length(i);
            var table = lengths[i];
            int j = Array.BinarySearch(table, s);
            if (j >= 0) t = (float)j / Samples;
            else
            {
                j = Math.Clamp(~j, 1, Samples);
                t = (float)((j - 1 + (s - table[j - 1]) / (table[j] - table[j - 1])) / Samples);
            }
        }
        return (Spline(eyes, i, t), Aim(i, (float)progress));
    }

    public FrameView At(double time, float fov, FrameView? previous)
    {
        var (eye, target) = Position(time);
        if ((target - eye).Length < .1f)
            throw new InvalidDataException($"Rail passes through its target at {time:F3}s. Adjust the offsets.");
        var direction = (target - eye).Normalized();
        // Parallel transport the previous right vector with the smallest rotation
        // taking the old sightline onto the new one, including through the poles.
        Vector3 right;
        if (previous is { Right: { } prior } p)
        {
            var old = (p.Target - p.Eye).Normalized();
            float denominator = 1 + Vector3.Dot(old, direction);
            if (denominator < 1e-5f) throw new InvalidDataException($"Rail direction reverses at {time:F3}s.");
            right = prior - Vector3.Dot(prior, direction) / denominator * (old + direction);
        }
        else right = Vector3.Cross(direction, MathF.Abs(direction.Y) < .999f ? Vector3.UnitY : Vector3.UnitZ);
        return new FrameView(eye, target, 0, fov, right.Normalized());
    }
}
