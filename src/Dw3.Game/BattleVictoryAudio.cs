using Dw3Production.Simulation;

namespace Dw3Production;

/// <summary>Routes the victory jingle while preserving the source final-kind exception.</summary>
internal static class BattleVictoryAudio
{
    /// <summary>Plays the jingle except after the final enemy's last phase.</summary>
    /// <param name="flow">Completed battle flow.</param>
    /// <param name="play">Renderer's physical victory-audio entry.</param>
    internal static void Play(BattleFlowController flow, Action play)
    {
        if (flow.State.Kind != 6)
        {
            play();
        }
    }
}
