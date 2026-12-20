using System.Diagnostics;
using System.Globalization;
using Graphs3D.Core;
using Graphs3D.Core.Sokoban;
using Graphs3D.Render.OpenGL;

namespace Graphs3D.Cli;

internal static class RenderCommand
{
    public const string Usage = """
        g3d render <level-id|map.txt> --out image.png
                   [--width 1920] [--height 1080] [--ss 2]
                   [--push 0] [--view overview|follow] [--distance 5] [--yaw 0] [--pitch 0]
                   [--max-nodes 10000] [--seed 11] [--iterations 400] [--cache DIR]
                   [--no-board] [--no-route] [--rebake]
        """;

    public static int Run(string[] args, TextWriter output, CancellationToken token)
    {
        if (args is ["render", "--help"])
        {
            output.WriteLine(Usage);
            return 0;
        }
        if (args.Length < 2 || args[1].StartsWith('-')) throw new ArgumentException(Usage);
        string? path = null, cache = null;
        int maxNodes = 10_000, seed = 11, iterations = 400;
        bool follow = false, rebake = false;
        float? distance = null;
        var options = new StillOptions();
        var seen = new HashSet<string>();
        for (int i = 2; i < args.Length; i++)
        {
            string key = args[i];
            if (!seen.Add(key)) throw new ArgumentException($"Duplicate option '{key}'.");
            string Value()
            {
                if (++i >= args.Length || string.IsNullOrWhiteSpace(args[i]) || args[i].StartsWith("--"))
                    throw new ArgumentException($"Missing value for '{key}'.");
                return args[i];
            }
            int Integer(int min, int max) =>
                int.TryParse(Value(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int x) && x >= min && x <= max
                    ? x : throw new ArgumentException($"{key} requires an integer in [{min}, {max}].");
            float Number(float min, float max) =>
                float.TryParse(Value(), NumberStyles.Float, CultureInfo.InvariantCulture, out float x) && x >= min && x <= max
                    ? x : throw new ArgumentException($"{key} requires a number in [{min}, {max}].");
            switch (key)
            {
                case "--out": path = Value(); break;
                case "--cache": cache = Value(); break;
                case "--seed": seed = Integer(0, int.MaxValue); break;
                case "--iterations": iterations = Integer(1, 10000); break;
                case "--max-nodes": maxNodes = Integer(1, 1_000_000); break;
                case "--width": options = options with { Width = Integer(64, 16384) }; break;
                case "--height": options = options with { Height = Integer(64, 16384) }; break;
                case "--ss": options = options with { Samples = Integer(1, 2) }; break;
                case "--push": options = options with { Push = Integer(0, int.MaxValue) }; break;
                case "--yaw": options = options with { Yaw = Number(-360, 360) }; break;
                case "--pitch": options = options with { Pitch = Number(-90, 90) }; break;
                case "--distance": distance = Number(0.5f, 1000); break;
                case "--view":
                    follow = Value() switch
                    {
                        "overview" => false, "follow" => true,
                        _ => throw new ArgumentException("--view must be overview or follow.")
                    };
                    break;
                case "--no-board": options = options with { ShowBoard = false }; break;
                case "--no-route": options = options with { ShowRoute = false }; break;
                case "--rebake": rebake = true; break;
                default: throw new ArgumentException($"Unknown option '{key}'. See 'g3d render --help'.");
            }
        }
        if (path == null || !Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Specify --out with a .png filename.");
        if (!follow && distance.HasValue) throw new ArgumentException("--distance requires --view follow.");
        if (follow) options = options with { FollowDistance = distance ?? 5 };
        token.ThrowIfCancellationRequested();
        var game = Levels.Load(args[1]);
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        cache ??= Path.Combine(directory, ".g3d");
        string file = Path.Combine(cache, SceneCache.Key(game, maxNodes, seed, iterations) + ".scene");
        var timer = Stopwatch.StartNew();
        Scene? scene = null;
        Replay replay;
        if (!rebake && File.Exists(file))
        {
            (scene, replay) = SceneCache.Load(file, game);
            output.WriteLine($"Loaded scene {file}");
        }
        else
        {
            var solution = SokobanSolver.Solve(game, cancellationToken: token);
            if (!solution.Solved) throw new ArgumentException($"A solution is required for rendering ({solution.Status}).");
            replay = Replay.FromPushes(game, solution.Moves);
            if (maxNodes < replay.Positions.Count)
                throw new ArgumentException($"The solution needs {replay.Positions.Count} nodes. Increase --max-nodes.");
            output.WriteLine($"Solved in {timer.Elapsed.TotalSeconds:F2}s ({solution.Status}).");
        }
        if (options.Push > replay.Pushes) throw new ArgumentException($"--push must be between 0 and {replay.Pushes}.");
        using var context = new OffscreenContext();
        output.WriteLine(context.Device);
        if (scene == null)
        {
            timer.Restart();
            var graph = GraphBuilder.Build(game, game.IsTerminal, maxNodes, replay.Positions, token, expandFromRoute: true);
            output.WriteLine($"Built {graph.Nodes.Count} nodes, {graph.Edges.Count} directed edges in {timer.Elapsed.TotalSeconds:F2}s.");
            timer.Restart();
            scene = ForceLayout.Bake(graph, seed, iterations, token);
            SceneCache.Save(file, scene, replay);
            output.WriteLine($"Settled {iterations} iterations in {timer.Elapsed.TotalSeconds:F2}s. Saved {file}");
        }
        token.ThrowIfCancellationRequested();
        timer.Restart();
        using var renderer = new StillRenderer(scene);
        Directory.CreateDirectory(directory);
        Export.WriteFile(directory, Path.GetFileName(path), stream =>
            renderer.WritePng(stream, options, new SokobanBoard(game, replay)));
        output.WriteLine($"{scene.Points.Length} nodes, {scene.Links.Length} links, push {options.Push}/{replay.Pushes}. " +
            $"Rendered {options.Width}x{options.Height} in {timer.Elapsed.TotalSeconds:F2}s to {Path.GetFullPath(path)}");
        return 0;
    }
}
