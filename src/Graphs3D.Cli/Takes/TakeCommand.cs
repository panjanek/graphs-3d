using System.Diagnostics;
using System.Globalization;
using Graphs3D.Core;
using Graphs3D.Core.Sokoban;
using Graphs3D.Render.OpenGL;

namespace Graphs3D.Cli.Takes;

internal static class TakeCommand
{
    internal const string Usage = """
        g3d recipe check take.json
        g3d bake take.json [--cache DIR] [--rebake]
        g3d strip take.json --out strip.png [--count N] [--columns N] [--width W] [--ss 1|2]
                  [--from FIRST --to END] [--cache DIR]
        g3d take take.json --out DIR [--profile preview|720p|final|4k] [--width W] [--ss 1|2]
                 [--frame N | --from FIRST --to END --step N] [--resume] [--cache DIR] [--writers 1..8]

        Indices start at zero. END is exclusive. Preview defaults to 960x540, final to 1920x1080.
        For bake, strip and take add --stats FILE.json to record CPU and GPU timings.
        For strip and take use --cull auto|on|off to select GPU visibility filtering.
        """;

    public static int Run(string[] args, TextWriter output, CancellationToken token)
    {
        if (args is [_, "--help"] or ["recipe", "check", "--help"])
        {
            output.WriteLine(Usage);
            return 0;
        }
        token.ThrowIfCancellationRequested();
        bool check = args[0] == "recipe", take = args[0] == "take", strip = args[0] == "strip";
        if (check && args is not ["recipe", "check", _] || args.Length < 2)
            throw new ArgumentException(Usage);
        string file = args[check ? 2 : 1];
        if (file.StartsWith('-')) throw new ArgumentException(Usage);
        string? directory = null;
        string cache = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!, ".g3d");
        string profile = "preview";
        int? from = null, to = null, frame = null, step = null, width = null, samples = null;
        int? count = null, columns = null, writers = null;
        bool resume = false, rebake = false;
        RunStats? stats = null;
        Culling culling = Culling.Auto;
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
                case "--stats": stats = new RunStats(Value()); break;
                case "--cull" when take || strip: culling = RunStats.ParseCull(Value()); break;
                case "--rebake" when args[0] == "bake": rebake = true; break;
                case "--out" when take || strip: directory = Path.GetFullPath(Value()); break;
                case "--count" when strip: count = Integer(2, 100); break;
                case "--writers" when take: writers = Integer(1, 8); break;
                case "--columns" when strip: columns = Integer(1, 100); break;
                case "--resume" when take: resume = true; break;
                case "--profile" when take: profile = Value(); break;
                case "--width" when take || strip: width = Integer(strip ? 192 : 128, 8192); break;
                case "--ss" when take || strip: samples = Integer(1, 2); break;
                case "--frame" when take: frame = Integer(0, 999999); break;
                case "--from" when take || strip: from = Integer(0, 999999); break;
                case "--to" when take || strip: to = Integer(1, 1000000); break;
                case "--step" when take: step = Integer(1, 1000000); break;
                default: throw new ArgumentException($"Unexpected option '{key}'. See 'g3d {args[0]} --help'.");
            }
        }
        if (take && directory == null) throw new ArgumentException("Specify --out DIR for a take.");
        if (strip && !string.Equals(Path.GetExtension(directory), ".png", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Specify --out with a .png filename for a strip.");
        if (frame.HasValue && (from.HasValue || to.HasValue || step.HasValue))
            throw new ArgumentException("--frame cannot be combined with --from, --to or --step.");

        var recipe = Recipe.Load(file);
        int start = frame ?? from ?? 0, end = frame + 1 ?? to ?? recipe.Count;
        if (start >= end || end > recipe.Count)
            throw new ArgumentException($"Invalid frame selection. Valid indices are 0 to {recipe.Count - 1}.");
        var (profileWidth, profileSamples) = profile switch
        {
            "preview" => strip ? (480, 2) : (960, 1),
            "720p" => (1280, 2),
            "final" => (1920, 2),
            "4k" => (3840, 2),
            _ => throw new ArgumentException("Use --profile preview, 720p, final or 4k.")
        };
        int w = width ?? profileWidth, h = w * 9 / 16;
        int ss = samples ?? profileSamples;
        int tiles = count ?? Math.Min(9, end - start);
        if (strip && (tiles < 2 || tiles > end - start || columns > tiles))
            throw new ArgumentException("Use 2 or more distinct frames and at most one column per sample.");
        if (w % 16 != 0 || (long)w * h * ss * ss > 67108864)
            throw new ArgumentException("Use a multiple of 16 for --width and at most 64 megapixels after supersampling.");
        output.WriteLine($"{recipe.Camera.Type}, {recipe.Count} frames at {recipe.Fps} fps.");

        using var builder = new SceneBuilder(recipe.Game, recipe.Scene, output, token, stats);
        if (check)
        {
            var solution = builder.Solve();
            recipe.Camera.ValidateAnchors(solution);
            if (recipe.Alternatives is { } settings)
            {
                var graph = recipe.Scene.BuildGraph(recipe.Game, solution, token);
                settings.Report(settings.Find(recipe.Game, graph, token), output);
            }
            output.WriteLine("Recipe valid.");
            return 0;
        }

        string sceneFile = Path.Combine(cache, recipe.Scene.Key(recipe.Game) + ".scene");
        GameGraph<Position, Push>? directed = null;
        var (scene, replay) = builder.LoadOrBake(sceneFile, rebake, recipe.Camera.ValidateAnchors,
            recipe.NeedsDirectedGraph ? graph => directed = graph : null);
        var (plan, hash) = TakePlan.LoadOrBake(recipe, scene, replay, sceneFile, rebake, output, token, directed);
        directed = null;
        recipe.Alternatives?.Report(plan.Alternatives ?? [], output);
        if (plan.Live != null)
        {
            int discovered = plan.Births!.Count(t => t <= plan.Frames[^1].Time);
            output.WriteLine($"Live expansion: {discovered} of {scene.Points.Length} positions by the final frame, " +
                $"{plan.Live.Checkpoints.Length:N0} bytes of motion checkpoints.");
        }
        if (!take && !strip)
        {
            stats?.Save(scene, output);
            return 0;
        }

        string device = builder.UseGpu();
        using var renderer = new StillRenderer(scene, recipe.Style, plan.Births, recipe.Growth?.FadeSeconds ?? 0,
            stats?.Graphics, culling, plan.Alternatives?.Select(p => p.Nodes).ToArray(), plan.Live);
        (StillOptions Options, IBoardOverlay? Board) Frame(int index)
        {
            var sample = plan.Frames[index];
            var motion = sample.Replay;
            int marker = motion.Push + (motion.EdgeFraction > 0 ? 1 : 0);
            bool visible = plan.Births == null || plan.Births[scene.Route[marker]] <= sample.Time;
            var options = new StillOptions(w, h, ss,
                FollowDistance: recipe.Camera.Type == "orbit" ? null : (sample.View.Eye - sample.View.Target).Length,
                Push: motion.Push, ShowRoute: recipe.Route != "hidden", View: sample.View,
                EdgeFraction: motion.EdgeFraction, ShowMarker: recipe.Motion != null && visible,
                Trail: recipe.Route == "trail", Time: (float)sample.Time, Index: index);
            var board = recipe.Board is { } b
                ? new SokobanBoard(recipe.Game, replay, motion, b.Corner, b.Width, b.Margin) : null;
            return (options, board);
        }
        if (strip)
        {
            PreviewStrip.Write(directory!, w, h, columns ?? Math.Min(3, tiles), PreviewStrip.Indices(start, end, tiles),
                recipe.Fps, i =>
                {
                    var (options, board) = Frame(i);
                    return renderer.Draw(options, board);
                }, token);
            output.WriteLine($"Saved {tiles} samples to {directory}");
            stats?.Save(scene, output);
            return 0;
        }
        var manifest = new RenderManifest(1, hash, typeof(StillRenderer).Module.ModuleVersionId.ToString(),
            device, profile, w, h, ss, recipe.Fps, recipe.Count, culling.ToString());
        using var sequence = new FrameSequence(directory!, manifest, resume);
        var timer = Stopwatch.StartNew();
        int rendered = 0, skipped = 0;
        // Keep the default pool within 128 MiB at high output resolutions.
        int slots = writers ?? Math.Clamp(128 * 1024 * 1024 / (w * h * 4), 1, Math.Min(3, Environment.ProcessorCount));
        slots = Math.Min(slots, 1 + (end - start - 1) / (step ?? 1));
        using (var queue = new PngQueue(sequence, w, h, slots))
        {
            for (int i = start; i < end; i += step ?? 1)
            {
                token.ThrowIfCancellationRequested();
                bool written = queue.Write(i, bitmap =>
                {
                    var (options, board) = Frame(i);
                    renderer.Draw(options, board, bitmap);
                    return stats?.Graphics.Frames[^1];
                });
                if (written) rendered++;
                else skipped++;
                if ((rendered + skipped) % 30 == 0) output.WriteLine($"Frame {i} of {recipe.Count - 1}, {timer.Elapsed.TotalSeconds:F1}s.");
            }
        }
        timer.Stop();
        if (stats != null)
        {
            stats.SequenceMs = timer.Elapsed.TotalMilliseconds;
            stats.Writers = slots;
            stats.Skipped = skipped;
        }
        output.WriteLine($"Rendered {rendered}, skipped {skipped} verified frames in {timer.Elapsed.TotalSeconds:F2}s. {directory}");
        stats?.Save(scene, output);
        return 0;
    }
}
