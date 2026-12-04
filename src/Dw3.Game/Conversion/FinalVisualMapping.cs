namespace Dw3Production.Conversion;

/// <summary>Effect animation and sound selectors from the prepared pack.</summary>
/// <param name="ScriptEffect">Effect selector.</param>
/// <param name="ScriptSound">Sound selector.</param>
/// <param name="ScriptStage">Stage selector, when supplied by an element mapping.</param>
public sealed record FinalVisualMapping(int ScriptEffect, int ScriptSound, int ScriptStage);
