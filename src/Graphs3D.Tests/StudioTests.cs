using Graphs3D.Cli;
using Graphs3D.Cli.Takes;
using Graphs3D.Core;
using Graphs3D.Core.Sokoban;
using Graphs3D.Render.OpenGL;
using OpenTK.Mathematics;

namespace Graphs3D.Tests;

public class StudioTests
{
    private const string Shot = """
        {
          "version":1,"duration":4,"fps":60,
          "scene":{"version":1,"game":{"type":"sokoban","level":"online45"},
            "graph":{"type":"solution-neighborhood","radius":2,"deadEnds":"terminal"},
            "layout":{"type":"force","routeSpacing":0.8}},
          "motion":{"type":"replay","start":0.3,"end":3.5,"pushWeight":5},
          "camera":{"type":"follow","lock":"soft","safeFrame":0.38,"fovDeg":24,"pitchDeg":57},
          "look":{"palette":"signal","nodeFraction":0.4,"edgeOpacity":0.6,"deadOpacity":0.7},
          "reveal":{"type":"along-route","leadPushes":0,"layerSeconds":0.08,"fadeSeconds":0.2}
        }
        """;

    private string dir = null!;
    [SetUp]
    public void Start() => dir = Directory.CreateTempSubdirectory("g3d-studio-").FullName;

    [TearDown]
    public void End() => Directory.Delete(dir, true);

    private Recipe Load(string text = Shot)
    {
        string path = Path.Combine(dir, "shot.json");
        File.WriteAllText(path, text);
        return Recipe.Load(path);
    }

    private static Replay Solve(Recipe recipe) =>
        Replay.FromPushes(recipe.Game, SokobanSolver.Solve(recipe.Game).Moves);

    [Test]
    public void BakeAndReloadTwoPlayableAlternativesWithoutChangingThePrimary()
    {
        string text = Shot.Replace("online45", "online5").Replace("\"radius\":2,", "");
        var plain = Load(text);
        var recipe = Load(text.Replace("\"nodeFraction\":0.4", """
            "nodeFraction":0,"alternatives":{"count":2},
            "colors":{"alternative":"#FF0000","alternative2":"#0000FF"}
            """));
        Assert.That(recipe.Scene.Key(recipe.Game), Is.EqualTo(plain.Scene.Key(plain.Game)));
        Assert.That(recipe.Style.Alternative, Is.EqualTo(Vector3.UnitX));
        Assert.That(recipe.Style.Alternative2, Is.EqualTo(Vector3.UnitZ));
        var replay = Solve(recipe);
        var graph = recipe.Scene.BuildGraph(recipe.Game, replay, default);
        var scene = Scene.Prepare(graph, 11);
        string file = Path.Combine(dir, "test.scene");
        SceneCache.Save(file, scene, replay);
        var (plan, hash) = TakePlan.LoadOrBake(recipe, scene, replay, file, false, TextWriter.Null, default);
        Assert.That(plan.Frames, Is.EqualTo(TakePlan.Build(plain, scene, replay)));
        Assert.That(plan.Alternatives, Has.Length.EqualTo(2));
        var output = new StringWriter();
        var (cached, cachedHash) = TakePlan.LoadOrBake(recipe, scene, replay, file, false, output, default);
        Assert.That(output.ToString(), Does.Contain("Loaded take"));
        Assert.That(cachedHash, Is.EqualTo(hash));
        foreach (var path in cached.Alternatives!)
        {
            var other = Replay.Verify(recipe.Game, path.Moves);
            Assert.That(other.Pushes, Is.EqualTo(replay.Pushes));
            Assert.That(other.Positions.Take(path.Split + 1), Is.EqualTo(replay.Positions.Take(path.Split + 1)));
            Assert.That(other.Positions.Skip(path.Rejoin), Is.EqualTo(replay.Positions.Skip(path.Rejoin)));
            Assert.That(path.Nodes.Select(i => graph.Nodes[i].State),
                Is.EqualTo(other.Positions.Skip(path.Split).Take(path.Nodes.Length)));
            Assert.That(path.Nodes[1..^1].Intersect(scene.Route), Is.Empty);
        }
        Assert.That((recipe.Alternatives! with { MinSpan = 100 }).Find(recipe.Game, graph, default), Is.Empty);
        Assert.Throws<InvalidDataException>(() =>
            (recipe.Alternatives! with { ToPush = 9 }).Find(recipe.Game, graph, default));
    }

