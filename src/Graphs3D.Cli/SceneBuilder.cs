using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Graphs3D.Core;
using Graphs3D.Core.Sokoban;
using Graphs3D.Render.OpenGL;

namespace Graphs3D.Cli;

internal sealed record SceneSettings(int MaxNodes = 10000, int Seed = 11, int Iterations = 400,
    SolveMode Mode = SolveMode.Auto, int MaxExpanded = 500000, int MaxSideMoves = int.MaxValue,
    bool StopAtDeadlocks = false, float EdgeLength = 1, int? Radius = null,
    bool TerminalLosses = false, float RouteSpacing = 0)
{
    internal GameGraph<Position, Push> BuildGraph(SokobanGame game, Replay replay, CancellationToken token) =>
        GraphBuilder.Build(game, game.IsTerminal, MaxNodes, replay.Positions, token,
            expandFromRoute: true, maxSideMoves: MaxSideMoves,
            deadEnd: StopAtDeadlocks || TerminalLosses ? game.CreateDeadlockTest() : null,
            radius: Radius, terminalLosses: TerminalLosses);

    internal string Key(SokobanGame game)
    {
        string key = SceneCache.Key(game, MaxNodes, Seed, Iterations);
        // Keep the original still-image caches usable as take inputs.
        if (this == new SceneSettings(MaxNodes, Seed, Iterations)) return key;
        string input = FormattableString.Invariant($"{key}|{Mode}|{MaxExpanded}|{MaxSideMoves}|{StopAtDeadlocks}|{EdgeLength:R}");
        if (Radius.HasValue || TerminalLosses || RouteSpacing != 0)
            input += FormattableString.Invariant($"|{Radius}|{TerminalLosses}|{RouteSpacing:R}");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)));
    }
}

internal sealed class SceneBuilder(SokobanGame game, SceneSettings settings, TextWriter output, CancellationToken token,
    RunStats? stats = null) : IDisposable
{
    private OffscreenContext? context;

    public string UseGpu()
    {
        if (context == null)
        {
            context = new OffscreenContext();
            if (stats != null) stats.Device = context.Device;
            output.WriteLine(context.Device);
        }
        return context.Device;
    }

    public void Dispose() => context?.Dispose();

    public Replay Solve()
    {
        var timer = Stopwatch.StartNew();
        var solution = SokobanSolver.Solve(game, settings.MaxExpanded, settings.Mode, token);
        if (!solution.Solved) throw new ArgumentException($"A solution is required for rendering ({solution.Status}).");
        var replay = Replay.FromPushes(game, solution.Moves);
        if (stats != null) stats.SolveMs = timer.Elapsed.TotalMilliseconds;
        if (settings.MaxNodes < replay.Positions.Count)
            throw new ArgumentException($"The solution needs {replay.Positions.Count} nodes. Increase the graph limit.");
        output.WriteLine($"Solved in {timer.Elapsed.TotalSeconds:F2}s ({solution.Status}, {replay.Pushes} pushes, {replay.Walks} walks).");
        return replay;
    }

    public (Scene Scene, Replay Replay) LoadOrBake(string file, bool rebake, Action<Replay>? validate = null,
        Action<GameGraph<Position, Push>>? onBuilt = null)
    {
        token.ThrowIfCancellationRequested();
        if (!rebake && File.Exists(file))
        {
            long start = Stopwatch.GetTimestamp();
            var cached = SceneCache.Load(file, game);
            if (stats != null)
            {
                stats.Cached = true;
                stats.LoadMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            validate?.Invoke(cached.Replay);
            output.WriteLine($"Loaded scene {file}");
            return cached;
        }

        var replay = Solve();
        validate?.Invoke(replay);
        var timer = Stopwatch.StartNew();
        var graph = settings.BuildGraph(game, replay, token);
        onBuilt?.Invoke(graph);
        if (stats != null) stats.GraphMs = timer.Elapsed.TotalMilliseconds;
        output.WriteLine($"Built {graph.Nodes.Count} nodes, {graph.Edges.Count} directed edges in {timer.Elapsed.TotalSeconds:F2}s.");
        UseGpu();
        timer.Restart();
        var scene = ForceLayout.Bake(graph, settings.Seed, settings.Iterations, token, stats?.Graphics, settings.RouteSpacing);
        if (stats != null)
        {
            stats.Iterations = settings.Iterations;
            stats.LayoutMs = timer.Elapsed.TotalMilliseconds;
        }
        if (settings.EdgeLength != 1)
            for (int i = 0; i < scene.Points.Length; i++) scene.Points[i].Xyz *= settings.EdgeLength;
        SceneCache.Save(file, scene, replay);
        output.WriteLine($"Settled {settings.Iterations} iterations in {timer.Elapsed.TotalSeconds:F2}s. Saved {file}");
        return (scene, replay);
    }
}
