using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Graphs3D.Core;
using Graphs3D.Core.Sokoban;
using Graphs3D.Render.OpenGL;
using OpenTK.Mathematics;

namespace Graphs3D.Cli.Takes;

internal readonly record struct TakeFrame(double Time, FrameView View, ReplaySample Replay);

/// <summary>Camera and replay samples at absolute frame indices, independent of resolution and selection.</summary>
internal sealed record TakePlan(int Version, string Key, int Fps, TakeFrame[] Frames, float[]? Births,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AlternativePath[]? Alternatives = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] LiveExpansion? Live = null)
{
    private const int CurrentVersion = 3;
    private static readonly JsonSerializerOptions Json = new(Recipe.Json)
    {
        IgnoreReadOnlyProperties = true,
        Converters = { new VectorConverter() }
    };

    internal static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    public static (TakePlan Plan, string Fingerprint) LoadOrBake(Recipe recipe, Scene scene, Replay replay,
        string sceneFile, bool rebake, TextWriter output, CancellationToken token, GameGraph<Position, Push>? directed = null)
    {
        string input = $"{CurrentVersion}|{recipe.Digest}|{HashFile(sceneFile)}";
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)));
        string directory = Path.GetDirectoryName(sceneFile)!;
        string name = key + ".take.json";
        string path = Path.Combine(directory, name);
        string checksum = Path.ChangeExtension(path, ".sha256");
        // A torn or edited frame table is cheap to reconstruct from the pinned layout.
        if (!rebake && File.Exists(path) && File.Exists(checksum))
        {
            string hash = HashFile(path);
            if (hash == File.ReadAllText(checksum))
            {
                using var stream = File.OpenRead(path);
                var cached = JsonSerializer.Deserialize<TakePlan>(stream, Json);
                if (cached?.Version == CurrentVersion && cached.Key == key && cached.Fps == recipe.Fps &&
                    cached.Frames?.Length == recipe.Count && (recipe.Alternatives == null || cached.Alternatives != null) &&
                    (recipe.Growth?.Live == null || cached.Live != null))
                {
                    output.WriteLine($"Loaded take {path}");
                    return (cached, hash);
                }
            }
        }
        // The layout cache stores only undirected springs. Reuse the directed
        // graph of a fresh bake, or reconstruct it once for a new take.
        if (recipe.NeedsDirectedGraph)
        {
            directed ??= recipe.Scene.BuildGraph(recipe.Game, replay, token);
            if (directed.Nodes.Count != scene.Points.Length || !directed.Route.SequenceEqual(scene.Route))
                throw new InvalidDataException("Cached scene no longer matches the game graph. Use --rebake.");
        }
        var growth = recipe.Growth?.Bake(recipe, scene, replay, token, directed);
        var plan = new TakePlan(CurrentVersion, key, recipe.Fps, Build(recipe, scene, replay, token),
            growth?.Births, recipe.Alternatives?.Find(recipe.Game, directed!, token), growth?.Live);
        Export.WriteFile(directory, name, stream => JsonSerializer.Serialize(stream, plan, Json));
        string fingerprint = HashFile(path);
        Export.WriteFile(directory, Path.GetFileName(checksum), stream => stream.Write(Encoding.ASCII.GetBytes(fingerprint)));
        output.WriteLine($"Saved take {path}");
        return (plan, fingerprint);
    }

    internal static TakeFrame[] Build(Recipe recipe, Scene scene, Replay replay, CancellationToken token = default)
    {
        var track = recipe.Camera;
        var clock = recipe.Motion is { } m
            ? new ReplayClock(recipe.Game, replay, m.Start, m.End, m.WalkWeight, m.PushWeight) : null;
        var frames = new TakeFrame[recipe.Count];
        track.ValidateAnchors(replay);
        var rail = track.Keys == null ? null : new Rail(track.Keys, scene);
        var (center, distance) = track.Type == "orbit" ? FitOrbit(recipe, scene, token) : (Vector3.Zero, 0f);
        for (int i = 0; i < frames.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            double time = (double)i / recipe.Fps;
            var sample = clock?.At(time) ?? default;
            if (rail != null)
            {
                var view = rail.At(time, track.Fov.At(time), i == 0 ? null : frames[i - 1].View);
                frames[i] = new(time, view, sample);
                continue;
            }
            float yaw = track.Yaw.At(time);
            var offset = Offset(yaw, track.Pitch.At(time));
            var target = center;
            var eye = center + offset * distance;
            if (track.Follow)
            {
                target = scene.Marker(sample.Push, sample.EdgeFraction);
                var drift = Vector3.Zero;
                float range = track.Distance.At(time);
                if (track.SafeFrame is float safe)
                {
                    // Pan and aim together. The board and marker still use the
                    // unsmoothed replay. Ease into the limit instead of hard clipping.
                    target += SoftDrift(scene, clock!, time, track.SmoothSeconds,
                        target, range, track.Fov.At(time), safe);
                }
                else if (track.SmoothSeconds > 0)
                {
                    // Centered tent kernel. Only smooth the eye, never cut across
                    // a corner with the marker or change the arrival time.
                    const int radius = 12;
                    for (int j = 1 - radius; j < radius; j++)
                    {
                        var s = clock!.At(time + track.SmoothSeconds * j / (2 * radius));
                        drift += (scene.Marker(s.Push, s.EdgeFraction) - target) * (radius - Math.Abs(j));
                    }
                    drift /= radius * radius;
                }
                // Keep the eye on its side of the target even on a long, rapid push.
                if (drift.Length > .45f * range) drift *= .45f * range / drift.Length;
                eye = target + offset * range + drift;
            }
            frames[i] = new(time, new FrameView(eye, target, yaw, track.Fov.At(time)), sample);
        }
        return frames;
    }

    private static Vector3 SoftDrift(Scene scene, ReplayClock clock, double t, double window,
        Vector3 marker, float range, float fov, float safe)
    {
        if (window == 0) return Vector3.Zero;
        const int radius = 32;
        var drift = Vector3.Zero;
        for (int j = 1 - radius; j < radius; j++)
        {
            var sample = clock.At(t + window * j / (2 * radius));
            float weight = (1 + MathF.Cos(MathF.PI * j / radius)) * (.5f / radius);
            drift += weight * (scene.Marker(sample.Push, sample.EdgeFraction) - marker);
        }
        // A ball of radius R about the sightline at distance D projects
        // within R/sqrt(D²-R²). Also stay clear of near-camera fading.
        float slope = safe * MathF.Tan(MathHelper.DegreesToRadians(fov * .5f));
        float limit = range * Math.Min(.4f, slope / MathF.Sqrt(1 + slope * slope));
        float ratio = drift.Length / limit;
        return drift / MathF.Sqrt(MathF.Sqrt(1 + ratio * ratio * ratio * ratio));
    }

    private static Vector3 Offset(float yaw, float pitch)
    {
        float a = MathHelper.DegreesToRadians(yaw), b = MathHelper.DegreesToRadians(pitch);
        return new(MathF.Sin(a) * MathF.Cos(b), MathF.Sin(b), MathF.Cos(a) * MathF.Cos(b));
    }

    private static (Vector3, float) FitOrbit(Recipe recipe, Scene scene, CancellationToken token)
    {
        var min = scene.Points[0].Xyz;
        var max = min;
        foreach (var p in scene.Points)
        {
            min = Vector3.ComponentMin(min, p.Xyz);
            max = Vector3.ComponentMax(max, p.Xyz);
        }

        // Fit all sampled directions once. For large graphs the eight corners
        // bound the same linear projection constraints at constant cost per frame.
        var center = (min + max) * .5f;
        var extents = max - center;
        var bounds = (long)scene.Points.Length * recipe.Count <= 30_000_000 ? scene.Points.Select(p => p.Xyz - center).ToArray()
            : Enumerable.Range(0, 8).Select(i => new Vector3(
                (i & 1) == 0 ? extents.X : -extents.X,
                (i & 2) == 0 ? extents.Y : -extents.Y,
                (i & 4) == 0 ? extents.Z : -extents.Z)).ToArray();
        float distance = 2;
        var track = recipe.Camera;
        for (int i = 0; i < recipe.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            double t = (double)i / recipe.Fps;
            float yaw = track.Yaw.At(t), a = MathHelper.DegreesToRadians(yaw);
            var back = Offset(yaw, track.Pitch.At(t));
            var right = new Vector3(MathF.Cos(a), 0, -MathF.Sin(a));
            var up = Vector3.Cross(back, right);
            float slope = MathF.Tan(MathHelper.DegreesToRadians(track.Fov.At(t) * .5f)) * (1 - 2 * track.Margin);
            foreach (var p in bounds)
            {
                float x = MathF.Abs(Vector3.Dot(p, right)), y = MathF.Abs(Vector3.Dot(p, up));
                float need = MathF.Max((x + .15f) * 9 / 16, y + .15f) / slope;
                distance = MathF.Max(distance, Vector3.Dot(p, back) + need + .15f);
            }
        }
        return (center, distance);
    }

    private sealed class VectorConverter : JsonConverter<Vector3>
    {
        public override Vector3 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException();
            reader.Read();
            float x = reader.GetSingle();
            reader.Read();
            float y = reader.GetSingle();
            reader.Read();
            float z = reader.GetSingle();
            if (!reader.Read() || reader.TokenType != JsonTokenType.EndArray) throw new JsonException();
            return new(x, y, z);
        }

        public override void Write(Utf8JsonWriter writer, Vector3 value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(value.X);
            writer.WriteNumberValue(value.Y);
            writer.WriteNumberValue(value.Z);
            writer.WriteEndArray();
        }
    }
}
