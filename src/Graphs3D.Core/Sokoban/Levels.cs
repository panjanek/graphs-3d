using System.Globalization;

namespace Graphs3D.Core.Sokoban;

public static class Levels
{
    private static readonly System.Reflection.Assembly Assembly = typeof(Levels).Assembly;

    public static IReadOnlyList<string> Names { get; } = Assembly.GetManifestResourceNames()
        .Where(name => name.StartsWith("sokoban-", StringComparison.Ordinal) && name.EndsWith(".txt", StringComparison.Ordinal))
        .Select(name => name["sokoban-".Length..^4]).Order(StringComparer.Ordinal).ToArray();

    public static SokobanGame Load(string nameOrPath)
    {
        var name = Names.FirstOrDefault(id => id.Equals(nameOrPath, StringComparison.OrdinalIgnoreCase));
        if (name is null)
        {
            if (!File.Exists(nameOrPath))
                throw new FileNotFoundException($"Unknown level or file '{nameOrPath}'. Try 'g3d list'.");
            return Parse(File.ReadAllText(nameOrPath));
        }

        using var reader = new StreamReader(Assembly.GetManifestResourceStream($"sokoban-{name}.txt")!);
        return Parse(reader.ReadToEnd());
    }

    /// <summary>Read the GUI's zero-based x,y header and map alphabet, preserving leading spaces.</summary>
    public static SokobanGame Parse(string text)
    {
        using var reader = new StringReader(text);
        var header = reader.ReadLine()?.Split(',', StringSplitOptions.TrimEntries);
        if (header?.Length != 2 ||
            !int.TryParse(header[0], NumberStyles.None, CultureInfo.InvariantCulture, out int x) ||
            !int.TryParse(header[1], NumberStyles.None, CultureInfo.InvariantCulture, out int y))
            throw new InvalidDataException("Expected a zero-based player coordinate x,y on the first line.");

        var rows = new List<string>();
        while (reader.ReadLine() is { } line)
            rows.Add(line.TrimEnd(' '));
        while (rows.Count > 0 && rows[^1].Length == 0)
            rows.RemoveAt(rows.Count - 1);

        var player = new Cell(x, y);
        var floor = new HashSet<Cell>();
        for (int row = 0; row < rows.Count; row++)
        for (int col = 0; col < rows[row].Length; col++)
        {
            char tile = rows[row][col];
            if (tile == '#') continue;
            if (tile is not (' ' or '.' or '*' or '+'))
                throw new InvalidDataException($"Invalid map symbol '{tile}' at ({col},{row}).");
            floor.Add(new Cell(col, row));
        }

        if (!floor.Contains(player) || rows[y][x] is '*' or '+')
            throw new InvalidDataException("The player must start on an empty floor or goal.");

        // Flood in from ragged row boundaries. Exterior spaces must not become playable cells.
        bool Outside(Cell p) => p.Y < 0 || p.Y >= rows.Count || p.X < 0 || p.X >= rows[p.Y].Length;
        var exterior = new Queue<Cell>(floor.Where(p => Direction.All.Any(d => Outside(p.Step(d)))));
        while (exterior.TryDequeue(out var p))
        {
            if (!floor.Remove(p)) continue;
            if (p == player || rows[p.Y][p.X] != ' ')
                throw new InvalidDataException("The map is open. Walls must enclose the player, crates and goals.");
            foreach (var direction in Direction.All)
                if (floor.Contains(p.Step(direction)))
                    exterior.Enqueue(p.Step(direction));
        }

        return new SokobanGame(rows.AsReadOnly(), floor.OrderBy(p => p.Y).ThenBy(p => p.X).ToArray(), player);
    }
}
