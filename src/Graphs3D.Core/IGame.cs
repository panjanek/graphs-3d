namespace Graphs3D.Core;

/// <summary>State equality must include everything that affects legal play, including whose turn it is.</summary>
public interface IGame<TState, TMove> where TState : notnull
{
    TState Initial { get; }
    bool IsTerminal(TState state);
    IEnumerable<Transition<TState, TMove>> Successors(TState state);
}

public readonly record struct Transition<TState, TMove>(TMove Move, TState Target);
