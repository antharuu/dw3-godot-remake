using Dw3Production.Presentation;
using Dw3Production.Simulation;

namespace Dw3Production.Diagnostics.Battle;

/// <summary>Supplies and records deterministic command-camera random draws for a replay scenario.</summary>
internal sealed class BattleReplayShotCameraRng : IShotCameraRng
{
    private readonly BattleReplayRng _inner;

    /// <summary>Initializes a new instance of the <see cref="BattleReplayShotCameraRng"/> class.</summary>
    /// <param name="seed">Deterministic seed used only by the command camera.</param>
    public BattleReplayShotCameraRng(int seed)
    {
        _inner = new BattleReplayRng(new LinearCongruentialRng(unchecked((uint)seed)));
    }

    /// <summary>Gets the ordered command-camera random draws consumed by the replay.</summary>
    public IReadOnlyList<BattleReplayDraw> Draws => _inner.Draws;

    /// <summary>Draws and records the next command-camera roll.</summary>
    /// <returns>The seeded signed roll.</returns>
    public int NextRoll() => _inner.NextValue();
}
