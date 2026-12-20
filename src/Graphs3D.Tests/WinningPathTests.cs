using Graphs3D.Core;

namespace Graphs3D.Tests;

public class WinningPathTests
{
    // Primary route visits 0..6. Ignore reachability labels, as an incomplete
    // graph can still contain a fully verifiable route to the goal.
    private static GameGraph<int, int> Graph(params (int From, int To)[] branches)
    {
        var route = Enumerable.Range(0, 7).ToArray();
        var edges = route.Skip(1).Select(i => new Edge<int>(i - 1, i, i))
            .Concat(branches.Select(e => new Edge<int>(e.From, e.To, e.To))).ToArray();
        var nodes = Enumerable.Range(0, 20).Select(i => new GraphNode<int>(i, 0, true, Reachability.Unknown));
        return new(nodes.ToArray(), edges, route);
    }

    [Test]
    public void FollowsDirectedMovesAndRejectsCyclesLongerDetoursAndShortcutsWithoutInterior()
    {
        var graph = Graph((0, 7), (6, 7), (7, 8), (8, 7), (0, 5), (1, 9), (9, 10), (10, 3));
        Assert.That(WinningPaths.Find(graph, minSpan: 2), Is.Empty);
        Assert.Throws<OperationCanceledException>(() => WinningPaths.Find(graph, token: new(true)));
    }

    [Test]
    public void RanksWideForkFirstAndAllowsTwoForksToMeetAtAJunction()
    {
        var graph = Graph((0, 7), (7, 2), (2, 8), (8, 9), (9, 10), (10, 6), (9, 8), (9, 5));
        var paths = WinningPaths.Find(graph, count: 2, minSpan: 2);
        Assert.That(paths[0].Nodes, Is.EqualTo(new[] { 2, 8, 9, 10, 6 }));
        Assert.That(paths[1].Nodes, Is.EqualTo(new[] { 0, 7, 2 }));
        Assert.That(WinningPaths.Find(graph, from: 2, to: 5).Single().Nodes, Is.EqualTo(new[] { 2, 8, 9, 5 }));
        Assert.That(WinningPaths.Find(graph, from: 3), Is.Empty);
        Assert.That(WinningPaths.Find(graph, minSpan: 5), Is.Empty);
    }

    [Test]
    public void TiesFavorDistinctStatesAndSecondPathCannotReuseTheFirstInterior()
    {
        var graph = Graph((1, 7), (7, 8), (8, 4), (7, 9), (9, 4), (1, 10), (10, 11), (11, 4));
        var paths = WinningPaths.Find(graph, count: 2, separation: (a, b) => a == 9 && b == 3 ? 1 : 0);
        Assert.That(paths[0].Nodes, Is.EqualTo(new[] { 1, 7, 9, 4 }));
        Assert.That(paths[1].Nodes, Is.EqualTo(new[] { 1, 10, 11, 4 }));
    }

    [Test]
    public void CanImproveAnUnprovenPrimaryRoute()
    {
        var path = WinningPaths.Find(Graph((1, 7), (7, 5))).Single();
        Assert.That((path.Split, path.Rejoin), Is.EqualTo((1, 5)));
        Assert.That(path.Nodes, Is.EqualTo(new[] { 1, 7, 5 }));
    }
}
