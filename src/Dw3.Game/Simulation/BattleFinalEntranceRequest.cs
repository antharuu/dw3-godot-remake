namespace Dw3Production.Simulation;

/// <summary>Identifies the actual waiting fighter and slot for a final enemy entrance.</summary>
/// <param name="Presentation">The exact boundary to acknowledge after playback.</param>
/// <param name="IncomingSlot">Slot containing the entering fighter until completion.</param>
/// <param name="IncomingFighter">Fighter instance, distinct even from another fighter with the same id.</param>
public sealed record BattleFinalEntranceRequest(BattleFinalPresentation Presentation, int IncomingSlot, BattleFighter IncomingFighter);
