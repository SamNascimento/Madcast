using System.Text.Json;
using Madcast.Core.Chat;
using Microsoft.Data.Sqlite;

namespace Madcast.Server;

/// <summary>
/// Guarda a mesa em um arquivo SQLite. Cada entidade é um documento JSON: fichas de sistemas
/// diferentes têm campos diferentes, e assim um campo novo não exige migração.
/// </summary>
/// <remarks>Não é thread-safe: o <see cref="RoomService"/> só chama dentro do próprio lock.</remarks>
public sealed class RoomStore : IDisposable
{
    private readonly SqliteConnection _connection;

    public RoomStore(string databasePath)
    {
        // Sem pool, o arquivo é liberado assim que a mesa fecha.
        _connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Pooling = false,
        }.ToString());
        _connection.Open();
        Execute("""
            PRAGMA journal_mode = WAL;
            CREATE TABLE IF NOT EXISTS documents (
                kind TEXT NOT NULL, id TEXT NOT NULL, json TEXT NOT NULL, PRIMARY KEY (kind, id));
            CREATE TABLE IF NOT EXISTS messages (
                id INTEGER PRIMARY KEY AUTOINCREMENT, json TEXT NOT NULL);
            """);
    }

    public void Save<T>(string kind, string id, T document) =>
        Execute("""
            INSERT INTO documents (kind, id, json) VALUES ($kind, $id, $json)
            ON CONFLICT (kind, id) DO UPDATE SET json = excluded.json;
            """,
            ("$kind", kind), ("$id", id), ("$json", JsonSerializer.Serialize(document)));

    public void Delete(string kind, string id) =>
        Execute("DELETE FROM documents WHERE kind = $kind AND id = $id;", ("$kind", kind), ("$id", id));

    /// <summary>Lê os documentos na ordem em que foram criados.</summary>
    public IReadOnlyList<T> LoadAll<T>(string kind)
    {
        using var command = CreateCommand(
            "SELECT json FROM documents WHERE kind = $kind ORDER BY rowid;", ("$kind", kind));
        using var reader = command.ExecuteReader();
        var result = new List<T>();
        while (reader.Read())
            result.Add(JsonSerializer.Deserialize<T>(reader.GetString(0))!);
        return result;
    }

    public ChatMessage AddMessage(ChatMessage message)
    {
        using var command = CreateCommand(
            "INSERT INTO messages (json) VALUES ($json) RETURNING id;",
            ("$json", JsonSerializer.Serialize(message)));
        return message with { Id = (long)command.ExecuteScalar()! };
    }

    public IReadOnlyList<ChatMessage> LoadRecentMessages(int count)
    {
        using var command = CreateCommand(
            "SELECT id, json FROM messages ORDER BY id DESC LIMIT $count;", ("$count", count));
        using var reader = command.ExecuteReader();
        var result = new List<ChatMessage>();
        while (reader.Read())
            result.Add(JsonSerializer.Deserialize<ChatMessage>(reader.GetString(1))! with { Id = reader.GetInt64(0) });
        result.Reverse();
        return result;
    }

    public void Dispose() => _connection.Dispose();

    private void Execute(string sql, params (string Name, object Value)[] parameters)
    {
        using var command = CreateCommand(sql, parameters);
        command.ExecuteNonQuery();
    }

    private SqliteCommand CreateCommand(string sql, params (string Name, object Value)[] parameters)
    {
        var command = _connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);
        return command;
    }
}
