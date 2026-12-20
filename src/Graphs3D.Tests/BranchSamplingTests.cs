using Graphs3D.Render.OpenGL;
using OpenTK.Mathematics;

namespace Graphs3D.Tests;

public class BranchSamplingTests
{
    private static readonly GraphStyle Branches = GraphStyle.Signal with { PreserveBranches = true };

    // X identifies the original node even after compaction. The two route
    // positions each have two branches and five optional descendants.
    private static Scene Forks() => new(
        Enumerable.Range(0, 16).Select(i => new Vector4(i, 0, 0, i < 2 ? i + 1 : -2)).ToArray(),
        [new(0,1), new(0,2), new(0,3), new(1,4), new(1,5),
         new(2,6), new(3,7), new(4,8), new(5,9), new(6,10), new(6,11), new(7,12),
         new(8,13), new(9,14), new(9,15), new(2,3), new(6,8), new(7,9)], [0,1]);

    [Test]
    public void BudgetFinishesSubtreesAndPreservesBakedData()
    {
        var scene = Forks();
        float[] births = scene.Points.Select(p => p.X / 4).ToArray();
        var style = Branches with { NodeFraction = .5f, LinkFraction = 0 };
        var (sample, times) = scene.SampleBranches(style, births);
        // The ID sampler gives the first origin three nodes and the second two.
        // Spend both on the first branch of each origin, including its leaves.
        Assert.That(sample.Points.Select(p => (int)p.X), Is.EqualTo(new[] { 0,1,2,3,4,5,6,8,10,11,13 }));
        Assert.That(sample.Links, Is.EqualTo(new Link[] { new(0,1), new(0,2), new(0,3), new(1,4),
            new(1,5), new(2,6), new(4,7), new(6,8), new(6,9), new(7,10) }));
        Assert.That(times, Is.EqualTo(sample.Points.Select(p => p.X / 4)));
        Assert.That(sample.Marker(0, .35f), Is.EqualTo(scene.Marker(0, .35f)));
        Assert.That(scene.Links, Has.Length.EqualTo(18));
        Assert.That(scene.Points, Has.Length.EqualTo(16));
    }

    [Test]
    public void SamplesAreNestedAndMatchTheIndependentBudgetPerOrigin()
    {
        var scene = Forks();
        var origins = scene.RouteBranches().Origin;
        int[] Counts(Scene s) => s.Points.GroupBy(p => origins[(int)p.X]).OrderBy(g => g.Key)
            .Select(g => g.Count()).ToArray();
        var stats = new RenderStats();
        Vector4[] previous = [];
        for (int step = 0; step <= 20; step++)
        {
            var style = Branches with { NodeFraction = step / 20f, LinkFraction = 0 };
            var sample = scene.SampleBranches(style, null).Scene;
            var independent = scene.SampleNodes(style.NodeFraction, null).Scene;
            Assert.That(Counts(sample), Is.EqualTo(Counts(independent)));
            Assert.That(sample.Points, Is.SupersetOf(previous));
            Assert.That(scene.SampleBranches(style, null).Scene.Links, Is.EqualTo(sample.Links));
            stats.MeasureConnectivity(sample);
            Assert.That(stats.DisconnectedNodes, Is.Zero);
            Assert.That(stats.IsolatedNodes, Is.Zero);
            previous = sample.Points;
        }
    }

    [Test]
    public void SmallerChildIdsAndLateIncomingNeighborsRemainConnected()
    {
        var scene = new Scene(Enumerable.Range(0, 7).Select(i => new Vector4(i,0,0,
            i == 0 ? 1 : i == 5 ? 2 : 0)).ToArray(),
            [new(0,5), new(0,4), new(1,4), new(1,2), new(2,3), new(3,6), new(5,6)], [0,5]);
        var sample = scene.SampleBranches(Branches with { NodeFraction = 0, LinkFraction = 0 }, null).Scene;
        Assert.That(sample.Points.Select(p => (int)p.X), Is.EqualTo(new[] { 0,4,5,6 }));
        Assert.That(sample.Links, Is.EqualTo(new Link[] { new(0,2), new(0,1), new(2,3) }));
        Assert.That(sample.Route, Is.EqualTo(new[] { 0,2 }));
        Assert.That(scene.SampleBranches(Branches with { LinkFraction = 0 }, null).Scene.Links,
            Is.EqualTo(scene.Links));
    }

    [Test]
    public void OnlyCrossLinksCanBeFadedOrRemoved()
    {
        var scene = Forks();
        Assert.That(scene.SampleBranches(Branches, null).Scene, Is.SameAs(scene));
        var none = scene.SampleBranches(Branches with { LinkFraction = 0 }, null).Scene;
        var faded = scene.SampleBranches(Branches with { CrossLinkOpacity = .3f }, null).Scene;
        var hidden = scene.SampleBranches(Branches with { CrossLinkOpacity = 0 }, null).Scene;
        Assert.That(none.Links, Is.EqualTo(scene.Links.Take(15)));
        Assert.That(hidden.Links, Is.EqualTo(none.Links));
        Assert.That(faded.Points, Is.SameAs(scene.Points));
        Assert.That(faded.Links.Take(15), Is.EqualTo(none.Links));
        Assert.That(faded.Links.Skip(15), Is.EqualTo(new Link[] { new(3,2), new(8,6), new(9,7) }));
    }

    [Test]
    public void StatsDistinguishIsolatedPointsFromDisconnectedGroups()
    {
        var scene = Forks() with { Links = [new(0,1), new(1,2), new(3,4), new(4,5), new(3,5)] };
        var stats = new RenderStats();
        stats.MeasureConnectivity(scene);
        Assert.That(stats.DisconnectedNodes, Is.EqualTo(13));
        Assert.That(stats.IsolatedNodes, Is.EqualTo(10));
    }
}