    [TestCase("\"alternatives\":{\"count\":3}")]
    [TestCase("\"alternatives\":{\"minSpan\":1}")]
    [TestCase("\"alternatives\":{\"fromPush\":3,\"toPush\":3}")]
    [TestCase("\"alternatives\":{\"depth\":4}")]
    [TestCase("\"alternatives\":true")]
    [TestCase("\"alternatives\":{},\"route\":\"hidden\"")]
    public void RejectsInvalidAlternativeSettings(string fields) =>
        Assert.Throws<InvalidDataException>(() => Load(Shot.Replace("\"nodeFraction\":0.4", fields)));

    // 0 -> 1 -> 2 wins. 3 and 4 form a losing cycle. State 4 can also
    // be reached via the longer, solvable branch 1 -> 5 -> 6 -> 4.
    private sealed class Branches : IGame<int, int>
    {
        public int Initial => 0;
        public bool IsTerminal(int state) => state == 2;
        private readonly int[][] outs = [[1, 3], [2, 5], [], [4], [3], [6], [4, 2]];
        public IEnumerable<Transition<int, int>> Successors(int state) =>
            outs[state].Select(t => new Transition<int, int>(t, t));
    }

    [TestCase(0, new int[] { 0, 1, 2 })]
    [TestCase(1, new int[] { 0, 1, 2, 3, 5 })]
    [TestCase(2, new int[] { 0, 1, 2, 3, 5, 6 })]
    [TestCase(3, new int[] { 0, 1, 2, 3, 4, 5, 6 })]
    public void RadiusCountsPushesFromAnyRouteStateAfterPruning(int radius, int[] expected)
    {
        var game = new Branches();
        var graph = GraphBuilder.Build(game, game.IsTerminal, 100, [0, 1, 2],
            expandFromRoute: true, radius: radius, terminalLosses: true);
        Assert.That(graph.Nodes.Select(n => n.State), Is.EquivalentTo(expected));
        Assert.That(graph.Nodes.All(n => n.Depth != int.MaxValue), Is.True);
        Assert.That(graph.Edges.All(e => graph.Nodes[e.From].Goal != Reachability.Unreachable), Is.True);
        Assert.That(graph.Route.Select(i => graph.Nodes[i].State), Is.EqualTo(new[] { 0, 1, 2 }));
        var scene = Scene.Prepare(graph, 11);
        var (origin, layer) = scene.RouteBranches();
        Assert.That(layer.Max(), Is.EqualTo(radius));
        if (radius == 1) Assert.That(graph.Nodes.Single(n => n.State == 3).Goal, Is.EqualTo(Reachability.Unknown));
        if (radius >= 2) Assert.That(graph.Nodes.Single(n => n.State == 3).Goal, Is.EqualTo(Reachability.Unreachable));
        if (radius == 3)
        {
            int leaf = graph.Nodes.ToList().FindIndex(n => n.State == 4);
            Assert.That(origin[leaf], Is.EqualTo(1));
            Assert.That(layer[leaf], Is.EqualTo(3));
        }
    }

    [Test]
    public void FollowKeepsExactReplayInFrameEvenThroughRapidPushes()
    {
        var recipe = Load();
        var replay = Solve(recipe);
        var scene = Scene.Prepare(recipe.Scene.BuildGraph(recipe.Game, replay, default), 11);
        for (int i = 0; i < scene.Route.Length; i++)
            scene.Points[scene.Route[i]].X = 4 * (i % 3);
        var clock = new ReplayClock(recipe.Game, replay, .3, 3.5, 1, 5);
        float max = 0;
        foreach (var frame in TakePlan.Build(recipe, scene, replay))
        {
            var sample = clock.At(frame.Time);
            Assert.That(frame.Replay, Is.EqualTo(sample));
            var camera = Camera.Frame(scene, new StillOptions(View: frame.View));
            Assert.That(camera.Distance, Is.EqualTo(7).Within(1e-5));
            var d = scene.Marker(sample.Push, sample.EdgeFraction) - camera.Eye;
            float depth = Vector3.Dot(d, camera.Forward);
            Assert.That(depth, Is.Positive);
            float screen = new Vector2(Vector3.Dot(d, camera.Right), Vector3.Dot(d, camera.Up)).Length;
            max = Math.Max(max, screen * camera.Focal / depth / 540);
        }
        Assert.That(max, Is.InRange(.1f, .38001f));
    }

