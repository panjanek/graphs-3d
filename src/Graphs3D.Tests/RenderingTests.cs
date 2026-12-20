using Graphs3D.Cli;
using Graphs3D.Core;
using Graphs3D.Core.Sokoban;
using Graphs3D.Render.OpenGL;
using OpenTK.Mathematics;

namespace Graphs3D.Tests;

public class RenderingTests
{
    private static readonly SokobanGame Small = Levels.Load("online45");
    private static readonly Replay Route = Replay.FromPushes(Small, SokobanSolver.Solve(Small).Moves);
    private static readonly GameGraph<Position, Push> Graph =
        GraphBuilder.Build(Small, Small.IsTerminal, 100, Route.Positions, expandFromRoute: true);

    [Test]
    public void FullGraphRetainsDepthsAndLabelsWithRouteFirst()
    {
        var bfs = GraphBuilder.Build(Small, Small.IsTerminal, 100);
        Assert.That(Graph.Nodes, Is.EquivalentTo(bfs.Nodes));
        Assert.That(Graph.Edges, Has.Count.EqualTo(158));
        var scene = Scene.Prepare(Graph, 31);
        Assert.That(scene.Links, Has.Length.EqualTo(136));
        Assert.That(scene.Links, Is.Unique);
        Assert.That(scene.Links.All(l => l.A < l.B), Is.True);
        Assert.That(scene.Points.Count(p => p.W == -2), Is.EqualTo(59));
        Assert.That(scene.Points.Count(p => p.W == -1), Is.EqualTo(5));
        Assert.That(scene.Points, Is.EqualTo(Scene.Prepare(Graph, 31).Points));
        Assert.That(scene.Points, Is.Not.EqualTo(Scene.Prepare(Graph, 1).Points));
    }

    [Test]
    public void CappedGraphExpandsBranchesNearTheEndOfClassic1()
    {
        var game = Levels.Load("classic1");
        var replay = Replay.FromPushes(game, SokobanSolver.Solve(game).Moves);
        var graph = GraphBuilder.Build(game, game.IsTerminal, 1000, replay.Positions, expandFromRoute: true);
        Assert.That(graph.Nodes, Has.Count.EqualTo(1000));
        Assert.That(graph.Nodes.All(n => n.Depth < int.MaxValue), Is.True);
        Assert.That(graph.Nodes[graph.Route[^1]].Depth, Is.EqualTo(103));
        Assert.That(graph.Edges.Any(e => graph.Route.Skip(80).Contains(e.From) && !graph.Route.Contains(e.To)), Is.True);
        Assert.That(graph.Nodes.Any(n => n.Goal == Reachability.Unknown), Is.True);
        Assert.That(replay.Positions[44].Boxes.Indices().Count(game.Goals.Contains), Is.Zero);
        Assert.That(replay.Positions[45].Boxes.Indices().Count(game.Goals.Contains), Is.EqualTo(1));
    }

    [Test]
    public void BoardAndFollowTargetTrackEveryArrivalIncludingTheLastPush()
    {
        var scene = Scene.Prepare(Graph, 31);
        Assert.That(Route.PlayerAt(Small, 0), Is.EqualTo(Small.Player));
        for (int i = 0; i <= Route.Pushes; i++)
        {
            int id = scene.Route[i];
            Assert.That(Graph.Nodes[id].State, Is.EqualTo(Route.Positions[i]));
            Assert.That(scene.Points[id].W, Is.EqualTo(i + 1));
            if (i > 0)
            {
                var edge = Graph.Edges.Single(e => e.From == scene.Route[i - 1] && e.To == id);
                Assert.That(Route.PlayerAt(Small, i), Is.EqualTo(edge.Move.Box));
                Assert.That(scene.Links, Does.Contain(new Link(edge.From, edge.To)));
            }

            var options = new StillOptions(Push: i, Yaw: -33, Pitch: 11, FollowDistance: 5);
            var view = Camera.Frame(scene, options);
            var target = view.Eye + view.Forward * 5;
            Assert.That((scene.Points[id].Xyz - target).Length, Is.LessThan(1e-5));
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => Route.PlayerAt(Small, Route.Pushes + 1));
    }

    [TestCase(1920, 1080, 0, 0)]
    [TestCase(1280, 720, -42, 18)]
    [TestCase(720, 1280, 90, -90)]
    public void OverviewClearsInsetAndScreenEdges(int width, int height, int yaw, int pitch)
    {
        var scene = Scene.Prepare(Graph, 31);
        var board = new SokobanBoard(Small, Route).Footprint(width, height);
        var view = Camera.Frame(scene, new StillOptions(width, height, Yaw: yaw, Pitch: pitch), board);
        foreach (var point in scene.Points)
        {
            var relative = point.Xyz - view.Eye;
            float depth = Vector3.Dot(relative, view.Forward);
            float x = width * .5f + view.Focal * Vector3.Dot(relative, view.Right) / depth;
            float y = height * .5f + view.Focal * Vector3.Dot(relative, view.Up) / depth;
            Assert.That(depth, Is.Positive);
            Assert.That(x, Is.InRange(0, width));
            Assert.That(y, Is.InRange(0, height));
            Assert.That(x > board.X || y > board.Y, Is.True);
        }
    }

    [Test]
    public void CacheDependsOnMapAndLayoutInputs()
    {
        var key = SceneCache.Key(Small, 100, 31, 400);
        Assert.That(SceneCache.Key(Levels.Load("online45"), 100, 31, 400), Is.EqualTo(key));
        Assert.That(SceneCache.Key(Levels.Load("classic1"), 100, 31, 400), Is.Not.EqualTo(key));
        Assert.That(SceneCache.Key(Small, 101, 31, 400), Is.Not.EqualTo(key));
        Assert.That(SceneCache.Key(Small, 100, 32, 400), Is.Not.EqualTo(key));
        Assert.That(SceneCache.Key(Small, 100, 31, 401), Is.Not.EqualTo(key));
    }

    [Test]
    public void CachePreservesPositionsAndReplayAndRejectsDamage()
    {
        var scene = Scene.Prepare(Graph, 31);
        string file = Path.GetTempFileName();
        try
        {
            SceneCache.Save(file, scene, Route);
            var (restored, replay) = SceneCache.Load(file, Small);
            Assert.That(restored.Points, Is.EqualTo(scene.Points));
            Assert.That(restored.Links, Is.EqualTo(scene.Links));
            Assert.That(restored.Route, Is.EqualTo(scene.Route));
            Assert.That(replay.Moves, Is.EqualTo(Route.Moves));
            Assert.That(replay.Positions, Is.EqualTo(Route.Positions));

            scene.Links[0] = new(-1, 0);
            SceneCache.Save(file, scene, Route);
            Assert.Throws<InvalidDataException>(() => SceneCache.Load(file, Small));
            File.WriteAllBytes(file, [1]);
            Assert.Throws<InvalidDataException>(() => SceneCache.Load(file, Small));
        }
        finally { File.Delete(file); }
    }
}
