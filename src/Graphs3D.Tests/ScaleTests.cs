using Graphs3D.Cli;
using Graphs3D.Cli.Takes;
using Graphs3D.Core;
using Graphs3D.Render.OpenGL;
using OpenTK.Mathematics;

namespace Graphs3D.Tests;

public class ScaleTests
{
    [TestCase(1)]
    [TestCase(129)]
    [TestCase(2049)]
    [TestCase(100000)]
    [TestCase(1000000)]
    public void GridVisitsEachNeighborBinOnceEvenAtWraparound(int count)
    {
        var (bins, row, plane) = ForceLayout.Grid(count);
        Assert.That(bins, Is.InRange(64, 524288));
        Assert.That(bins & (bins - 1), Is.Zero);
        foreach (int center in new[] { -5, 0, 1, bins - 1, bins + 1 })
        {
            var buckets = from z in Enumerable.Range(-1, 3)
                          from y in Enumerable.Range(-1, 3)
                          from x in Enumerable.Range(-1, 3)
                          select (center + x + y * row + z * plane) & (bins - 1);
            Assert.That(buckets.Distinct().Count(), Is.EqualTo(27));
        }
    }

    [TestCase(65536)]
    [TestCase(65537)]
    [TestCase(1000000)]
    public void PackedGpuLinksPreserveEndpointIdsAndPartialFinalWord(int nodes)
    {
        Link[] links = [new(0, 1), new(1, nodes - 1), new(65534, 65535),
            new(nodes / 3, nodes / 2), new(nodes - 2, nodes - 1)];
        uint[] data = PackedLinks.Encode(nodes, links);
        Assert.That(data, Has.Length.EqualTo(nodes <= 65536 ? 5 : 7));
        for (int i = 0; i < links.Length; i++)
        {
            uint high = nodes <= 65536 ? 0 : data[links.Length + i / 4] >> (8 * (i % 4));
            uint a = (data[i] & 65535) + ((high & 15) << 16);
            uint b = (data[i] >> 16) + (((high >> 4) & 15) << 16);
            Assert.That(new Link((int)a, (int)b), Is.EqualTo(links[i]));
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => PackedLinks.Encode(1048577, links));
    }

    [Test]
    public void FlatDeduplicationPreservesFirstOccurrenceOrderAndIgnoresLoops()
    {
        var rng = new Random(12);
        var edges = Enumerable.Range(0, 5000).Select(i => new Edge<int>(rng.Next(100), rng.Next(100), i)).ToArray();
        var expected = edges.Where(e => e.From != e.To)
            .Select(e => new Link(Math.Min(e.From, e.To), Math.Max(e.From, e.To))).Distinct();
        Assert.That(Scene.UniqueLinks(100, edges), Is.EqualTo(expected));
        Assert.That(Scene.UniqueLinks<int>(1, []), Is.Empty);
    }

    [Test]
    public void StableSamplingRetainsRouteNeighborsWithoutChangingTheScene()
    {
        var points = new Vector4[1000];
        points[10].W = 1;
        points[11].W = 2;
        var scene = new Scene(points, Enumerable.Range(0, 999).Select(i => new Link(i, i + 1)).ToArray(), [10, 11]);
        var sparse = scene.SampleLinks(.25f);
        Assert.That(sparse.Points, Is.SameAs(points));
        Assert.That(scene.SampleLinks(1), Is.SameAs(scene));
        Assert.That(scene.SampleLinks(0).Links, Is.EqualTo(new Link[] { new(9, 10), new(10, 11), new(11, 12) }));
        Assert.That(sparse.Links.Length, Is.InRange(180, 320));
        Assert.That(scene.SampleLinks(.25f).Links, Is.EqualTo(sparse.Links));
        Assert.That(scene.SampleLinks(.5f).Links, Is.SupersetOf(sparse.Links));
        Assert.That(scene.Links, Has.Length.EqualTo(999));
    }

    [TestCase("--cull", "sometimes")]
    [TestCase("--writers", "0")]
    [TestCase("--writers", "9")]
    [TestCase("--stats", "info.txt")]
    [TestCase("--stats", "manifest.json")]
    public void RejectsInvalidRenderOptionsBeforeOpeningRecipe(string flag, string value)
    {
        using var errors = new StringWriter();
        Assert.That(Commands.Run(["take", "absent.json", "--out", "frames", flag, value], TextWriter.Null, errors), Is.EqualTo(1));
        Assert.That(errors.ToString(), Does.Not.Contain("absent.json"));
    }

    [Test]
    public void ConcurrentWritersResumeWithMatchingDigestsAndProtectOtherFiles()
    {
        var directory = Directory.CreateTempSubdirectory("g3d-output-").FullName;
        try
        {
            var settings = new RenderManifest(1, "key", "shader", "gpu", "preview", 64, 36, 1, 30, 30);
            using (var frames = new FrameSequence(directory, settings, false))
            {
                Parallel.For(0, 30, i => frames.Store(i, stream => stream.WriteByte((byte)i)));
            }
            Assert.Throws<InvalidDataException>(() => new FrameSequence(directory, settings with { Cull = "Off" }, true));
            using var resumed = new FrameSequence(directory, settings, true);
            for (int i = 0; i < 30; i++) Assert.That(resumed.Verified(i), Is.True);
            File.WriteAllBytes(Path.Combine(directory, "frame-000008.png"), [99]);
            Assert.That(resumed.Verified(8), Is.False);
            string file = Path.Combine(directory, "recipe.json");
            File.WriteAllText(file, "{}");
            Assert.Throws<ArgumentException>(() => new RunStats(file));
            Assert.That(File.ReadAllText(file), Is.EqualTo("{}"));
        }
        finally { Directory.Delete(directory, true); }
    }
}
