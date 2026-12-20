using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Graphs3D.Core.Sokoban;
using Graphs3D.Render.OpenGL;
using OpenTK.Mathematics;

namespace Graphs3D.Cli.Takes;

internal sealed record Motion(double Start, double End, double WalkWeight, double PushWeight);
internal sealed record BoardSettings(string Corner, float Width, float Margin);
internal sealed record CameraTrack(string Type, Curve Yaw, Curve Pitch, Curve Fov, Curve Distance,
    double SmoothSeconds, float Margin, RailKey[]? Keys, float? SafeFrame = null)
{
    public bool Follow => Type == "follow";

    public void ValidateAnchors(Replay replay)
    {
        if (Keys == null) return;
        foreach (var k in Keys)
            if (Math.Max(k.Anchor, k.LookAt) > replay.Pushes)
                throw new InvalidDataException($"Missing solution[{Math.Max(k.Anchor, k.LookAt)}]. The route ends at push {replay.Pushes}.");
    }
}

internal sealed record Recipe(SokobanGame Game, SceneSettings Scene, int Fps, int Count,
    Motion? Motion, CameraTrack Camera, BoardSettings? Board, string Route, string Digest,
    Reveal? Growth, GraphStyle Style, AlternativeSettings? Alternatives = null)
{
    public bool NeedsDirectedGraph => Alternatives != null || Growth?.BreadthFirst == true;

    internal static readonly JsonSerializerOptions Json = new()
    {
        AllowDuplicateProperties = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static JsonElement Read(string path)
    {
        try { return JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(path), Json); }
        catch (JsonException ex) { throw new InvalidDataException($"Invalid JSON in {path}. {ex.Message}", ex); }
    }

    public static Recipe Load(string file)
    {
        var take = Read(file);
        Fields(take, "take", "version", "scene", "duration", "fps", "aspect", "reveal", "motion", "camera", "look", "board");
        Version(take);
        var scene = Required(take, "scene");
        string directory = Path.GetDirectoryName(Path.GetFullPath(file))!;
        if (scene.ValueKind == JsonValueKind.String)
        {
            string path = Path.GetFullPath(Text(scene, "scene"), directory);
            directory = Path.GetDirectoryName(path)!;
            scene = Read(path);
        }
        var (game, settings) = ReadScene(scene, directory);
        double duration = Number(Required(take, "duration"), "duration", 0.001, 86400);
        int fps = Integer(take, "fps", 1, 240, 30);
        double frames = duration * fps;
        if (Math.Abs(frames - Math.Round(frames)) > 1e-7 || frames < 1 || frames > 1000000)
            throw new InvalidDataException("duration × fps must give a whole number of frames from 1 to 1000000.");
        Choice(take, "aspect", "16:9");
        var growth = take.TryGetProperty("reveal", out var reveal) ? Reveal.Parse(reveal, duration) : null;

        Motion? motion = null;
        if (take.TryGetProperty("motion", out var m))
        {
            Fields(m, "motion", "type", "route", "pace", "start", "end", "walkWeight", "pushWeight");
            Type(m, "replay");
            Choice(m, "route", "solution");
            Choice(m, "pace", "actions");
            double start = Get(m, "start", 0, duration, 0), end = Get(m, "end", 0, duration, duration);
            if (end <= start) throw new InvalidDataException("motion.end must be later than motion.start.");
            motion = new(start, end, Get(m, "walkWeight", .001, 1000, 1), Get(m, "pushWeight", .001, 1000, 4.5));
        }

        if (growth?.LeadPushes != null && motion == null)
            throw new InvalidDataException("An along-route or live reveal requires replay motion.");
        var c = Required(take, "camera");
        if (c.ValueKind != JsonValueKind.Object) throw new InvalidDataException("camera must be an object.");
        string cameraType = Type(c, "follow", "orbit", "rail");
        RailKey[]? keys = null;
        bool soft = false;
        if (cameraType == "rail")
        {
            Fields(c, "camera", "type", "spline", "pace", "keys", "fovDeg");
            keys = RailKey.Parse(c, duration);
        }
        else if (cameraType == "follow")
        {
            Fields(c, "camera", "type", "target", "lock", "smoothSeconds", "distance", "yawDeg", "pitchDeg", "fovDeg", "safeFrame");
            Choice(c, "target", "marker");
            soft = Choice(c, "lock", "exact", "soft") == "soft";
            if (!soft && c.TryGetProperty("safeFrame", out _))
                throw new InvalidDataException("safeFrame requires a soft follow camera.");
            if (motion == null) throw new InvalidDataException("A follow camera requires replay motion.");
        }
        else
        {
            Fields(c, "camera", "type", "target", "fit", "margin", "yawDeg", "pitchDeg", "fovDeg");
            Choice(c, "target", "graph.center");
            Choice(c, "fit", "whole-scene");
        }
        Curve Track(string name, double min, double max, double fallback) => c.TryGetProperty(name, out var value)
            ? Curve.Parse(value, name, duration, min, max) : Curve.Constant(fallback);
        var camera = new CameraTrack(cameraType, Track("yawDeg", -36000, 36000, 0), Track("pitchDeg", -90, 90, 0),
            Track("fovDeg", 10, 120, 42), Track("distance", .5, 1000, soft ? 7 : 5),
            Get(c, "smoothSeconds", 0, 10, soft ? 1.8 : .45), (float)Get(c, "margin", 0, .45, .08), keys,
            soft ? (float)Get(c, "safeFrame", .05, .75, .5) : null);

        string route = motion == null ? "full" : "trail";
        var style = GraphStyle.Harbor;
        AlternativeSettings? alternatives = null;
        if (take.TryGetProperty("look", out var look))
        {
            style = ReadStyle(look);
            route = Choice(look, "route", route, "hidden", "full", "trail");
            if (look.TryGetProperty("alternatives", out var paths))
            {
                if (route == "hidden") throw new InvalidDataException("Alternatives require a visible route.");
                alternatives = AlternativeSettings.Parse(paths);
            }
        }
        if (route == "trail" && motion == null) throw new InvalidDataException("A trail requires replay motion.");

        BoardSettings? board = null;
        if (take.TryGetProperty("board", out var b))
        {
            Fields(b, "board", "type", "corner", "widthFraction", "marginFraction");
            if (Type(b, "off", "replay") == "off") Fields(b, "board", "type");
            else
            {
                if (motion == null) throw new InvalidDataException("A replay board requires replay motion.");
                board = new(Choice(b, "corner", "bottom-left", "bottom-right", "top-left", "top-right"),
                    (float)Get(b, "widthFraction", .05, .45, .244), (float)Get(b, "marginFraction", 0, .2, .043));
            }
        }
        string digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(take.GetRawText() + "\n" + scene.GetRawText())));
        return new(game, settings, fps, (int)Math.Round(frames), motion, camera, board, route, digest, growth, style, alternatives);
    }

    private static GraphStyle ReadStyle(JsonElement look)
    {
        Fields(look, "look", "palette", "route", "colors", "edgeOpacity", "nodeScale", "glow", "linkFraction",
            "shading", "nodeOpacity", "deadOpacity", "deadEdgeOpacity", "nodeFraction", "sampling", "crossLinkOpacity",
            "alternatives");
        bool branches = Choice(look, "sampling", "independent", "branches") == "branches";
        if (!branches && look.TryGetProperty("crossLinkOpacity", out _))
            throw new InvalidDataException("crossLinkOpacity requires branch sampling.");
        var style = Choice(look, "palette", "harbor", "aurora", "signal", "voltage", "laser") switch
        {
            "signal" => GraphStyle.Signal,
            "voltage" => GraphStyle.Voltage,
            "laser" => GraphStyle.Laser,
            "aurora" => GraphStyle.Aurora,
            _ => GraphStyle.Harbor
        };
        if (look.TryGetProperty("colors", out var colors))
        {
            Fields(colors, "colors", "background", "haze", "reachable", "dead", "unknown", "completed", "ahead",
                "alternative", "alternative2");
            Vector3 Color(string name, Vector3 fallback)
            {
                if (!colors.TryGetProperty(name, out var value)) return fallback;
                string text = Text(value, name);
                if (text.Length != 7 || text[0] != '#' || !int.TryParse(text.AsSpan(1),
                    System.Globalization.NumberStyles.AllowHexSpecifier, null, out int color))
                    throw new InvalidDataException($"colors.{name} must be #RRGGBB.");
                return new Vector3(color >> 16, (color >> 8) & 255, color & 255) / 255f;
            }
            style = style with
            {
                Background = Color("background", style.Background), Haze = Color("haze", style.Haze),
                Reachable = Color("reachable", style.Reachable), Dead = Color("dead", style.Dead),
                Unknown = Color("unknown", style.Unknown), Completed = Color("completed", style.Completed),
                Ahead = Color("ahead", style.Ahead),
                Alternative = Color("alternative", style.Alternative),
                Alternative2 = Color("alternative2", style.Alternative2)
            };
        }
        float edgeOpacity = (float)Get(look, "edgeOpacity", 0, 3, 1);
        return style with
        {
            Flat = look.TryGetProperty("shading", out _) ? Choice(look, "shading", "flat", "lit") == "flat" : style.Flat,
            EdgeOpacity = edgeOpacity,
            DeadEdgeOpacity = (float)Get(look, "deadEdgeOpacity", 0, 3, edgeOpacity),
            NodeOpacity = (float)Get(look, "nodeOpacity", 0, 1, 1),
            DeadOpacity = (float)Get(look, "deadOpacity", 0, 1, 1),
            NodeFraction = (float)Get(look, "nodeFraction", 0, 1, 1),
            LinkFraction = (float)Get(look, "linkFraction", 0, 1, 1),
            PreserveBranches = branches,
            CrossLinkOpacity = (float)Get(look, "crossLinkOpacity", 0, 1, 1),
            Glow = (float)Get(look, "glow", 0, 3, style.Glow),
            NodeScale = (float)Get(look, "nodeScale", .25, 2, 1)
        };
    }

    private static (SokobanGame, SceneSettings) ReadScene(JsonElement scene, string directory)
    {
        Fields(scene, "scene", "version", "game", "solve", "graph", "layout");
        Version(scene);
        var g = Required(scene, "game");
        Fields(g, "game", "type", "level", "puzzle");
        Type(g, "sokoban");
        string level = Text(Required(g, "level"), "level");
        var game = g.TryGetProperty("puzzle", out _)
            ? Levels.LoadPuzzle(Path.GetFullPath(level, directory), Integer(g, "puzzle", 0, int.MaxValue, 0))
            : Levels.Load(Levels.Names.Contains(level, StringComparer.OrdinalIgnoreCase)
                ? level : Path.GetFullPath(level, directory));
        var settings = new SceneSettings();
        if (scene.TryGetProperty("solve", out var solve))
        {
            Fields(solve, "solve", "type", "objective", "maxExpanded");
            bool optimal = Type(solve, "a-star", "auto") == "a-star";
            if (optimal) Choice(solve, "objective", "fewest-pushes");
            else Fields(solve, "solve", "type", "maxExpanded");
            settings = settings with { Mode = optimal ? SolveMode.Optimal : SolveMode.Auto,
                MaxExpanded = Integer(solve, "maxExpanded", 0, int.MaxValue, 500000) };
        }
        if (scene.TryGetProperty("graph", out var graph))
        {
            Fields(graph, "graph", "type", "maxNodes", "maxSideMoves", "deadEnds", "radius");
            Type(graph, "solution-neighborhood");
            string deadEnds = Choice(graph, "deadEnds", "expand", "one-step", "terminal");
            settings = settings with { MaxNodes = Integer(graph, "maxNodes", 1, 1000000, 10000),
                MaxSideMoves = Integer(graph, "maxSideMoves", 0, int.MaxValue, int.MaxValue),
                Radius = graph.TryGetProperty("radius", out _) ? Integer(graph, "radius", 0, 1000000, 0) : null,
                StopAtDeadlocks = deadEnds == "one-step", TerminalLosses = deadEnds == "terminal" };
        }
        if (scene.TryGetProperty("layout", out var layout))
        {
            Fields(layout, "layout", "type", "seed", "iterations", "edgeLength", "routeSpacing");
            Type(layout, "force");
            settings = settings with { Seed = Integer(layout, "seed", 0, int.MaxValue, 11),
                Iterations = Integer(layout, "iterations", 1, 10000, 400),
                EdgeLength = (float)Get(layout, "edgeLength", .1, 10, 1),
                RouteSpacing = (float)Get(layout, "routeSpacing", 0, 5, 0) };
        }
        return (game, settings);
    }

    private static void Version(JsonElement o)
    {
        if (Integer(o, "version", 1, 1, 0) != 1) throw new InvalidDataException("Expected version 1.");
    }

    internal static void Fields(JsonElement o, string name, params string[] allowed)
    {
        if (o.ValueKind != JsonValueKind.Object) throw new InvalidDataException($"{name} must be an object.");
        foreach (var field in o.EnumerateObject())
            if (!allowed.Contains(field.Name)) throw new InvalidDataException($"Unexpected field {name}.{field.Name}.");
    }

    internal static JsonElement Required(JsonElement o, string name) =>
        o.TryGetProperty(name, out var value) ? value : throw new InvalidDataException($"Missing {name}.");

    private static string Text(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()! : throw new InvalidDataException($"Expected a string for {name}.");

    private static string Type(JsonElement o, params string[] allowed)
    {
        Required(o, "type");
        return Choice(o, "type", allowed);
    }

    internal static string Choice(JsonElement o, string name, params string[] allowed)
    {
        if (!o.TryGetProperty(name, out var value)) return allowed[0];
        string text = Text(value, name);
        return allowed.Contains(text) ? text : throw new InvalidDataException(
            $"Unsupported {name} '{text}'. Expected {string.Join(" or ", allowed.Distinct())}.");
    }

    internal static int Integer(JsonElement o, string name, int min, int max, int fallback)
    {
        if (!o.TryGetProperty(name, out var value)) return fallback;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int n) && n >= min && n <= max
            ? n : throw new InvalidDataException($"{name} requires an integer in [{min}, {max}].");
    }

    private static double Get(JsonElement o, string name, double min, double max, double fallback) =>
        o.TryGetProperty(name, out var value) ? Number(value, name, min, max) : fallback;

    internal static double Number(JsonElement value, string name, double min, double max) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double n) && n >= min && n <= max
            ? n : throw new InvalidDataException($"{name} requires a number in [{min}, {max}].");
}
