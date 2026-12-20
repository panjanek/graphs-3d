using System.Text.Json;
using Graphs3D.Core.Sokoban;
using Graphs3D.Render.OpenGL;

namespace Graphs3D.Cli.Takes;

/// <summary>One birth time per point, shared by every frame and indexed by scene ID.</summary>
internal sealed record Reveal(bool BreadthFirst, Curve Fraction, float FadeSeconds,
    int? LeadPushes = null, float LayerSeconds = 0)
{
    internal static Reveal? Parse(JsonElement e, double duration)
    {
        Recipe.Fields(e, "reveal", "type", "fraction", "fadeSeconds", "leadPushes", "layerSeconds");
        Recipe.Required(e, "type");
        string type = Recipe.Choice(e, "type", "all", "breadth-first", "discovery", "along-route");
        if (type == "all")
        {
            Recipe.Fields(e, "reveal", "type");
            return null;
        }
        float fade = e.TryGetProperty("fadeSeconds", out var value)
            ? (float)Recipe.Number(value, "fadeSeconds", 0, duration) : .3f;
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

    public float[] Bake(Recipe recipe, Scene scene, Replay replay, CancellationToken token)
    {
        int n = scene.Points.Length;
        var births = new float[n];
        if (LeadPushes is int lead)
        {
            var m = recipe.Motion!;
            var starts = new ReplayClock(recipe.Game, replay, m.Start, m.End, m.WalkWeight, m.PushWeight).PushStarts();
            var (origin, layer) = scene.RouteBranches();
            for (int i = 0; i < n; i++)
            {
                if ((i & 1023) == 0) token.ThrowIfCancellationRequested();
                double start = starts[Math.Max(0, origin[i] - lead)];
                // Finish each route node before its incoming push. Let side
                // branches spread outward in waves from that route position.
                births[i] = (float)(start - FadeSeconds + LayerSeconds * layer[i]);
            }
            return births;
        }
        var order = Enumerable.Range(0, n);
        if (BreadthFirst)
        {
            // The original scene cache only stores undirected springs. Recover the
            // directed distances once from the same deterministic selection.
            var graph = recipe.Scene.BuildGraph(recipe.Game, replay, token);
            if (graph.Nodes.Count != n || !graph.Route.SequenceEqual(scene.Route))
                throw new InvalidDataException("Cached scene no longer matches the game graph. Use --rebake.");
            order = order.OrderBy(i => graph.Nodes[i].Depth);
        }

        int rank = 0;
        double end = (double)recipe.Count / recipe.Fps;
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
        return births;
    }
}
