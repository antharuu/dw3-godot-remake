namespace Dw3Production.Simulation;

/// <summary>Presentation boundaries that must be acknowledged by the final encounter host.</summary>
public enum BattleFinalPresentation
{
    /// <summary>No special presentation is pending.</summary>
    None,

    /// <summary>The first enemy's special knockout message is open.</summary>
    KnockoutMessage,

    /// <summary>The second enemy entrance is playing.</summary>
    SecondEntrance,

    /// <summary>The special enemy technique announcement is open.</summary>
    OneHpAnnouncement,

    /// <summary>The special technique script is playing.</summary>
    OneHpScript,

    /// <summary>The special damage message is open.</summary>
    OneHpDamage,

    /// <summary>The final enemy entrance is playing.</summary>
    LastEntrance,

    /// <summary>The copied technique's name announcement is open.</summary>
    CopyAnnouncement,

    /// <summary>The final enemy's restoration attack announcement is open.</summary>
    RestorationAnnouncement,
}
