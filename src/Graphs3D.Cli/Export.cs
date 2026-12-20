using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Graphs3D.Core;
using Graphs3D.Core.Sokoban;

namespace Graphs3D.Cli;

internal static class Export
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public static string Report(string level, SolveResult result, Replay? replay, GameGraph<Position, Push>? graph)
    {
        var description = result.Status switch
        {
            SolveStatus.Optimal => "Optimal (fewest pushes)",
            SolveStatus.Feasible => "Feasible (goal-room packing, optimality unproven)",
            SolveStatus.Unsolvable => "Unsolvable",
            _ => "Expansion budget exhausted (outcome unknown)"
        };
        var report = new StringBuilder()
            .AppendLine($"Sokoban / {level}")
            .AppendLine(description)
            .AppendLine($"Search: {result.Expanded} expanded, {result.Discovered} discovered");
        if (replay != null)
            report.AppendLine($"Verified: {replay.Pushes} pushes, {replay.Walks} walks")
                  .AppendLine($"Moves: {replay.Moves}");
        if (graph != null)
        {
            report.AppendLine($"Graph ({(graph.Complete ? "complete" : "partial")}): {graph.Nodes.Count} nodes, {graph.Edges.Count} directed edges");
            foreach (var label in Enum.GetValues<Reachability>())
                report.AppendLine($"  {label}: {graph.Nodes.Count(n => n.Goal == label)}");
        }
        return report.ToString();
    }

    public static void Write(string directory, string level, SokobanGame game, SolveResult result, Replay? replay,
        GameGraph<Position, Push> graph, string report)
    {
        Directory.CreateDirectory(directory);
        const int version = 1;
        var board = new { game.Rows, game.Cells, game.Player, boxes = game.Initial.Boxes.Indices(), goals = game.Goals.Indices() };
        var solution = new
        {
            version, game = "sokoban", level, board,
            result.Status, result.Expanded, result.Discovered,
            moves = replay?.Moves, pushes = replay?.Pushes, walks = replay?.Walks, graph.Route
        };
        var scene = new
        {
            version, game = "sokoban", level, board, graph.Complete, graph.Route,
            nodes = graph.Nodes.Select((node, id) => new
            {
                id, node.Depth, boxes = node.State.Boxes.Indices(), node.State.Region,
                solved = game.IsTerminal(node.State), node.Goal, node.HasOmittedMoves
            }),
            edges = graph.Edges
        };

        WriteFile(directory, "graph.json", stream => JsonSerializer.Serialize(stream, scene, Json));
        WriteFile(directory, "replay.json", stream => JsonSerializer.Serialize(stream, solution, Json));
        WriteFile(directory, "report.txt", stream => stream.Write(Encoding.UTF8.GetBytes(report)));
    }

    internal static void WriteFile(string directory, string name, Action<Stream> write)
    {
        string path = Path.Combine(directory, name);
        string temporary = Path.Combine(directory, Path.GetRandomFileName());
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                write(stream);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
