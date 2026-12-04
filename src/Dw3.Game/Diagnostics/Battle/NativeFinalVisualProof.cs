using Dw3.Data;
using Dw3Production.Conversion;
using Godot;

namespace Dw3Production.Diagnostics.Battle;

/// <summary>Reads final visual tables through the production loader in a native headless probe.</summary>
public partial class NativeFinalVisualProof : Node
{
    /// <inheritdoc/>
    public override void _Ready()
    {
        try
        {
            string root = System.Environment.GetEnvironmentVariable("DW3_FINAL_PROBE_DATA") ?? throw new InvalidOperationException("pack root missing");
            using var loader = new BattleDataPackLoader(new DataPackReader(root));
            FinalVisualMappings mappings = loader.LoadFinalVisualMappings();
            if (mappings.Effects.Count == 0 || mappings.Elements.Count == 0)
            {
                throw new InvalidOperationException("final visual tables are empty");
            }

            GD.Print($"NATIVE_FINAL_VISUAL PASS effects={mappings.Effects.Count} elements={mappings.Elements.Count}");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"NATIVE_FINAL_VISUAL FAIL {error}");
            GetTree().Quit(1);
        }
    }
}
