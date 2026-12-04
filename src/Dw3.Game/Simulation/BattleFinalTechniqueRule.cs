namespace Dw3Production.Simulation;

/// <summary>Qualifies player techniques for recording during the first final-battle phase.</summary>
internal static class BattleFinalTechniqueRule
{
    /// <summary>Returns the eligible table id without mutating battle state.</summary>
    /// <param name="side">Acting side.</param>
    /// <param name="technique">Selected technique.</param>
    /// <returns>The technique id, or zero when it is not eligible.</returns>
    public static int RecordableId(BattleSide side, TechData technique)
    {
        if (side != BattleSide.Player || technique.Id <= 0 || technique.Script is 5 or 12
            || technique.Icon is not (BattleConst.TechPhysical or BattleConst.TechMagic))
        {
            return 0;
        }

        bool eligibleEffect = technique.Effect > 1 && technique.Effect is not (9 or 10 or 12);
        return eligibleEffect || technique.Element >= BattleConst.ElementFirst ? technique.Id : 0;
    }
}
