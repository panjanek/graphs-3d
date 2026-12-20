using System.Diagnostics;
using System.Globalization;
using Graphs3D.Render.OpenGL;

namespace Graphs3D.Cli.Takes;

internal static class TakeCommand
{
    internal const string Usage = """
        g3d recipe check take.json
        g3d bake take.json [--cache DIR] [--rebake]
        g3d take take.json --out DIR [--profile preview|final] [--width W] [--ss 1|2]
                 [--frame N | --from FIRST --to END --step N] [--resume] [--cache DIR]

        Indices start at zero. END is exclusive. Preview defaults to 960x540, final to 1920x1080.
        """;

    public static int Run(string[] args, TextWriter output, CancellationToken token)
    {
        if (args is [_, "--help"] or ["recipe", "check", "--help"])
        {
            output.WriteLine(Usage);
            return 0;
        }
        token.ThrowIfCancellationRequested();
        bool check = args[0] == "recipe", take = args[0] == "take";
        if (check && args is not ["recipe", "check", _] || args.Length < 2)
            throw new ArgumentException(Usage);
        string file = args[check ? 2 : 1];
        if (file.StartsWith('-')) throw new ArgumentException(Usage);
        string? directory = null;
        string cache = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!, ".g3d");
        string profile = "preview";
        int? from = null, to = null, frame = null, step = null, width = null, samples = null;
        bool resume = false, rebake = false;
        var seen = new HashSet<string>();
        for (int i = check ? 3 : 2; i < args.Length; i++)
        {
            string key = args[i];
            if (!seen.Add(key)) throw new ArgumentException($"Duplicate option '{key}'.");
            string Value()
            {
                if (++i >= args.Length || string.IsNullOrWhiteSpace(args[i]) || args[i].StartsWith("--"))
                    throw new ArgumentException($"Missing value for '{key}'.");
                return args[i];
            }
            int Integer(int min, int max) =>
                int.TryParse(Value(), NumberStyles.None, CultureInfo.InvariantCulture, out int x) && x >= min && x <= max
                    ? x : throw new ArgumentException($"{key} requires an integer in [{min}, {max}].");
            switch (key)
            {
                case "--cache": cache = Path.GetFullPath(Value()); break;
                case "--rebake" when !take: rebake = true; break;
                case "--out" when take: directory = Path.GetFullPath(Value()); break;
                case "--resume" when take: resume = true; break;
                case "--profile" when take: profile = Value(); break;
                case "--width" when take: width = Integer(128, 8192); break;
                case "--ss" when take: samples = Integer(1, 2); break;
                case "--frame" when take: frame = Integer(0, 999999); break;
                case "--from" when take: from = Integer(0, 999999); break;
                case "--to" when take: to = Integer(1, 1000000); break;
                case "--step" when take: step = Integer(1, 1000000); break;
                default: throw new ArgumentException($"Unexpected option '{key}'. See 'g3d {args[0]} --help'.");
            }
        }
        if (take && directory == null) throw new ArgumentException("Specify --out DIR for a take.");
        if (profile is not ("preview" or "final")) throw new ArgumentException("Use --profile preview or final.");
        if (frame.HasValue && (from.HasValue || to.HasValue || step.HasValue))
            throw new ArgumentException("--frame cannot be combined with --from, --to or --step.");

        var recipe = Recipe.Load(file);
        int start = frame ?? from ?? 0, end = frame + 1 ?? to ?? recipe.Count;
        if (start >= end || end > recipe.Count)
            throw new ArgumentException($"Invalid frame selection. Valid indices are 0 to {recipe.Count - 1}.");
        int w = width ?? (profile == "preview" ? 960 : 1920), h = w * 9 / 16;
        int ss = samples ?? (profile == "preview" ? 1 : 2);
        if (w % 16 != 0 || (long)w * h * ss * ss > 67108864)
            throw new ArgumentException("Use a multiple of 16 for --width and at most 64 megapixels after supersampling.");
        output.WriteLine($"{(recipe.Camera.Follow ? "Follow" : "Orbit")}, {recipe.Count} frames at {recipe.Fps} fps.");

        using var builder = new SceneBuilder(recipe.Game, recipe.Scene, output, token);
        if (check)
        {
            builder.Solve();
            output.WriteLine("Recipe valid.");
            return 0;
        }

        string sceneFile = Path.Combine(cache, recipe.Scene.Key(recipe.Game) + ".scene");
        var (scene, replay) = builder.LoadOrBake(sceneFile, rebake);
        var (plan, hash) = TakePlan.LoadOrBake(recipe, scene, replay, sceneFile, rebake, output, token);
        if (!take) return 0;

        var manifest = new RenderManifest(1, hash, typeof(StillRenderer).Module.ModuleVersionId.ToString(),
            builder.UseGpu(), profile, w, h, ss, recipe.Fps, recipe.Count);
        using var sequence = new FrameSequence(directory!, manifest, resume);
        using var renderer = new StillRenderer(scene);
        var timer = Stopwatch.StartNew();
        int rendered = 0, skipped = 0;
        for (int i = start; i < end; i += step ?? 1)
        {
            token.ThrowIfCancellationRequested();
            var sample = plan.Frames[i];
            bool written = sequence.Write(i, stream =>
            {
                var options = new StillOptions(w, h, ss, FollowDistance: recipe.Camera.Follow ? recipe.Camera.Distance.At(sample.Time) : null,
                    Push: sample.Replay.Push, ShowRoute: recipe.Route != "hidden", View: sample.View,
                    EdgeFraction: sample.Replay.EdgeFraction, ShowMarker: recipe.Motion != null, Trail: recipe.Route == "trail");
                var board = recipe.Board is { } b
                    ? new SokobanBoard(recipe.Game, replay, sample.Replay, b.Corner, b.Width, b.Margin) : null;
                renderer.WritePng(stream, options, board);
            });
            if (written) rendered++;
            else skipped++;
            if ((rendered + skipped) % 30 == 0) output.WriteLine($"Frame {i} of {recipe.Count - 1}, {timer.Elapsed.TotalSeconds:F1}s.");
        }
        output.WriteLine($"Rendered {rendered}, skipped {skipped} verified frames in {timer.Elapsed.TotalSeconds:F2}s. {directory}");
        return 0;
    }
}
