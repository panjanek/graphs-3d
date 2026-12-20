using Graphs3D.Render.OpenGL;
using OpenTK.Mathematics;

namespace Graphs3D.Tests;

public class LiveExpansionTests
{
    // Node 3 has a later-discovered parent with a higher ID. The last link
    // closes a cycle and must not trigger a second discovery.
    private static Scene Branches() => new(
        [new(0,0,0,1), new(1,0,0,2), new(2,0,0,3),
         new(1,2,0,-1), new(0,1,0,-1), new(0,0,1,-2), new(1,1,0,0)],
        [new(0,1), new(1,2), new(0,4), new(0,5), new(1,6), new(3,4), new(3,6)], [0,1,2]);

    [Test]
    public void BudgetAppliesOnlyToSideNodesAndEachParentComesFirst()
    {
        var scene = Branches();
        var live = LiveExpansion.Bake(scene, [0, 1, 1.5], 0, .25f, .25f, 1, 1, 1, 4, default, out var times);
        Assert.That(times, Is.EqualTo(new[] { -.25f, .75f, 1.25f, 2.25f, .25f, 1.25f, 3.25f }));
        foreach (var (a, b) in scene.DiscoverBranches())
            Assert.That(times[b] - times[a], Is.GreaterThanOrEqualTo(.25f));
        foreach (var id in scene.Route)
            Assert.That(live.Track(id).ToArray(), Has.All.EqualTo(scene.Points[id].Xyz));
    }

    [Test]
    public void NewNodesFollowMovingParentsAndSettleExactlyAtRest()
    {
        var scene = Branches();
        var saved = scene.Points.ToArray();
        LiveExpansion Bake() => LiveExpansion.Bake(scene, [0, 1, 2], 1, .2f, .26f, 0, 1, 1, 4, default, out _);
        var live = Bake();
        // The parent has completed four solver steps (two checkpoints) by the child's birth.
        var parent = live.Track(4)[2];
        Assert.That(parent, Is.Not.EqualTo(saved[4].Xyz));
        Assert.That((live.Track(3)[0] - parent).Length, Is.EqualTo(.14f).Within(.0001));
        Assert.That(live.Track(4)[0].Y, Is.EqualTo(.14f).Within(.0001));
        for (int i = 0; i < saved.Length; i++)
        {
            var track = live.Track(i);
            Assert.That(track[^1], Is.EqualTo(saved[i].Xyz));
            Assert.That(track.ToArray().All(v => float.IsFinite(v.LengthSquared)), Is.True);
        }
        Assert.That(scene.Points, Is.EqualTo(saved));
        Assert.That(Bake().Checkpoints, Is.EqualTo(live.Checkpoints));
    }

    [Test]
    public void ANewSpringAffectsItsLiveNeighborButNotBeforeItAppears()
    {
        var scene = Branches();
        var extra = scene with { Links = [..scene.Links, new Link(4, 6)] };
        Vector3[] Track(Scene s) => LiveExpansion.Bake(s, [0, .5, 2], 0, 0, .25f, 0, 1, 1, 4, default, out _)
            .Track(4).ToArray();
        var a = Track(scene);
        var b = Track(extra);
        Assert.That(a[..4], Is.EqualTo(b[..4]));
        Assert.That(a[5..^1], Is.Not.EqualTo(b[5..^1]));
        Assert.That(a[^1], Is.EqualTo(b[^1]));
    }

    [Test]
    public void RootOnlyAndCancellation()
    {
        var scene = new Scene([new(1, 2, 3, 1)], [], [0]);
        var live = LiveExpansion.Bake(scene, [0], 5, .2f, .1f, 0, 1, 1, 5, default, out var times);
        Assert.That(times, Is.EqualTo(new[] { -.2f }));
        Assert.That(live.Track(0).ToArray(), Has.All.EqualTo(scene.Points[0].Xyz));
        Assert.Throws<OperationCanceledException>(() =>
            LiveExpansion.Bake(scene, [0], 5, .2f, .1f, 0, 1, 1, 5, new(true), out _));
    }
}
