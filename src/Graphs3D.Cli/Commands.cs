using System.Globalization;
using System.Text.Json;
using Graphs3D.Cli.Takes;
using Graphs3D.Core;
using Graphs3D.Core.Sokoban;

namespace Graphs3D.Cli;

public static class Commands
{
    private const string Usage = """
        g3d list
        g3d recipe check take.json
        g3d bake take.json
        g3d strip take.json --out strip.png
        g3d take take.json --out DIR                   See 'g3d take --help' for options.
        g3d render <level-id|map.txt> --out image.png    See 'g3d render --help' for options.
        g3d solve <level-id|map.txt> [--mode auto|optimal] [--max-expanded N]
                                     [--out DIR [--max-nodes N]]

        auto      Try goal-room packing on matching maps, otherwise use exact A*.
        optimal   Search only for a proven minimum-push solution.

        Search defaults to 500000 expansions. With --out, write report.txt,
        replay.json and graph.json. The graph defaults to at most 10000 nodes
        and always includes the solution. Use 'g3d list' for bundled levels.
        """;

    public static int Run(string[] args, TextWriter output, TextWriter error, CancellationToken token = default)
    {
        try
        {
            if (args is [] or ["-h" or "--help" or "help"] or ["solve", "--help"])
            {
                output.WriteLine(Usage);
                return 0;
            }
            if (args is ["list"])
            {
                foreach (string name in Levels.Names) output.WriteLine(name);
                return 0;
            }

            if (args[0] == "render") return RenderCommand.Run(args, output, token);
            if (args[0] is "recipe" or "bake" or "take" or "strip") return TakeCommand.Run(args, output, token);
            if (args.Length < 2 || args[0] != "solve" || args[1].StartsWith('-'))
                throw new ArgumentException("Unknown command or missing arguments. See 'g3d --help'.");

            var mode = SolveMode.Auto;
            int maxExpanded = 500_000, maxNodes = 10_000;
            string? directory = null;
            var seen = new HashSet<string>();
            for (int i = 2; i < args.Length; i += 2)
            {
                string key = args[i];
                if (!seen.Add(key)) throw new ArgumentException($"Duplicate option '{key}'.");
                if (i + 1 == args.Length || string.IsNullOrWhiteSpace(args[i + 1]) || args[i + 1].StartsWith("--"))
                    throw new ArgumentException($"Missing value for '{key}'.");
                string value = args[i + 1];
                switch (key)
                {
                    case "--out": directory = value; break;
                    case "--max-expanded": maxExpanded = Limit(key, value, 0); break;
                    case "--max-nodes": maxNodes = Limit(key, value, 1); break;
                    case "--mode":
                        mode = value switch
                        {
                            "auto" => SolveMode.Auto,
                            "optimal" => SolveMode.Optimal,
                            _ => throw new ArgumentException("--mode must be auto or optimal.")
                        };
                        break;
                    default: throw new ArgumentException($"Unknown option '{key}'. See 'g3d --help'.");
                }
            }
            if (directory == null && seen.Contains("--max-nodes"))
                throw new ArgumentException("--max-nodes requires --out.");

            var game = Levels.Load(args[1]);
            var result = SokobanSolver.Solve(game, maxExpanded, mode, token);
            var replay = result.Solved ? Replay.FromPushes(game, result.Moves) : null;
            var graph = directory == null ? null :
                GraphBuilder.Build(game, game.IsTerminal, maxNodes, replay?.Positions, token);

            var level = Path.GetFileName(args[1]);
            var report = Export.Report(level, result, replay, graph);
            output.Write(report);
            if (directory != null)
            {
                Export.Write(directory, level, game, result, replay, graph!, report);
                output.WriteLine($"Saved to {Path.GetFullPath(directory)}");
            }
            return result.Status switch
            {
                SolveStatus.Unsolvable => 2,
                SolveStatus.BudgetExceeded => 3,
                _ => 0
            };
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            error.WriteLine("Cancelled.");
            return 130;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or InvalidDataException or UnauthorizedAccessException
            or InvalidOperationException or DllNotFoundException or JsonException or FormatException)
        {
            error.WriteLine($"g3d: {ex.Message}");
            return 1;
        }
    }

    private static int Limit(string key, string value, int minimum)
    {
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int limit) || limit < minimum)
            throw new ArgumentException($"{key} requires an integer >= {minimum}.");
        return limit;
    }
}
