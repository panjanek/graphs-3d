using System.Text;

namespace Graphs3D.Core.Sokoban;

/// <summary>Lowercase walks and uppercase pushes, with a canonical position at the start and after each push.</summary>
public sealed record Replay(string Moves, IReadOnlyList<Position> Positions)
{
    public int Pushes => Positions.Count - 1;
    public int Walks => Moves.Length - Pushes;

    /// <summary>Actual player cell immediately after a push, or the starting square for zero.</summary>
    public int PlayerAt(SokobanGame game, int push)
    {
        if (push < 0 || push > Pushes) throw new ArgumentOutOfRangeException(nameof(push));
        int player = game.Player;
        foreach (char step in Moves)
        {
            if (push == 0) break;
            player = game.Neighbor(player, Direction.All.IndexOf(char.ToUpperInvariant(step)));
            if (char.IsUpper(step)) push--;
        }
        return player;
    }

    public static Replay FromPushes(SokobanGame game, IEnumerable<Push> moves)
    {
        var text = new StringBuilder();
        var boxes = game.Initial.Boxes;
        int player = game.Player;
        foreach (var move in moves)
        {
            int d = Direction.All.IndexOf(move.Direction);
            if (d < 0 || !boxes.Contains(move.Box)) throw new InvalidDataException("Invalid push.");
            int stance = game.Neighbor(move.Box, d ^ 1);
            int next = game.Neighbor(move.Box, d);
            if (next < 0 || boxes.Contains(next)) throw new InvalidDataException("Blocked push.");

            // Equivalent positions may have been entered from different squares.
            // Never use the region representative as the on-screen player.
            text.Append(ShortestWalk(game, boxes, player, stance));
            text.Append(move.Direction);
            boxes = boxes.Remove(move.Box).Add(next);
            player = move.Box;
        }
        return Verify(game, text.ToString());
    }

    private static string ShortestWalk(SokobanGame game, CellSet boxes, int start, int end)
    {
        if (start == end) return "";
        var previous = new int[game.Cells.Count];
        Array.Fill(previous, -1);
        previous[start] = 4;
        var queue = new Queue<int>();
        queue.Enqueue(start);
        while (queue.TryDequeue(out int p))
        {
            if (p == end)
            {
                var walk = new Stack<char>();
                while (p != start)
                {
                    int d = previous[p];
                    walk.Push(char.ToLowerInvariant(Direction.All[d]));
                    p = game.Neighbor(p, d ^ 1);
                }
                return new string(walk.ToArray());
            }
            for (int d = 0; d < 4; d++)
            {
                int next = game.Neighbor(p, d);
                if (next < 0 || previous[next] >= 0 || boxes.Contains(next)) continue;
                previous[next] = d;
                queue.Enqueue(next);
            }
        }
        throw new InvalidDataException("The player cannot reach the push stance.");
    }

    /// <summary>Independently execute every step against the real board, including case and final win.</summary>
    public static Replay Verify(SokobanGame game, string moves)
    {
        var positions = new List<Position> { game.Initial };
        var boxes = game.Initial.Boxes;
        int player = game.Player;
        for (int i = 0; i < moves.Length; i++)
        {
            char action = moves[i];
            int d = Direction.All.IndexOf(char.ToUpperInvariant(action));
            if (d < 0 || boxes == game.Goals)
                throw new InvalidDataException($"Invalid action at step {i + 1}.");
            int next = game.Neighbor(player, d);
            if (next < 0 || boxes.Contains(next) != char.IsUpper(action))
                throw new InvalidDataException($"Illegal walk or push at step {i + 1}.");
            if (boxes.Contains(next))
            {
                int dest = game.Neighbor(next, d);
                if (dest < 0 || boxes.Contains(dest))
                    throw new InvalidDataException($"Blocked crate at step {i + 1}.");
                boxes = boxes.Remove(next).Add(dest);
                positions.Add(game.Canonical(boxes, next));
            }
            player = next;
        }
        if (boxes != game.Goals) throw new InvalidDataException("Replay ends before the puzzle is solved.");
        return new Replay(moves, positions.AsReadOnly());
    }
}
