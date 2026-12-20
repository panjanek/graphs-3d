namespace Graphs3D.Core.Sokoban;

/// <summary>
/// Optional shortcut for an empty rectangular goal room with two working columns and
/// a single entrance on its right. This deliberately discards alternatives.
/// </summary>
internal sealed record GoalRoom(CellSet Mask, int[] Order, int Aisle)
{
    public static GoalRoom? Detect(SokobanGame game)
    {
        var goals = game.Goals.Indices().Select(i => game.Cells[i]).ToArray();
        int left = goals.Min(p => p.X), right = goals.Max(p => p.X) + 2;
        int top = goals.Min(p => p.Y), bottom = goals.Max(p => p.Y);
        if ((right - left - 1) * (bottom - top + 1) != goals.Length) return null;

        CellSet mask = default;
        for (int x = left; x <= right; x++)
        {
            if (game.Id(new(x, top - 1)) >= 0 || game.Id(new(x, bottom + 1)) >= 0) return null;
            for (int y = top; y <= bottom; y++)
            {
                int id = game.Id(new(x, y));
                if (id < 0) return null;
                mask = mask.Add(id);
            }
        }

        int door = -1;
        for (int y = top; y <= bottom; y++)
        {
            if (game.Id(new(left - 1, y)) >= 0) return null;
            if (game.Id(new(right + 1, y)) < 0) continue;
            if (door >= 0) return null;
            door = y;
        }
        if (door <= top || door >= bottom || !game.Initial.Boxes.Intersect(mask).IsEmpty) return null;

        var order = game.Goals.Indices().OrderBy(i => game.Cells[i].X)
            .ThenByDescending(i => Math.Abs(game.Cells[i].Y - door))
            .ThenByDescending(i => game.Cells[i].Y).ToArray();
        return new(mask, order, right - 1);
    }

    // Fill the deepest column first, far rows before near rows. Once a crate
    // enters, take it down the aisle to its row before pushing it left.
    public (CellSet Movable, char? Forced) Restrict(SokobanGame game, CellSet boxes)
    {
        var inside = boxes.Intersect(Mask);
        int count = inside.Count;
        if (count == 0) return (boxes, null);
        for (int i = 0; i < count - 1; i++)
            boxes = boxes.Remove(Order[i]);

        int goal = Order[count - 1];
        if (boxes.Contains(goal)) return (boxes.Remove(goal), null);
        var moving = boxes.Intersect(Mask);
        var crate = game.Cells[moving.First];
        int row = game.Cells[goal].Y;
        char direction = crate.X > Aisle || crate.Y == row ? 'L' : row < crate.Y ? 'U' : 'D';
        return (moving, direction);
    }
}
