using Godot;

namespace Dw3Production.Presentation;

/// <summary>Shows a persistent fail-stop notice without ending or mutating the battle.</summary>
internal static class BattleFailureBanner
{
    /// <summary>Creates the notice once when a final action boundary has failed.</summary>
    /// <param name="host">Host owning the current battle session.</param>
    /// <param name="failure">Retained simulation exception, or null when no failure exists.</param>
    internal static void Present(Node host, Exception? failure)
    {
        if (failure is null || host.GetNodeOrNull<CanvasLayer>("BattleFailureBanner") is not null)
        {
            return;
        }

        var layer = new CanvasLayer { Name = "BattleFailureBanner", Layer = 100 };
        var backdrop = new ColorRect
        {
            Name = "Backdrop",
            Color = new Color(0.08f, 0.02f, 0.02f, 0.94f),
            Position = new Vector2(16, 16),
            Size = new Vector2(600, 80),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        var label = new Label
        {
            Name = "Message",
            Text = "Erreur de combat : partie suspendue.\nLa session reste ouverte ; ne relancez pas cette action.",
            Position = new Vector2(28, 24),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        layer.AddChild(backdrop);
        layer.AddChild(label);
        host.AddChild(layer);
    }

    /// <summary>Removes the notice when its battle is explicitly torn down.</summary>
    /// <param name="host">Host that owns the notice.</param>
    internal static void Clear(Node host)
    {
        host.GetNodeOrNull<CanvasLayer>("BattleFailureBanner")?.QueueFree();
    }
}
