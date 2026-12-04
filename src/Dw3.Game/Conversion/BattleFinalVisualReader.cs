using System.Collections.ObjectModel;
using Microsoft.Data.Sqlite;

namespace Dw3Production.Conversion;

/// <summary>Reads copied-technique visual tables from the validated pack database.</summary>
internal static class BattleFinalVisualReader
{
    /// <summary>Reads and validates both visual tables into detached dictionaries.</summary>
    /// <param name="connection">Open pack connection.</param>
    /// <returns>Detached mappings.</returns>
    /// <exception cref="CacheResourceException">The tables are absent or malformed.</exception>
    internal static FinalVisualMappings Read(SqliteConnection connection)
    {
        try
        {
            var effects = ReadTable(connection, "SELECT effect, script_effect, script_sound FROM battle_final_effect_visuals", false);
            var elements = ReadTable(connection, "SELECT element, script_effect, script_sound, script_stage FROM battle_final_element_visuals", true);
            return new FinalVisualMappings(effects, elements);
        }
        catch (Exception error) when (error is SqliteException or InvalidCastException or OverflowException or FormatException)
        {
            throw new CacheResourceException("CACHE_INVALID", $"final visual tables invalid: {error.Message}");
        }
    }

    /// <summary>Reads one visual table with bounded unique keys.</summary>
    /// <param name="connection">Open pack connection.</param>
    /// <param name="sql">Fixed table query.</param>
    /// <param name="stage">Whether rows include a stage column.</param>
    /// <returns>Read-only detached dictionary.</returns>
    private static ReadOnlyDictionary<int, FinalVisualMapping> ReadTable(SqliteConnection connection, string sql, bool stage)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        using SqliteDataReader reader = command.ExecuteReader();
        var rows = new Dictionary<int, FinalVisualMapping>();
        while (reader.Read())
        {
            int key = checked((int)reader.GetInt64(0));
            if ((uint)key > byte.MaxValue || !rows.TryAdd(key, new FinalVisualMapping(
                checked((int)reader.GetInt64(1)), checked((int)reader.GetInt64(2)), stage ? checked((int)reader.GetInt64(3)) : 0)))
            {
                throw new FormatException("Invalid or duplicate final visual key.");
            }
        }

        return new ReadOnlyDictionary<int, FinalVisualMapping>(rows);
    }
}
