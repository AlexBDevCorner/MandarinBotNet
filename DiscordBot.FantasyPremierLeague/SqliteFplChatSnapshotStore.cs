using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace DiscordBot.FantasyPremierLeague;

public sealed class SqliteFplChatSnapshotStore(string databasePath)
{
    private readonly string _connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = databasePath,
        Mode = SqliteOpenMode.ReadWriteCreate,
    }.ToString();

    internal T? Read<T>(string kind) where T : class
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT payload FROM fpl_chat_snapshots WHERE kind = $kind;";
        command.Parameters.AddWithValue("$kind", kind);
        return command.ExecuteScalar() is string json ? JsonSerializer.Deserialize<T>(json) : null;
    }

    internal void Write<T>(string kind, T snapshot)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO fpl_chat_snapshots (kind, payload) VALUES ($kind, $payload)
                ON CONFLICT (kind) DO UPDATE SET payload = excluded.payload;
            """;
        command.Parameters.AddWithValue("$kind", kind);
        command.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(snapshot));
        command.ExecuteNonQuery();
    }

    private SqliteConnection OpenConnection()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(databasePath))!);
        var connection = new SqliteConnection(_connectionString);
        try
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS fpl_chat_snapshots (
                    kind TEXT PRIMARY KEY NOT NULL,
                    payload TEXT NOT NULL
                );
                """;
            command.ExecuteNonQuery();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }
}
