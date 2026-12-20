using System.Text.Json;
using Graphs3D.Cli;
using Graphs3D.Cli.Takes;
using Graphs3D.Core;
using Graphs3D.Core.Sokoban;
using Graphs3D.Render.OpenGL;
using OpenTK.Mathematics;

namespace Graphs3D.Tests;

public class TakeTests
{
    private string directory = null!;
    private string FileName(string name) => Path.Combine(directory, name);
    private const string SceneJson = """
        {"version":1,"game":{"type":"sokoban","level":"room.txt"},
         "graph":{"type":"solution-neighborhood","maxNodes":10}}
        """;
    private const string Follow = """
        {"version":1,"duration":7,"fps":10,"scene":"scene.json",
         "motion":{"type":"replay","start":1,"end":6,"walkWeight":1,"pushWeight":2},
         "camera":{"type":"follow","smoothSeconds":0.6,"pitchDeg":90,"distance":4},
         "board":{"type":"replay","corner":"top-right"}}
        """;
    private const string Orbit = """
        {"version":1,"duration":4,"fps":10,"scene":"scene.json",
         "camera":{"type":"orbit","margin":0.1,"pitchDeg":15,"yawDeg":{"keys":[[0,0],[4,360]]}}}
        """;

    [SetUp]
    public void SetUp()
    {
        directory = Directory.CreateTempSubdirectory("g3d-take-").FullName;
        File.WriteAllText(FileName("room.txt"), "1,1\n#######\n#  * .#\n#######");
        File.WriteAllText(FileName("scene.json"), SceneJson);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(directory, recursive: true);

    private string Write(string json)
    {
        string path = FileName("take.json");
        File.WriteAllText(path, json);
        return path;
    }

    private static (Scene, Replay) SceneAndReplay(Recipe recipe)
    {
        var replay = Replay.Verify(recipe.Game, "rRR");
        var graph = GraphBuilder.Build(recipe.Game, recipe.Game.IsTerminal, 10, replay.Positions, expandFromRoute: true);
        return (Scene.Prepare(graph, 11), replay);
    }

    [Test]
    public void ChecksInlineAndRelativeSceneAndResolvesLocalMapWithoutGpu()
    {
        foreach (string json in new[] { Follow, Follow.Replace("\"scene.json\"", SceneJson) })
        {
            using var output = new StringWriter();
            Assert.That(Commands.Run(["recipe", "check", Write(json)], output, output), Is.Zero, output.ToString());
            Assert.That(output.ToString(), Does.Contain("70 frames").And.Contain("2 pushes"));
        }
        Assert.That(Directory.Exists(FileName(".g3d")), Is.False);
    }

    [TestCase("\"version\":1", "\"version\":2")]
    [TestCase("\"fps\":10", "\"fps\":10,\"fps\":20")]
    [TestCase("\"duration\":7", "\"duration\":7.03")]
    [TestCase("\"pitchDeg\":90", "\"pitch\":90")]
    [TestCase("\"distance\":4", "\"distance\":-1")]
    [TestCase("\"distance\":4", "\"margin\":0.1")]
    [TestCase("\"distance\":4", "\"distance\":{\"keys\":[[0,3],[0,4]]}")]
    [TestCase("\"distance\":4", "\"distance\":{\"keys\":[[0,3],[8,4]]}")]
    [TestCase("\"type\":\"follow\"", "\"type\":\"rail\"")]
    [TestCase("\"end\":6", "\"end\":1")]
    [TestCase("\"walkWeight\":1", "\"walkWeight\":0")]
    [TestCase("\"type\":\"replay\",\"corner\"", "\"type\":\"off\",\"corner\"")]
    public void RejectsMalformedAndInapplicableFields(string before, string after)
    {
        using var errors = new StringWriter();
        var result = Commands.Run(["recipe", "check", Write(Follow.Replace(before, after))], TextWriter.Null, errors);
        Assert.That(result, Is.EqualTo(1));
        Assert.That(errors.ToString(), Is.Not.Empty);
    }

    [TestCase("--frame 70")]
    [TestCase("--from 5 --to 5")]
    [TestCase("--from 1 --frame 2")]
    [TestCase("--step 0")]
    [TestCase("--profile draft")]
    [TestCase("--width 801")]
    [TestCase("--resume --resume")]
    public void InvalidSelectionsFailBeforeGraphicsOrOutput(string options)
    {
        string[] args = ["take", Write(Follow), "--out", FileName("out"), .. options.Split(' ')];
        Assert.That(Commands.Run(args, TextWriter.Null, TextWriter.Null), Is.EqualTo(1));
        Assert.That(Directory.Exists(FileName("out")), Is.False);
    }

    [TestCase("linear", 1.25)]
    [TestCase("step", 1)]
    [TestCase("smooth", 1.15625)]
    [TestCase("spline", 1.15625)]
    public void KeysHoldAtEndsAndPreserveLocalExtrema(string ease, double expected)
    {
        var json = JsonSerializer.SerializeToElement(new { keys = new[] { new[] { 1, 1 }, new[] { 2, 2 }, new[] { 4, 1 } }, ease });
        var curve = Curve.Parse(json, "distance", 5, 1, 2);
        Assert.That(curve.At(0), Is.EqualTo(1));
        Assert.That(curve.At(1.25), Is.EqualTo(expected).Within(1e-6));
        Assert.That(curve.At(2), Is.EqualTo(2));
        Assert.That(curve.At(5), Is.EqualTo(1));
        for (int i = 0; i <= 500; i++) Assert.That(curve.At(i / 100d), Is.InRange(1, 2));
    }

    [Test]
    public void FollowUsesTheSameClockForWalksPushesAndExactArrivals()
    {
        var recipe = Recipe.Load(Write(Follow));
        var (scene, replay) = SceneAndReplay(recipe);
        var frames = TakePlan.Build(recipe, scene, replay);
        Assert.That(frames.Length, Is.EqualTo(70));
        Assert.That(frames[^1].Time, Is.EqualTo(6.9));
        Assert.That(frames[0].Replay.From, Is.EqualTo(recipe.Game.Player));
        Assert.That(frames[15].Replay, Is.EqualTo(new ReplaySample(0, 0, 0, 1, false, .5f)));
        Assert.That(frames[15].View.Target, Is.EqualTo(scene.Marker(0, 0)));
        Assert.That(frames[30].Replay, Is.EqualTo(new ReplaySample(1, 0, 1, 2, true, .5f)));
        Assert.That(frames[30].View.Target, Is.EqualTo(Vector3.Lerp(scene.Marker(0, 0), scene.Marker(1, 0), .5f)));
        Assert.That(frames[39].Replay.Push, Is.Zero);
        foreach (int i in new[] { 40, 60 })
        {
            int push = i / 20 - 1;
            var arrival = frames[i];
            Assert.That(arrival.Replay.Push, Is.EqualTo(push));
            Assert.That(arrival.Replay.From, Is.EqualTo(replay.PlayerAt(recipe.Game, push)));
            Assert.That(arrival.View.Target, Is.EqualTo(scene.Marker(push, 0)));
            Assert.That(arrival.Replay.Fraction, Is.Zero);
        }
        Assert.That(frames[^1].Replay.Push, Is.EqualTo(2));
        foreach (var f in frames)
        {
            var c = Camera.Frame(scene, new StillOptions(View: f.View));
            Assert.That((c.Eye + c.Forward * c.Distance - f.View.Target).Length, Is.LessThan(1e-5));
            Assert.That(c.Right.Length, Is.EqualTo(1).Within(1e-5));
        }
    }

    [Test]
    public void OrbitPreservesFullTurnAndFitsEveryPointAtConstantDistance()
    {
        var recipe = Recipe.Load(Write(Orbit));
        var (scene, replay) = SceneAndReplay(recipe);
        var frames = TakePlan.Build(recipe, scene, replay);
        Assert.That(frames[20].View.Yaw, Is.EqualTo(180));
        Assert.That(frames[^1].View.Yaw, Is.EqualTo(351));
        foreach (var f in frames)
        {
            var c = Camera.Frame(scene, new StillOptions(View: f.View));
            Assert.That(c.Distance, Is.EqualTo((frames[0].View.Eye - frames[0].View.Target).Length).Within(1e-5));
            foreach (var point in scene.Points)
            {
                var delta = point.Xyz - c.Eye;
                float z = Vector3.Dot(delta, c.Forward);
                Assert.That(z, Is.Positive);
                Assert.That(Math.Abs(c.Focal * Vector3.Dot(delta, c.Right) / z), Is.LessThan(1920 * .4f));
                Assert.That(Math.Abs(c.Focal * Vector3.Dot(delta, c.Up) / z), Is.LessThan(1080 * .4f));
            }
        }
    }

    [Test]
    public void CacheRoundTripsAllFramesAndChangesWithLayoutAndTiming()
    {
        var recipe = Recipe.Load(Write(Follow));
        var (scene, replay) = SceneAndReplay(recipe);
        var file = FileName("layout.scene");
        SceneCache.Save(file, scene, replay);
        (TakePlan Plan, string Fingerprint) Bake(Recipe r) =>
            TakePlan.LoadOrBake(r, scene, replay, file, false, TextWriter.Null, default);
        var original = Bake(recipe);
        var cached = Bake(recipe);
        Assert.That(cached.Plan.Frames, Is.EqualTo(original.Plan.Frames));
        Assert.That(cached.Fingerprint, Is.EqualTo(original.Fingerprint));
        File.WriteAllText(FileName(original.Plan.Key + ".take.json"), "truncated");
        Assert.That(Bake(recipe).Fingerprint, Is.EqualTo(original.Fingerprint));
        Assert.That(Bake(Recipe.Load(Write(Follow.Replace("\"fps\":10", "\"fps\":20")))).Fingerprint,
            Is.Not.EqualTo(original.Fingerprint));
        scene.Points[0].X += .125f;
        SceneCache.Save(file, scene, replay);
        Assert.That(Bake(recipe).Fingerprint, Is.Not.EqualTo(original.Fingerprint));
    }

    [Test]
    public void InterruptedFramesResumeOutOfOrderAndRepairDamageWithoutMixingVersions()
    {
        var manifest = new RenderManifest(1, "key", "shader", "gpu", "preview", 960, 540, 1, 30, 120);
        using (var frames = new FrameSequence(directory, manifest, false))
        {
            frames.Write(91, s => s.Write([1, 2, 3]));
            Assert.Throws<OperationCanceledException>(() => frames.Write(3, s =>
            {
                s.WriteByte(1);
                throw new OperationCanceledException();
            }));
        }
        Assert.That(File.Exists(FileName("frame-000003.png")), Is.False);
        Assert.Throws<InvalidDataException>(() => new FrameSequence(directory, manifest, false));
        Assert.Throws<InvalidDataException>(() => new FrameSequence(directory, manifest with { TakeHash = "different" }, true));
        Assert.Throws<InvalidDataException>(() => new FrameSequence(directory, manifest with { Samples = 2 }, true));
        using var resumed = new FrameSequence(directory, manifest, true);
        Assert.That(resumed.Write(91, _ => Assert.Fail("Verified frame was redrawn.")), Is.False);
        Assert.That(resumed.Write(3, s => s.WriteByte(3)), Is.True);
        File.WriteAllBytes(FileName("frame-000091.png"), [3, 2, 1]);
        Assert.That(resumed.Write(91, s => s.Write([1, 2, 3])), Is.True);
        Assert.That(File.ReadAllBytes(FileName("frame-000091.png")), Is.EqualTo(new byte[] { 1, 2, 3 }));
    }

    [Test]
    public void RouteOnlyBudgetAndDeadEndPolicyPreserveTheSolution()
    {
        var game = Levels.Load("online45");
        var replay = Replay.FromPushes(game, SokobanSolver.Solve(game).Moves);
        var route = GraphBuilder.Build(game, game.IsTerminal, 100, replay.Positions, expandFromRoute: true, maxSideMoves: 0);
        Assert.That(route.Nodes.Select(n => n.State), Is.EqualTo(replay.Positions));
        var dead = game.CreateDeadlockTest();
        var pruned = GraphBuilder.Build(game, game.IsTerminal, 100, replay.Positions, expandFromRoute: true, deadEnd: dead);
        Assert.That(pruned.Edges.Any(e => dead(pruned.Nodes[e.From].State)), Is.False);
        Assert.That(pruned.Nodes.Where(n => dead(n.State)).All(n => n.Goal == Reachability.Unreachable), Is.True);
        Assert.That(pruned.Route.Count, Is.EqualTo(15));
        Assert.That(pruned.Complete, Is.False);
    }
}
