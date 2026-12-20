namespace Graphs3D.Core.Sokoban;

/// <summary>State before an action and the fraction already travelled. A push moves the crate at To.</summary>
public readonly record struct ReplaySample(int Action, int Push, int From, int To, bool Pushing, float Fraction)
{
    public float EdgeFraction => Pushing ? Fraction : 0;
}

/// <summary>One random-access clock for player, crates and graph marker.</summary>
public sealed class ReplayClock
{
    private readonly double[] times;
    private readonly ReplaySample[] actions;

    public ReplayClock(SokobanGame game, Replay replay, double start, double end, double walkWeight, double pushWeight)
    {
        if (!(end > start && walkWeight > 0 && pushWeight > 0))
            throw new ArgumentException("Expected a positive replay interval and positive action weights.");
        double total = replay.Walks * walkWeight + replay.Pushes * pushWeight;
        times = new double[replay.Moves.Length + 1];
        actions = new ReplaySample[times.Length];
        int player = game.Player, pushes = 0;
        for (int i = 0; i < replay.Moves.Length; i++)
        {
            char move = replay.Moves[i];
            int next = game.Neighbor(player, Direction.All.IndexOf(char.ToUpperInvariant(move)));
            bool pushing = char.IsUpper(move);
            times[i] = start + (end - start) * ((i - pushes) * walkWeight + pushes * pushWeight) / total;
            actions[i] = new(i, pushes, player, next, pushing, 0);
            player = next;
            if (pushing) pushes++;
        }
        times[^1] = end;
        actions[^1] = new(replay.Moves.Length, pushes, player, player, false, 0);
    }

    /// <summary>For each arrival, the time its incoming push starts. The root exists at zero.</summary>
    public double[] PushStarts()
    {
        var starts = new double[actions[^1].Push + 1];
        for (int i = 0; i < actions.Length; i++)
            if (actions[i].Pushing) starts[actions[i].Push + 1] = times[i];
        return starts;
    }

    public ReplaySample At(double time)
    {
        // Treat round-off at a frame-aligned arrival as the start of the next action.
        int i = Array.BinarySearch(times, time + 1e-10);
        if (i < 0) i = ~i - 1;
        if (i < 0) return actions[0] with { To = actions[0].From, Pushing = false };
        if (i == times.Length - 1) return actions[i];
        double u = Math.Clamp((time - times[i]) / (times[i + 1] - times[i]), 0, 1);
        if (actions[i].Pushing) u = u * u * (3 - 2 * u);
        return actions[i] with { Fraction = (float)u };
    }
}
