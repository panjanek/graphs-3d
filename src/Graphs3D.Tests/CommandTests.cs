using Graphs3D.Cli;
using System.Text.Json;

namespace Graphs3D.Tests;

public class CommandTests
{
    private static (int Code, string Output, string Error) Run(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = Commands.Run(args, output, error);
        return (code, output.ToString(), error.ToString());
    }

    [Test]
    public void ListIncludesBundledLevels()
    {
        var result = Run("list");
        Assert.That(result.Code, Is.Zero);
        Assert.That(result.Output, Does.Contain("online45").And.Contain("classic2a"));
        Assert.That(result.Error, Is.Empty);
    }

    [TestCase("solve")]
    [TestCase("solve missing-map.txt")]
    [TestCase("solve test1 --max-expanded")]
    [TestCase("solve test1 --max-expanded -1")]
    [TestCase("solve test1 --max-nodes 1")]
    [TestCase("solve test1 --mode fast")]
    [TestCase("solve test1 --mode auto --mode optimal")]
    [TestCase("solve test1 --max-expand 3")]
    [TestCase("render")]
    [TestCase("render online45")]
    [TestCase("render online45 --out shot.jpg")]
    [TestCase("render online45 --out shot.png --view orbit")]
    [TestCase("render online45 --out shot.png --ss 0")]
    [TestCase("render online45 --out shot.png --distance 4")]
    [TestCase("render online45 --out shot.png --pitch NaN")]
    [TestCase("render online45 --out shot.png --no-board --no-board")]
    [TestCase("render online45 --out shot.png --max-nodes 14")]
    [TestCase("render online45 --out shot.png --push 15")]
    public void InvalidInputPrintsAnError(string command)
    {
        var result = Run(command.Split(' '));
        Assert.That(result.Code, Is.EqualTo(1));
        Assert.That(result.Error, Is.Not.Empty);
    }

    [Test]
    public void ExportIsDeterministicAndEveryReplayPushHasADirectedEdge()
    {
        using var dir = new TempDirectory();
        string[] args = ["solve", "online45", "--out", dir.Path];
        var first = Run(args);
        Assert.That(first.Code, Is.Zero, first.Error);
        string Read(string name) => File.ReadAllText(Path.Combine(dir.Path, name));
        var report = Read("report.txt");
        var replay = Read("replay.json");
        var graph = Read("graph.json");
        Assert.That(report, Does.Contain("79 nodes, 158 directed edges"));
        Assert.That(first.Output, Does.Contain(report));
        Assert.That(Run(args).Code, Is.Zero);
        Assert.That(Read("replay.json"), Is.EqualTo(replay));
        Assert.That(Read("graph.json"), Is.EqualTo(graph));

        using var replayJson = JsonDocument.Parse(replay);
        using var graphJson = JsonDocument.Parse(graph);
        var r = replayJson.RootElement;
        var g = graphJson.RootElement;
        Assert.That(g.GetProperty("version").GetInt32(), Is.EqualTo(1));
        Assert.That(g.GetProperty("complete").GetBoolean(), Is.True);
        Assert.That(r.GetProperty("status").GetString(), Is.EqualTo("optimal"));
        Assert.That(r.GetProperty("pushes").GetInt32(), Is.EqualTo(14));
        Assert.That(r.GetProperty("walks").GetInt32(), Is.EqualTo(26));
        Assert.That(g.GetProperty("board").GetRawText(), Is.EqualTo(r.GetProperty("board").GetRawText()));
        Assert.That(g.GetProperty("route").GetRawText(), Is.EqualTo(r.GetProperty("route").GetRawText()));

        var route = r.GetProperty("route").EnumerateArray().Select(id => id.GetInt32()).ToArray();
        var pushes = r.GetProperty("moves").GetString()!.Where(char.IsUpper).ToArray();
        var edges = g.GetProperty("edges").EnumerateArray().ToArray();
        Assert.That(route, Has.Length.EqualTo(pushes.Length + 1));
        Assert.That(route[0], Is.Zero);
        Assert.That(g.GetProperty("nodes")[route[^1]].GetProperty("solved").GetBoolean(), Is.True);
        for (int i = 0; i < pushes.Length; i++)
            Assert.That(edges.Any(e => e.GetProperty("from").GetInt32() == route[i] &&
                e.GetProperty("to").GetInt32() == route[i + 1] &&
                e.GetProperty("move").GetProperty("direction").GetString() == pushes[i].ToString()), Is.True);
    }

    [Test]
    public void ExportRefusesToTruncateASolution()
    {
        using var dir = new TempDirectory();
        var result = Run("solve", "online45", "--out", dir.Path, "--max-nodes", "14");
        Assert.That(result.Code, Is.EqualTo(1));
        Assert.That(result.Error, Does.Contain("15 nodes"));
        Assert.That(Directory.EnumerateFiles(dir.Path), Is.Empty);
    }

    [Test]
    public void DistinguishesUnsolvableFromBudgetAndReadsExternalMaps()
    {
        using var dir = new TempDirectory();
        string map = Path.Combine(dir.Path, "my level.txt");
        File.WriteAllText(map, "2,1\n#####\n#* .#\n#####");
        Assert.That(Run("solve", map).Code, Is.EqualTo(2));
        var result = Run("solve", "online45", "--max-expanded", "0", "--out", dir.Path, "--max-nodes", "1");
        Assert.That(result.Code, Is.EqualTo(3));
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir.Path, "replay.json")));
        Assert.That(json.RootElement.GetProperty("status").GetString(), Is.EqualTo("budgetExceeded"));
        Assert.That(json.RootElement.GetProperty("moves").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(File.Exists(map), Is.True);
    }

    [Test]
    public void CancellationStopsBeforeExport()
    {
        using var dir = new TempDirectory();
        int code = Commands.Run(["solve", "classic2a", "--out", dir.Path],
            TextWriter.Null, TextWriter.Null, new CancellationToken(true));
        Assert.That(code, Is.EqualTo(130));
        Assert.That(Directory.EnumerateFiles(dir.Path), Is.Empty);
    }

    private sealed class TempDirectory : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("g3d-").FullName;
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
