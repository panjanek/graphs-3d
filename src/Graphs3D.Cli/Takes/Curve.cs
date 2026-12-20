using System.Text.Json;

namespace Graphs3D.Cli.Takes;

/// <summary>Scalar keys in seconds. Angles stay unwrapped, including a full 0 to 360 turn.</summary>
internal sealed class Curve
{
    private readonly double[] times, values, tangents;
    private readonly string ease;

    private Curve(double[] times, double[] values, string ease)
    {
        this.times = times;
        this.values = values;
        this.ease = ease;
        tangents = new double[times.Length];
        // Weighted harmonic means preserve monotonicity. Flat endpoints match holds.
        for (int i = 1; i < times.Length - 1; i++)
        {
            double left = times[i] - times[i - 1], right = times[i + 1] - times[i];
            double a = (values[i] - values[i - 1]) / left, b = (values[i + 1] - values[i]) / right;
            if (a * b > 0)
                tangents[i] = 3 * (left + right) / ((2 * right + left) / a + (2 * left + right) / b);
        }
    }

    public static Curve Constant(double value) => new([0], [value], "linear");
    internal bool Nondecreasing => values.Zip(values.Skip(1), (a, b) => a <= b).All(x => x);

    public static Curve Parse(JsonElement json, string name, double duration, double min, double max)
    {
        if (json.ValueKind == JsonValueKind.Number) return Constant(Recipe.Number(json, name, min, max));
        Recipe.Fields(json, name, "keys", "ease");
        var keys = Recipe.Required(json, "keys");
        if (keys.ValueKind != JsonValueKind.Array || keys.GetArrayLength() == 0)
            throw new InvalidDataException($"{name}.keys must be a non-empty array.");
        var times = new double[keys.GetArrayLength()];
        var values = new double[times.Length];
        for (int i = 0; i < times.Length; i++)
        {
            var key = keys[i];
            if (key.ValueKind != JsonValueKind.Array || key.GetArrayLength() != 2)
                throw new InvalidDataException($"{name}.keys[{i}] must be [seconds, value].");
            times[i] = Recipe.Number(key[0], name + " key time", 0, duration);
            if (i > 0 && times[i] - times[i - 1] < 1e-9)
                throw new InvalidDataException($"{name} key times must increase strictly.");
            values[i] = Recipe.Number(key[1], name, min, max);
        }
        var ease = Recipe.Choice(json, "ease", "linear", "step", "smooth", "spline");
        return new Curve(times, values, ease);
    }

    public float At(double time)
    {
        if (time <= times[0]) return (float)values[0];
        if (time >= times[^1]) return (float)values[^1];
        int i = Array.BinarySearch(times, time);
        if (i >= 0) return (float)values[i];
        i = ~i - 1;
        double span = times[i + 1] - times[i], u = (time - times[i]) / span;
        double a = values[i], b = values[i + 1];
        double result = ease switch
        {
            "step" => a,
            "linear" => a + (b - a) * u,
            "smooth" => a + (b - a) * u * u * (3 - 2 * u),
            _ => a + (b - a) * u * u * (3 - 2 * u) +
                span * u * (1 - u) * ((1 - u) * tangents[i] - u * tangents[i + 1])
        };
        return (float)result;
    }
}
