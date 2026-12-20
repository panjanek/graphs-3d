using Graphs3D.Cli;
using Graphs3D.Cli.Takes;
using Graphs3D.Core.Sokoban;
using Graphs3D.Render.OpenGL;
using OpenTK.Mathematics;

namespace Graphs3D.Tests;

public class Phase4Tests
{
    private const string Flyby = """
        {
          "version":1, "duration":4, "fps":60,
          "scene":{"version":1,"game":{"type":"sokoban","level":"online45"}},
          "camera":{"type":"rail","pace":"arc-length","spline":{"type":"catmull-rom","alpha":0.5},
            "keys":[
              {"anchor":"solution[0]","offset":[0,0,4]},
              {"anchor":"solution[3]","offset":[0,0,4]},
              {"anchor":"solution[5]","offset":[0,0,4],"t":2,"hold":0.5},
              {"anchor":"solution[6]","offset":[0,0,4],"lookAt":"solution[7]","t":4}
            ]
          },
          "look":{"palette":"aurora","colors":{"completed":"#ff8000"},"nodeScale":1.2}
        }
        """;
    private const string Growth = """
        {
          "version":1, "duration":10, "fps":10,
          "scene":{"version":1,"game":{"type":"sokoban","level":"online45"}},
          "camera":{"type":"orbit"},
          "reveal":{"type":"breadth-first","fraction":{"keys":[[0,0],[8,1]]},"fadeSeconds":0.5}
        }
        """;

    private string dir = null!;
    private string FileName(string name) => Path.Combine(dir, name);
    private string Write(string json)
    {
        File.WriteAllText(FileName("shot.json"), json);
        return FileName("shot.json");
    }

    [SetUp]
    public void Start() => dir = Directory.CreateTempSubdirectory("g3d-rail-").FullName;

    [TearDown]
    public void End() => Directory.Delete(dir, true);

    private static (Scene, Replay) Prepare(Recipe recipe)
    {
        var replay = Replay.FromPushes(recipe.Game, SokobanSolver.Solve(recipe.Game).Moves);
        var graph = recipe.Scene.BuildGraph(recipe.Game, replay, default);
        return (Scene.Prepare(graph, recipe.Scene.Seed), replay);
    }

    [Test]
    public void BakedRailHitsAnchorHoldsAndPreservesOrientationWhenReloaded()
    {
        var recipe = Recipe.Load(Write(Flyby));
        var (scene, replay) = Prepare(recipe);
        string file = FileName("test.scene");
        SceneCache.Save(file, scene, replay);
        TakeFrame[] Bake() => TakePlan.LoadOrBake(recipe, scene, replay, file, false, TextWriter.Null, default).Plan.Frames;
        var frames = Bake();
        Assert.That(Bake(), Is.EqualTo(frames));
        var point = scene.Marker(5, 0);
        for (int i = 120; i <= 150; i++)
        {
            Assert.That(frames[i].View.Target, Is.EqualTo(point));
            Assert.That(frames[i].View.Eye, Is.EqualTo(point + new Vector3(0, 0, 4)));
        }
        Assert.That(frames[151].View.Eye, Is.Not.EqualTo(frames[150].View.Eye));
        var right = frames[0].View.Right!.Value;
        foreach (var frame in frames)
        {
            var c = Camera.Frame(scene, new StillOptions(View: frame.View));
            Assert.That(Vector3.Dot(c.Forward, c.Right), Is.EqualTo(0).Within(1e-5));
            Assert.That(Vector3.Dot(right, c.Right), Is.GreaterThan(.95f));
            right = c.Right;
        }
        Assert.That(recipe.Style.Completed, Is.EqualTo(new Vector3(1, 128f / 255, 0)));
        Assert.That(recipe.Style.Unknown, Is.EqualTo(GraphStyle.Aurora.Unknown));
        Assert.That(recipe.Style.NodeScale, Is.EqualTo(1.2f));
    }

    private static RailKey Key(double? t, float x, float y, float z = 0) =>
        new(t, -1, new Vector3(x, y, z + 4), -1, new Vector3(x, y, z), 0, "linear");

    private static readonly Scene Origin = new([new Vector4(0, 0, 0, 1)], [], [0]);

    [Test]
    public void UnpinnedKeysTravelAtUniformSpeedAndRepeatedPositionsHold()
    {
        var path = new Rail([Key(0, 0, 0), Key(null, 1, 0), Key(4, 4, 0)], Origin);
        for (int i = 0; i <= 40; i++)
            Assert.That(path.At(i * .1, 45, null).Eye.X, Is.EqualTo(i * .1).Within(.0002));
        var held = new Rail([Key(0, 0, 0), Key(1, 1, 0), Key(2, 1, 0), Key(3, 3, 1)], Origin);
        Assert.That(held.At(1.7, 45, null).Eye, Is.EqualTo(new Vector3(1, 0, 4)));
    }

