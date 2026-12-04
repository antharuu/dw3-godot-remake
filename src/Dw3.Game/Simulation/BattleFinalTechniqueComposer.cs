using Dw3Production.Conversion;

namespace Dw3Production.Simulation;

/// <summary>Builds a detached copied technique from the pack-provided base and visual tables.</summary>
internal static class BattleFinalTechniqueComposer
{
    /// <summary>Copies eligible effect and element fields without changing the source catalogue.</summary>
    /// <param name="basis">Prepared base technique.</param>
    /// <param name="recorded">Recorded player technique, or null when none was recorded.</param>
    /// <param name="targetId">Identity used by the final action.</param>
    /// <param name="visuals">Pack-provided visual mappings.</param>
    /// <returns>Detached action technique.</returns>
    internal static TechData Compose(TechData basis, TechData? recorded, int targetId, FinalVisualMappings visuals)
    {
        var result = basis.Copy();
        result.Id = targetId;
        if (recorded is null || recorded.Script is 5 or 12)
        {
            return result;
        }

        CopyEffect(result, recorded, visuals);
        CopyElement(result, recorded, visuals);
        return result;
    }

    /// <summary>Applies an eligible effect and its optional visual override.</summary>
    /// <param name="result">Detached result.</param>
    /// <param name="source">Recorded technique.</param>
    /// <param name="visuals">Effect mappings.</param>
    private static void CopyEffect(TechData result, TechData source, FinalVisualMappings visuals)
    {
        if (source.Effect < BattleConst.TechEffectFirst || source.Effect is 9 or 10 or 12)
        {
            return;
        }

        result.Effect = source.Effect;
        result.EffectPower = source.EffectPower;
        result.EffectChance = source.EffectChance;
        if (visuals.Effects.TryGetValue(source.Effect, out var visual))
        {
            result.ScriptEffect = visual.ScriptEffect;
            result.ScriptSound = visual.ScriptSound;
            result.ScriptStage = 0;
        }
    }

    /// <summary>Applies an eligible element and its visual override when no effect takes precedence.</summary>
    /// <param name="result">Detached result.</param>
    /// <param name="source">Recorded technique.</param>
    /// <param name="visuals">Element mappings.</param>
    private static void CopyElement(TechData result, TechData source, FinalVisualMappings visuals)
    {
        if (source.Element < BattleConst.ElementFirst)
        {
            return;
        }

        result.Element = source.Element;
        result.ElementPower = source.ElementPower;
        if (result.Effect >= BattleConst.TechEffectFirst)
        {
            return;
        }

        if (!visuals.Elements.TryGetValue(source.Element, out var visual))
        {
            throw new CacheResourceException("CACHE_INVALID", "final element visual missing");
        }

        result.ScriptEffect = visual.ScriptEffect;
        result.ScriptSound = visual.ScriptSound;
        result.ScriptStage = visual.ScriptStage;
    }
}
