using System.Text.Json;
using Graphs3D.Core;
using Graphs3D.Core.Sokoban;
using Graphs3D.Render.OpenGL;

namespace Graphs3D.Cli.Takes;

internal sealed record LiveSettings(float SettleSeconds, int NodesPerSecond);

/// <summary>One birth time per point, shared by every frame and indexed by scene ID.</summary>
internal sealed record Reveal(bool BreadthFirst, Curve Fraction, float FadeSeconds,
    int? LeadPushes = null, float LayerSeconds = 0, LiveSettings? Live = null)
{
    internal static Reveal? Parse(JsonElement e, double duration)
    {
        Recipe.Fields(e, "reveal", "type", "fraction", "fadeSeconds", "leadPushes", "layerSeconds",
            "settleSeconds", "nodesPerSecond");
        Recipe.Required(e, "type");
        string type = Recipe.Choice(e, "type", "all", "breadth-first", "discovery", "along-route", "live");
        if (type == "all")
        {
            Recipe.Fields(e, "reveal", "type");
            return null;
        }
        float fade = e.TryGetProperty("fadeSeconds", out var value)
            ? (float)Recipe.Number(value, "fadeSeconds", 0, duration) : .3f;
        if (type == "live")
        {
            Recipe.Fields(e, "reveal", "type", "leadPushes", "layerSeconds", "fadeSeconds",
                "nodesPerSecond", "settleSeconds");
            float delay = e.TryGetProperty("layerSeconds", out var d)
                ? (float)Recipe.Number(d, "layerSeconds", .01, 60) : .16f;
            float settle = e.TryGetProperty("settleSeconds", out var s)
                ? (float)Recipe.Number(s, "settleSeconds", .05, 10) : 1.1f;
            return new(false, Curve.Constant(1), fade, Recipe.Integer(e, "leadPushes", 0, 1000000, 2), delay,
                new(settle, Recipe.Integer(e, "nodesPerSecond", 1, 1000000, 0)));
        }
        if (type == "along-route")
        {
            Recipe.Fields(e, "reveal", "type", "leadPushes", "layerSeconds", "fadeSeconds");
            float delay = e.TryGetProperty("layerSeconds", out var d)
                ? (float)Recipe.Number(d, "layerSeconds", 0, duration) : .08f;
            return new(false, Curve.Constant(1), fade, Recipe.Integer(e, "leadPushes", 0, 1000000, 3), delay);
        }
        Recipe.Fields(e, "reveal", "type", "fraction", "fadeSeconds");
        var fraction = Curve.Parse(Recipe.Required(e, "fraction"), "fraction", duration, 0, 1);
        if (!fraction.Nondecreasing) throw new InvalidDataException("reveal.fraction must not decrease.");
        return new(type == "breadth-first", fraction, fade);
    }

    public (float[] Births, LiveExpansion? Live) Bake(Recipe recipe, Scene scene, Replay replay, CancellationToken token,
        GameGraph<Position, Push>? directed = null)
    {
        int n = scene.Points.Length;
        double end = (double)recipe.Count / recipe.Fps;
        if (LeadPushes is int lead)
        {
            var m = recipe.Motion!;
            var starts = new ReplayClock(recipe.Game, replay, m.Start, m.End, m.WalkWeight, m.PushWeight).PushStarts();
            if (Live != null)
            {
                var motion = LiveExpansion.Bake(scene, starts, lead, FadeSeconds, LayerSeconds,
                    Live.NodesPerSecond, Live.SettleSeconds, recipe.Scene.EdgeLength, end, token, out var times);
                return (times, motion);
            }
            var timesByLayer = new float[n];
            var (origin, layer) = scene.RouteBranches();
            for (int i = 0; i < n; i++)
            {
                if ((i & 1023) == 0) token.ThrowIfCancellationRequested();
                double start = starts[Math.Max(0, origin[i] - lead)];
                // Finish each route node before its incoming push. Let side
                // branches spread outward in waves from that route position.
                timesByLayer[i] = (float)(start - FadeSeconds + LayerSeconds * layer[i]);
            }
            return (timesByLayer, null);
        }
        var births = new float[n];
        var order = Enumerable.Range(0, n);
        if (BreadthFirst)
        {
            directed ??= recipe.Scene.BuildGraph(recipe.Game, replay, token);
            order = order.OrderBy(i => directed.Nodes[i].Depth);
        }

        int rank = 0;
        float startValue = Fraction.At(0), lastValue = Fraction.At(end);
        foreach (int i in order)
        {
            if ((rank & 1023) == 0) token.ThrowIfCancellationRequested();
            float threshold = (float)rank++ / Math.Max(1, n - 1);
            if (threshold <= startValue) births[i] = -1 - FadeSeconds;
            else if (threshold > lastValue) births[i] = (float)end + 1;
            else
            {
                // Invert the monotone curve, including step discontinuities. The
                // result is in seconds so seeking never needs a previous frame.
                double low = 0, high = end;
                for (int j = 0; j < 32; j++)
                {
                    double mid = (low + high) / 2;
                    if (Fraction.At(mid) < threshold) low = mid;
                    else high = mid;
                }
                births[i] = (float)high;
            }
        }
        return (births, null);
    }
}