    [Test]
    public void StationaryPanAtEndOfMovingSectionNeedsTimeToTurn()
    {
        var start = Key(0, 0, 0);
        var corner = Key(null, 2, 0);
        var end = corner with { Time = 4, LookOffset = new Vector3(2, 2, 0) };
        Assert.Throws<InvalidDataException>(() => new Rail([start, corner, end], Origin));
        var path = new Rail([start, corner with { Time = 2 }, end], Origin);
        var view = path.At(3, 45, null);
        Assert.That(view.Eye, Is.EqualTo(corner.Offset));
        Assert.That(view.Target.Y, Is.InRange(.1f, 1.9f));
    }

    [Test]
    public void CurvedSectionUsesDistanceRatherThanRawSplineParameter()
    {
        var rail = new Rail([Key(0, 0, 0), Key(null, 2, 2), Key(null, 4, 1), Key(5, 8, 3)], Origin);
        var lengths = Enumerable.Range(0, 500).Select(i =>
            (rail.At(i * .01, 42, null).Eye - rail.At((i + 1) * .01, 42, null).Eye).Length).ToArray();
        Assert.That(lengths.Max() / lengths.Min(), Is.LessThan(1.03f));
    }

    [Test]
    public void TransportThroughVerticalAimHasNoRollFlip()
    {
        var a = Key(0, 0, 0) with { LookOffset = new Vector3(0, 3, 3) };
        var b = a with { Time = 2, LookOffset = new Vector3(0, 3, 5) };
        var rail = new Rail([a, b], Origin);
        FrameView? previous = null;
        for (int i = 0; i <= 120; i++)
        {
            var view = rail.At(i / 60d, 42, previous);
            Assert.That(Vector3.Dot(view.Right!.Value, Vector3.UnitX), Is.GreaterThan(.999f));
            previous = view;
        }
    }

    [Test]
    public void BreadthFirstBirthsUseDirectedDepthInsteadOfSolutionFirstIds()
    {
        var recipe = Recipe.Load(Write(Growth));
        var (scene, replay) = Prepare(recipe);
        var graph = recipe.Scene.BuildGraph(recipe.Game, replay, default);
        var times = recipe.Growth!.Bake(recipe, scene, replay, default).Births;
        Assert.That(times[0], Is.LessThan(0));
        Assert.That(times.Skip(1).Min(), Is.Positive);
        Assert.That(times.Max(), Is.EqualTo(8f).Within(.001));
        var order = Enumerable.Range(0, times.Length).OrderBy(i => times[i]);
        Assert.That(order.Select(i => graph.Nodes[i].Depth), Is.Ordered);
        foreach (int i in order.Skip(1))
            Assert.That(graph.Edges.Any(edge => edge.To == i && times[edge.From] < times[i]), Is.True);
        Assert.That(times, Is.Not.Ordered);
        var discovery = recipe.Growth with { BreadthFirst = false };
        Assert.That(discovery.Bake(recipe, scene, replay, default).Births, Is.Ordered);
    }

    [Test]
    public void GrowthCachePersistsBirthTimesAndStepChanges()
    {
        var recipe = Recipe.Load(Write(Growth.Replace("\"keys\"", "\"ease\":\"step\",\"keys\"")));
        var (scene, replay) = Prepare(recipe);
        string file = FileName("growth.scene");
        SceneCache.Save(file, scene, replay);
        float[] Bake() => TakePlan.LoadOrBake(recipe, scene, replay, file, false, TextWriter.Null, default).Plan.Births!;
        var times = Bake();
        Assert.That(times.Skip(1).All(t => Math.Abs(t - 8) < .001), Is.True);
        Assert.That(Bake(), Is.EqualTo(times));
    }

    [TestCase("solution[6]", "solution[15]")]
    [TestCase("solution[3]", "solution[-1]")]
    [TestCase("solution[3]", "solution[1.5]")]
    [TestCase("0,0,4", "0,0")]
    [TestCase("0,0,4", "0,0,0")]
    [TestCase("\"hold\":0.5", "\"hold\":2")]
    [TestCase("\"alpha\":0.5", "\"alpha\":1")]
    [TestCase("arc-length", "instant")]
    [TestCase("#ff8000", "#12GH34")]
    [TestCase("\"nodeScale\":1.2", "\"glow\":-1")]
    public void CheckRejectsInvalidRailsAndColorsBeforeBaking(string before, string after)
    {
        var file = Write(Flyby.Replace(before, after));
        Assert.That(Commands.Run(["recipe", "check", file], TextWriter.Null, TextWriter.Null), Is.EqualTo(1));
        Assert.That(Directory.Exists(FileName(".g3d")), Is.False);
    }

    [TestCase("[8,1]", "[4,1],[8,0.5]")]
    [TestCase("[8,1]", "[8,1.2]")]
    [TestCase("breadth-first", "all")]
    public void RejectsInvalidReveal(string before, string after) =>
        Assert.Throws<InvalidDataException>(() => Recipe.Load(Write(Growth.Replace(before, after))));

    [Test]
    public void StripCoversAbsoluteRangeWithoutRepeatingEnd()
    {
        Assert.That(PreviewStrip.Indices(100, 201, 5), Is.EqualTo(new[] { 100, 125, 150, 175, 200 }));
        string path = Write(Growth);
        Assert.That(Commands.Run(["strip", path, "--count", "4", "--to", "3", "--out", FileName("strip.png")],
            TextWriter.Null, TextWriter.Null), Is.EqualTo(1));
    }
}
