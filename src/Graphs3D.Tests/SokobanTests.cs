using System.Text.Json;
using Graphs3D.Core;
using Graphs3D.Core.Sokoban;

namespace Graphs3D.Tests;

public class SokobanTests
{
    // Legal routes from the independent CPU experiment. Pin tie order for camera anchors.
    private static readonly Dictionary<string, string> Routes = JsonSerializer.Deserialize<Dictionary<string, string>>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "SokobanRoutes.json")))!;

    public static IEnumerable<string> MapNames => Routes.Keys;

    [Test]
    public void EmbeddedLevelsMatchFixtures()
    {
        Assert.That(Levels.Names, Is.EquivalentTo(Routes.Keys));
        Assert.That(Levels.Names, Has.Count.EqualTo(13));
    }

    [TestCaseSource(nameof(MapNames))]
    public void SolvesAndReplaysBundledMap(string level)
    {
        var game = Levels.Load(level);
        var result = SokobanSolver.Solve(game);
        Assert.That(result.Status, Is.EqualTo(level == "classic2" ? SolveStatus.Feasible : SolveStatus.Optimal));
        var replay = Replay.FromPushes(game, result.Moves);
        Assert.That(replay.Moves, Is.EqualTo(Routes[level]));
        Assert.That(replay.Positions, Has.Count.EqualTo(result.Moves.Count + 1));
        Assert.That(game.IsTerminal(replay.Positions[^1]), Is.True);
        for (int i = 0; i < result.Moves.Count; i++)
            Assert.That(game.Successors(replay.Positions[i]),
                Does.Contain(new Transition<Position, Push>(result.Moves[i], replay.Positions[i + 1])));
    }

    [TestCase("online45", 79, 158, 20, 14)]
    [TestCase("online27", 133, 367, 41, 8)]
    [TestCase("online14", 107, 160, 49, 13)]
    [TestCase("online7", 34, 56, 15, 11)]
    [TestCase("online5", 100, 247, 17, 8)]
    [TestCase("test1", 33, 58, 10, 8)]
    [TestCase("test2", 20, 31, 12, 5)]
    public void MinimumPushesAgreeWithExhaustiveBreadthFirstSearch(string id, int nodes, int edges, int wins, int pushes)
    {
        var game = Levels.Load(id);
        var graph = GraphBuilder.Build(game, game.IsTerminal, nodes);
        Assert.That(graph.Complete, Is.True);
        Assert.That(graph.Nodes, Has.Count.EqualTo(nodes));
        Assert.That(graph.Nodes.Select(n => n.State), Is.Unique);
        Assert.That(graph.Edges, Has.Count.EqualTo(edges));
        Assert.That(graph.Nodes.Count(n => n.Goal == Reachability.Reachable), Is.EqualTo(wins));
        Assert.That(graph.Nodes.Any(n => n.Goal == Reachability.Unknown), Is.False);
        int distance = graph.Nodes.Where(n => game.IsTerminal(n.State)).Min(n => n.Depth);
        Assert.That(distance, Is.EqualTo(pushes));
        Assert.That(SokobanSolver.Solve(game, mode: SolveMode.Optimal).Moves, Has.Count.EqualTo(distance));
    }

    [Test]
    public void TruncatedGraphReservesTheRouteAndKeepsTranspositions()
    {
        var game = Levels.Load("online45");
        var replay = Replay.Verify(game, Routes["online45"]);
        var graph = GraphBuilder.Build(game, game.IsTerminal, 15, replay.Positions);
        Assert.That(graph.Complete, Is.False);
        Assert.That(graph.Route.Select(i => graph.Nodes[i].State), Is.EqualTo(replay.Positions));
        Assert.That(graph.Nodes.All(n => n.Goal == Reachability.Reachable), Is.True);
        for (int i = 0; i < graph.Route.Count; i++)
        {
            var state = graph.Nodes[i].State;
            var expected = game.Successors(state).Where(t => replay.Positions.Contains(t.Target));
            var actual = graph.Edges.Where(e => e.From == i)
                .Select(e => new Transition<Position, Push>(e.Move, graph.Nodes[e.To].State));
            Assert.That(actual, Is.EquivalentTo(expected));
        }
        Assert.Throws<ArgumentException>(() => GraphBuilder.Build(game, game.IsTerminal, 14, replay.Positions));
    }

    [Test]
    public void MissingBranchesAreNotProofOfDeadlock()
    {
        var game = Levels.Load("online45");
        var graph = GraphBuilder.Build(game, game.IsTerminal, 2);
        Assert.That(graph.Nodes[0].Goal, Is.EqualTo(Reachability.Unknown));
        Assert.That(graph.Nodes[0].HasOmittedMoves, Is.True);
    }

    [Test]
    public void WalkingUsesActualArrivalsEvenWhenPositionsMerge()
    {
        var game = Levels.Parse("""
            3,2
            #######
            #     #
            #     #
            #  * .#
            #     #
            #     #
            #######
            """);
        int box = game.Initial.Boxes.Indices().Single();
        var down = Replay.FromPushes(game, [new(box, 'D'), new(box + 5, 'U'), new(box, 'R'), new(box + 1, 'R')]);
        var up = Replay.FromPushes(game, [new(box, 'U'), new(box - 5, 'D'), new(box, 'R'), new(box + 1, 'R')]);
        Assert.That(down.Positions[2], Is.EqualTo(game.Initial));
        Assert.That(up.Positions[2], Is.EqualTo(game.Initial));
        Assert.That(down.Moves, Does.EndWith("UluRR"));
        Assert.That(up.Moves, Does.EndWith("DldRR"));
    }

    [Test]
    public void SolvedRootHasZeroMovesAndNoOutgoingEdges()
    {
        var game = Levels.Parse("1,1\r\n#####\r\n# + #\r\n#####\r\n");
        var result = SokobanSolver.Solve(game, 0);
        Assert.That(result.Status, Is.EqualTo(SolveStatus.Optimal));
        Assert.That(Replay.FromPushes(game, result.Moves).Moves, Is.Empty);
        var graph = GraphBuilder.Build(game, game.IsTerminal, 1);
        Assert.That(graph.Edges, Is.Empty);
        Assert.That(graph.Nodes.Single().Goal, Is.EqualTo(Reachability.Reachable));
    }

    [Test]
    public void BudgetExhaustionAndUnsolvabilityAreDistinct()
    {
        var stuck = Levels.Parse("2,1\n#####\n#* .#\n#####");
        Assert.That(SokobanSolver.Solve(stuck).Status, Is.EqualTo(SolveStatus.Unsolvable));
        var limited = SokobanSolver.Solve(Levels.Load("classic2"), 165, SolveMode.Optimal);
        Assert.That(limited.Status, Is.EqualTo(SolveStatus.BudgetExceeded));
        Assert.That(limited.Expanded, Is.EqualTo(165));
        Assert.That(limited.Moves, Is.Empty);
        var auto = SokobanSolver.Solve(Levels.Load("classic2"), 2);
        Assert.That(auto.Status, Is.EqualTo(SolveStatus.BudgetExceeded));
        Assert.That(auto.Expanded, Is.EqualTo(2));
    }

    [Test]
    public void MapMayExceed128PlayableCells()
    {
        string wall = new('#', 135);
        var game = Levels.Parse($"1,1\n{wall}\n#{new string(' ', 131)}*.#\n{wall}");
        Assert.That(game.Cells, Has.Count.EqualTo(133));
        var result = SokobanSolver.Solve(game);
        Assert.That(result.Status, Is.EqualTo(SolveStatus.Optimal));
        Assert.That(Replay.FromPushes(game, result.Moves).Moves, Is.EqualTo(new string('r', 130) + "R"));
    }

    [TestCase("not a header\n###")]
    [TestCase("1,1\n#####\n#  .#\n#####")]
    [TestCase("1,1\n#####\n#   #\n#####")]
    [TestCase("1,1\n#####\n#* .#\n#####")]
    [TestCase("0,0\n#####\n# *.#\n#####")]
    [TestCase("1,1\n#####\n# *.\n#####")]
    [TestCase("1,1\n#####\n# $.#\n#####")]
    [TestCase("1,1\n#####\n# *.#\n#####.")]
    public void RejectsMalformedMaps(string text) => Assert.Throws<InvalidDataException>(() => Levels.Parse(text));

    [TestCase("r")]
    [TestCase("l")]
    [TestCase("RX")]
    [TestCase("")]
    [TestCase("Rr")]
    public void RejectsIllegalOrIncompleteReplay(string moves)
    {
        var game = Levels.Parse("1,1\n#####\n# *.#\n#####");
        Assert.Throws<InvalidDataException>(() => Replay.Verify(game, moves));
    }
}
