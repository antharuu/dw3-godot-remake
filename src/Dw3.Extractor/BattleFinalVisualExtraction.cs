using System.Text.Json;
using System.Text.Json.Nodes;
using Dw3.Data;
using Dw3.Disc;
using Dw3.Formats.Battle;
using Dw3.Formats.Binary;
using Microsoft.Data.Sqlite;

namespace Dw3.Extractor;

/// <summary>Persists final-technique visual tables from the battle overlay to both pack representations.</summary>
internal static class BattleFinalVisualExtraction
{
    private const int BattleMenuFileId = 0x208;

    /// <summary>Decodes once and writes both representations into the current pack transaction.</summary>
    /// <param name="context">Destination pack.</param>
    /// <param name="disc">Open supported disc.</param>
    /// <param name="entries">Disc directory.</param>
    /// <param name="executable">Executable carrying the engine file table.</param>
    internal static void Write(DataPackWriteContext context, IDiscSource disc, IReadOnlyList<DiscFileEntry> entries, PsxExecutable executable)
    {
        var reader = new EngineFileReader(disc, entries, executable);
        BattleFinalVisualTables tables = BattleFinalVisualTableDecoder.Decode(reader.Read(BattleMenuFileId).Bytes);
        WriteDatabase(context, tables);
        WriteJson(context, tables);
    }

    /// <summary>Inserts the decoded mappings into SQLite.</summary>
    /// <param name="context">Destination transaction.</param>
    /// <param name="tables">Decoded mappings.</param>
    private static void WriteDatabase(DataPackWriteContext context, BattleFinalVisualTables tables)
    {
        foreach (BattleFinalEffectVisual row in tables.EffectVisuals)
        {
            Insert(context, "INSERT INTO battle_final_effect_visuals VALUES ($key,$effect,$sound)", row.Effect, row.ScriptEffect, row.ScriptSound, null);
        }

        foreach (BattleFinalElementVisual row in tables.ElementVisuals)
        {
            Insert(context, "INSERT INTO battle_final_element_visuals VALUES ($key,$effect,$sound,$stage)", row.Element, row.ScriptEffect, row.ScriptSound, row.ScriptStage);
        }
    }

    /// <summary>Inserts one mapping using parameterized values.</summary>
    /// <param name="context">Destination transaction.</param>
    /// <param name="sql">Fixed insertion statement.</param>
    /// <param name="key">Effect or element key.</param>
    /// <param name="effect">Effect selector.</param>
    /// <param name="sound">Sound selector.</param>
    /// <param name="stage">Optional stage selector.</param>
    private static void Insert(DataPackWriteContext context, string sql, int key, int effect, int sound, int? stage)
    {
        using SqliteCommand command = context.Database.CreateCommand();
        command.Transaction = context.Transaction;
        command.CommandText = sql;
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$effect", effect);
        command.Parameters.AddWithValue("$sound", sound);
        if (stage.HasValue)
        {
            command.Parameters.AddWithValue("$stage", stage.Value);
        }

        command.ExecuteNonQuery();
    }

    /// <summary>Adds the same decoded mappings to the battle JSON document.</summary>
    /// <param name="context">Destination pack.</param>
    /// <param name="tables">Decoded mappings.</param>
    private static void WriteJson(DataPackWriteContext context, BattleFinalVisualTables tables)
    {
        string path = context.GetImagePath("battle/battle.json");
        JsonNode root = JsonNode.Parse(File.ReadAllText(path)) ?? throw new FormatException("Missing battle JSON root.");
        root["finalVisualTables"] = JsonSerializer.SerializeToNode(new
        {
            effects = tables.EffectVisuals.Select(row => new { key = row.Effect, scriptEffect = row.ScriptEffect, scriptSound = row.ScriptSound }),
            elements = tables.ElementVisuals.Select(row => new { key = row.Element, scriptEffect = row.ScriptEffect, scriptSound = row.ScriptSound, scriptStage = row.ScriptStage }),
        });
        File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }
}
