using System.Security.Cryptography;
using System.Text;
using Graphs3D.Core.Sokoban;
using Graphs3D.Render.OpenGL;
using OpenTK.Mathematics;

namespace Graphs3D.Cli;

internal static class SceneCache
{
    // Bump when search order, selection, layout or the binary representation changes.
    private const int Version = 1;

    internal static string Key(SokobanGame game, int maxNodes, int seed, int iterations)
    {
        string input = $"{Version}|{maxNodes}|{seed}|{iterations}|{game.Player}|" + string.Join('\n', game.Rows);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)));
    }

    public static void Save(string file, Scene scene, Replay replay)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        Export.WriteFile(Path.GetDirectoryName(file)!, Path.GetFileName(file), stream =>
        {
            using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
            writer.Write(Version);
            writer.Write(replay.Moves);
            writer.Write(scene.Points.Length);
            writer.Write(scene.Links.Length);
            foreach (int i in scene.Route) writer.Write(i);
            foreach (var p in scene.Points)
            {
                writer.Write(p.X);
                writer.Write(p.Y);
                writer.Write(p.Z);
                writer.Write(p.W);
            }
            foreach (var link in scene.Links)
            {
                writer.Write(link.A);
                writer.Write(link.B);
            }
        });
    }

    public static (Scene Scene, Replay Replay) Load(string file, SokobanGame game)
    {
        using var stream = File.OpenRead(file);
        using var reader = new BinaryReader(stream);
        try
        {
            return Read(reader, game);
        }
        catch (Exception ex) when (ex is EndOfStreamException or FormatException or InvalidDataException)
        {
            throw new InvalidDataException($"Invalid scene cache '{file}'. Use --rebake. {ex.Message}", ex);
        }
    }

    private static (Scene, Replay) Read(BinaryReader reader, SokobanGame game)
    {
        var stream = reader.BaseStream;
        if (reader.ReadInt32() != Version) throw new InvalidDataException("Incompatible version.");
        var replay = Replay.Verify(game, reader.ReadString());
        int n = reader.ReadInt32(), m = reader.ReadInt32();
        var route = new int[replay.Positions.Count];
        if (n < route.Length || m < route.Length - 1 || stream.Length - stream.Position != route.Length * 4L + n * 16L + m * 8L)
            throw new InvalidDataException("Inconsistent size.");
        int Node()
        {
            int id = reader.ReadInt32();
            return (uint)id < (uint)n ? id : throw new InvalidDataException("Invalid node ID.");
        }
        for (int i = 0; i < route.Length; i++) route[i] = Node();
        var points = new Vector4[n];
        for (int i = 0; i < n; i++)
        {
            points[i] = new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            if (!float.IsFinite(points[i].LengthSquared)) throw new InvalidDataException("Invalid point.");
        }
        for (int i = 0; i < route.Length; i++)
            if (points[route[i]].W != i + 1) throw new InvalidDataException("Route and node tags disagree.");
        var links = new Link[m];
        for (int i = 0; i < m; i++) links[i] = new(Node(), Node());
        return (new Scene(points, links, route), replay);
    }
}
