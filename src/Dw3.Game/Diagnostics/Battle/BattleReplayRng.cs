using Dw3Production.Simulation;

namespace Dw3Production.Diagnostics.Battle;

/// <summary>Records every battle RNG draw in the order consumed by a deterministic replay.</summary>
internal sealed class BattleReplayRng : IBattleRng
{
    private readonly IBattleRng _inner;
    private readonly List<BattleReplayDraw> _draws = [];

    /// <summary>Initializes a new instance of the <see cref="BattleReplayRng"/> class.</summary>
    /// <param name="inner">Seeded production-compatible source supplying replay values.</param>
    public BattleReplayRng(IBattleRng inner)
    {
        _inner = inner;
    }

    /// <summary>Gets the values already consumed by the replay.</summary>
    public IReadOnlyList<BattleReplayDraw> Draws => _draws;

    /// <summary>Draws and records the next battle random value.</summary>
    /// <returns>The delegated non-negative random value.</returns>
    public int NextValue()
    {
        var value = _inner.NextValue();
        _draws.Add(new BattleReplayDraw(_draws.Count, value));
        return value;
    }
}
