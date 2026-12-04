namespace Dw3Production.Conversion;

/// <summary>Detached effect and element visual mappings for copied techniques.</summary>
/// <param name="Effects">Mappings keyed by effect.</param>
/// <param name="Elements">Mappings keyed by element.</param>
public sealed record FinalVisualMappings(IReadOnlyDictionary<int, FinalVisualMapping> Effects, IReadOnlyDictionary<int, FinalVisualMapping> Elements);
