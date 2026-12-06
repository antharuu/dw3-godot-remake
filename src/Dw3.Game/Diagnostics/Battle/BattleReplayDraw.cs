namespace Dw3Production.Diagnostics.Battle;

/// <summary>One ordered random value consumed while replaying a battle scenario.</summary>
/// <param name="Order">Zero-based consumption order.</param>
/// <param name="Value">Raw value supplied to the battle rule.</param>
internal readonly record struct BattleReplayDraw(int Order, int Value);