    [Test]
    public void RouteIsVisibleBeforePushAndSideBranchesFollowInLayers()
    {
        var recipe = Load();
        var replay = Solve(recipe);
        var scene = Scene.Prepare(recipe.Scene.BuildGraph(recipe.Game, replay, default), 11);
        var clock = new ReplayClock(recipe.Game, replay, .3, 3.5, 1, 5);
        var times = recipe.Growth!.Bake(recipe, scene, replay, default).Births;
        var (origin, layer) = scene.RouteBranches();
        Assert.That(layer.Max(), Is.Positive);
        for (int i = 0; i < times.Length; i++)
            Assert.That(times[i], Is.EqualTo(times[scene.Route[origin[i]]] + .08 * layer[i]).Within(1e-5));
        foreach (var frame in TakePlan.Build(recipe, scene, replay))
        {
            var sample = clock.At(frame.Time);
            if (sample.Pushing)
                Assert.That(times[scene.Route[sample.Push + 1]] + .2, Is.LessThanOrEqualTo(frame.Time + 1e-5));
        }
        var early = (recipe.Growth with { LeadPushes = 2 }).Bake(recipe, scene, replay, default).Births;
        Assert.That(early[scene.Route[4]], Is.EqualTo(times[scene.Route[2]]));
    }

    [Test]
    public void LiveCheckpointsRoundTripAndPreserveTheReplayAndCamera()
    {
        var plain = Load();
        var recipe = Load(Shot.Replace("\"along-route\"", "\"live\",\"settleSeconds\":1.4,\"nodesPerSecond\":30"));
        Assert.That(recipe.Scene.Key(recipe.Game), Is.EqualTo(plain.Scene.Key(plain.Game)));
        var replay = Solve(recipe);
        var scene = Scene.Prepare(recipe.Scene.BuildGraph(recipe.Game, replay, default), 11);
        var file = Path.Combine(dir, "live.scene");
        SceneCache.Save(file, scene, replay);
        var (plan, hash) = TakePlan.LoadOrBake(recipe, scene, replay, file, false, TextWriter.Null, default);
        Assert.That(plan.Frames, Is.EqualTo(TakePlan.Build(plain, scene, replay)));
        Assert.That(plan.Live!.SettleSeconds, Is.EqualTo(1.4f));
        foreach (var frame in plan.Frames.Where(f => f.Replay.Pushing))
            Assert.That(plan.Births![scene.Route[frame.Replay.Push + 1]] + .2,
                Is.LessThanOrEqualTo(frame.Time + 1e-5));
        var output = new StringWriter();
        var cached = TakePlan.LoadOrBake(recipe, scene, replay, file, false, output, default);
        Assert.That(output.ToString(), Does.Contain("Loaded take"));
        Assert.That(cached.Fingerprint, Is.EqualTo(hash));
        Assert.That(cached.Plan.Live!.Checkpoints, Is.EqualTo(plan.Live.Checkpoints));
        Assert.That(cached.Plan.Births, Is.EqualTo(plan.Births));
    }

    [TestCase("\"live\",\"nodesPerSecond\":0")]
    [TestCase("\"live\",\"settleSeconds\":0")]
    [TestCase("\"live\",\"fraction\":1")]
    [TestCase("\"along-route\",\"nodesPerSecond\":100")]
    public void RejectsInvalidLiveOptions(string fields) =>
        Assert.Throws<InvalidDataException>(() => Load(Shot.Replace("\"along-route\"", fields)));

    [Test]
    public void LiveRequiresReplayEvenForOrbit()
    {
        var text = """
            {"version":1,"duration":2,"scene":{"version":1,"game":{"type":"sokoban","level":"online45"}},
            "camera":{"type":"orbit"},"reveal":{"type":"live"}}
            """;
        Assert.Throws<InvalidDataException>(() => Load(text));
    }

