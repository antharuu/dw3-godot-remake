namespace Dw3Production.Simulation;

/// <summary>Detached Blast inputs used when committing an enemy hit.</summary>
internal sealed class BattleBlastStamp
{
    private readonly BattleBlastConfiguration? _configuration;
    private readonly int[] _accessories;

    /// <summary>Initializes a new instance of the <see cref="BattleBlastStamp"/> class.</summary>
    /// <param name="fighter">Target with optional Blast configuration.</param>
    internal BattleBlastStamp(BattleFighter fighter)
    {
        _configuration = fighter.Blast;
        _accessories = fighter.Blast is null ? [] : [.. fighter.Blast.Accessories];
    }

    /// <summary>Checks identity and accessory contents without trusting a mutable list reference.</summary>
    /// <param name="fighter">Current target.</param>
    /// <returns>Whether Blast inputs remain stable.</returns>
    internal bool Matches(BattleFighter fighter) => ReferenceEquals(_configuration, fighter.Blast)
        && (_configuration is null || _accessories.SequenceEqual(_configuration.Accessories));
}
