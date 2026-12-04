using Microsoft.Data.Sqlite;

namespace Dw3.Data.Battle;

/// <summary>Defines the copied-technique visual mapping tables in the local pack.</summary>
public static class FinalVisualSchema
{
    /// <summary>Creates both mapping tables.</summary>
    /// <param name="connection">Open database connection.</param>
    public static void Create(SqliteConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE battle_final_effect_visuals (effect INTEGER PRIMARY KEY NOT NULL, script_effect INTEGER NOT NULL, script_sound INTEGER NOT NULL);
            CREATE TABLE battle_final_element_visuals (element INTEGER PRIMARY KEY NOT NULL, script_effect INTEGER NOT NULL, script_sound INTEGER NOT NULL, script_stage INTEGER NOT NULL);
            """;
        command.ExecuteNonQuery();
    }
}
