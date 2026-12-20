using System.Text.Json;
using Graphs3D.Core;
using Graphs3D.Core.Sokoban;

namespace Graphs3D.Cli.Takes;

// Persist the entire verified walk/push string for inspection, but draw only the fork.
internal sealed record AlternativePath(int Split, int Rejoin, int[] Nodes, string Moves);

internal sealed record AlternativeSettings(int Count, int MinSpan, int FromPush, int? ToPush)
{
    internal static AlternativeSettings Parse(JsonElement e)
    {
        Recipe.Fields(e, "alternatives", "count", "minSpan", "fromPush", "toPush");
        int from = Recipe.Integer(e, "fromPush", 0, 1000000, 0);
        int? to = e.TryGetProperty("toPush", out _) ? Recipe.Integer(e, "toPush", from + 1, 1000000, 0) : null;
        return new(Recipe.Integer(e, "count", 1, 2, 1), Recipe.Integer(e, "minSpan", 2, 1000000, 3), from, to);
    }

    internal AlternativePath[] Find(SokobanGame game, GameGraph<Position, Push> graph, CancellationToken token)
    {
        if (FromPush >= graph.Route.Count || ToPush >= graph.Route.Count)
            throw new InvalidDataException($"Alternative interval exceeds solution[{graph.Route.Count - 1}].");
        var paths = WinningPaths.Find(graph, Count, MinSpan, FromPush, ToPush, Position.BoxDifference, token);
        return paths.Select(Verify).ToArray();

        AlternativePath Verify(WinningSegment path)
        {
            // The same canonical region can be entered on different player
            // squares. Recompute the walks after the join as well as inside it.
            var states = graph.Route.Take(path.Split).Concat(path.Nodes).Concat(graph.Route.Skip(path.Rejoin + 1))
                .Select(id => graph.Nodes[id].State).ToArray();
            var moves = new List<Push>();
            for (int i = 1; i < states.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                foreach (var move in game.Successors(states[i - 1]))
                    if (move.Target == states[i])
                    {
                        moves.Add(move.Move);
                        break;
                    }
                if (moves.Count != i) throw new InvalidDataException($"Illegal alternative push at {i}.");
            }
            var replay = Replay.FromPushes(game, moves);
            if (!states.SequenceEqual(replay.Positions)) throw new InvalidDataException("Alternative replay diverged.");
            return new(path.Split, path.Rejoin, path.Nodes, replay.Moves);
        }
    }

    internal void Report(AlternativePath[] paths, TextWriter output)
    {
        for (int i = 0; i < paths.Length; i++)
        {
            var p = paths[i];
            output.WriteLine($"Alternative {i + 1}: solution[{p.Split}] -> solution[{p.Rejoin}], " +
                $"{p.Nodes.Length - 1} pushes on branch, {p.Moves.Count(char.IsUpper)} pushes in verified solution.");
        }
        if (paths.Length < Count)
            output.WriteLine($"Found {paths.Length} of {Count} requested alternatives in this graph. " +
                "Try a larger graph or a smaller minSpan.");
    }
}