    [Test]
    public void FixedSampleRetainsRouteAlternativesAndTheirBirthTimes()
    {
        var scene = new Scene([new(0,0,0,1), new(1,0,0,-1), new(2,0,0,2), new(3,0,0,-2), new(4,0,0,0)],
            [new(0,2), new(2,3), new(0,4), new(1,4)], [0,2]);
        var (sample, times) = scene.SampleLinks(0).SampleNodes(0, [0,1,2,3,4]);
        Assert.That(sample.Route, Is.EqualTo(new[] { 0, 1 }));
        Assert.That(sample.Links, Is.EqualTo(new Link[] { new(0,1), new(1,2), new(0,3) }));
        Assert.That(times, Is.EqualTo(new float[] { 0,2,3,4 }));
        Assert.That(sample.Points.Select(p => p.X), Is.EqualTo(times));
        Assert.That(sample.Marker(0, .4f), Is.EqualTo(scene.Marker(0, .4f)));
    }

    [Test]
    public void NumericCollectionsRespectLabelsAndGoalOccupants()
    {
        string path = Path.Combine(dir, "set.txt");
        File.WriteAllText(path, "1\n#####\n#@$.#\n#####\n~\n; 0007\n #######\n #+$-*_#\n #######\n");
        var recipe = Load(Shot.Replace("\"online45\"", "\"set.txt\",\"puzzle\":7"));
        Assert.That(recipe.Game.Rows[1], Is.EqualTo(" #.* + #"));
        Assert.That(recipe.Game.Cells[recipe.Game.Player], Is.EqualTo(new Cell(2, 1)));
        Assert.That(Levels.LoadPuzzle(path, 1).Rows[1], Is.EqualTo("# *.#"));
        Assert.Throws<InvalidDataException>(() => Levels.LoadPuzzle(path, 0));
        File.AppendAllText(path, ";7\n");
        Assert.Throws<InvalidDataException>(() => Levels.LoadPuzzle(path, 7));
    }

    [TestCase("signal")]
    [TestCase("voltage")]
    [TestCase("laser")]
    public void LookDoesNotInvalidateLayout(string palette)
    {
        var r = Load(Shot.Replace("signal", palette));
        Assert.That(r.Style.Flat, Is.True);
        Assert.That(r.Style.DeadEdgeOpacity, Is.EqualTo(.6f));
        Assert.That(r.Style.DeadOpacity, Is.EqualTo(.7f));
        var s = r.Scene;
        string key = s.Key(r.Game);
        Assert.That(key, Is.EqualTo(Load().Scene.Key(r.Game)));
        foreach (var change in new[] { s with { RouteSpacing = 0 }, s with { TerminalLosses = false }, s with { Radius = 0 } })
            Assert.That(change.Key(r.Game), Is.Not.EqualTo(key));
    }

    [Test]
    public void BranchSamplingReusesLayoutAndChangesOnlyTheTake()
    {
        var original = Load();
        var branch = Load(Shot.Replace("\"nodeFraction\"", "\"sampling\":\"branches\",\"crossLinkOpacity\":0.2,\"nodeFraction\""));
        Assert.That(original.Style.PreserveBranches, Is.False);
        Assert.That(branch.Style.PreserveBranches, Is.True);
        Assert.That(branch.Style.CrossLinkOpacity, Is.EqualTo(.2f));
        Assert.That(branch.Scene.Key(branch.Game), Is.EqualTo(original.Scene.Key(original.Game)));
        Assert.That(branch.Digest, Is.Not.EqualTo(original.Digest));
    }

    [TestCase("\"nodeFraction\":0.4", "\"sampling\":\"unknown\"")]
    [TestCase("\"nodeFraction\":0.4", "\"crossLinkOpacity\":0.5")]
    [TestCase("\"nodeFraction\":0.4", "\"sampling\":\"branches\",\"crossLinkOpacity\":1.1")]
    [TestCase("\"radius\":2", "\"radius\":-1")]
    [TestCase("\"routeSpacing\":0.8", "\"routeSpacing\":6")]
    [TestCase("\"soft\"", "\"exact\"")]
    [TestCase("\"leadPushes\":0", "\"fraction\":1")]
    [TestCase("\"nodeFraction\":0.4", "\"nodeFraction\":1.2")]
    [TestCase("\"deadOpacity\":0.7", "\"deadOpacity\":-0.1")]
    [TestCase("\"safeFrame\":0.38", "\"safeFrame\":1")]
    public void RejectsInvalidSettings(string before, string after) =>
        Assert.Throws<InvalidDataException>(() => Load(Shot.Replace(before, after)));
}
