using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace SanctuaryServer.Data;

public class Database
{
    private readonly string _dbPath;

    public Database()
    {
        var appData = Path.Combine(AppContext.BaseDirectory, "Data");
        Directory.CreateDirectory(appData);
        _dbPath = Path.Combine(appData, "sanctuary.db");
        Initialize();
    }

    private SqliteConnection Open()
    {
        var conn = new SqliteConnection($"Data Source={_dbPath}");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode = WAL; PRAGMA foreign_keys = ON;";
        cmd.ExecuteNonQuery();
        return conn;
    }

    private void Initialize()
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS server_settings (
                key        TEXT PRIMARY KEY,
                value      TEXT NOT NULL,
                updated_at TEXT DEFAULT (datetime('now'))
            );

            CREATE TABLE IF NOT EXISTS character_cards (
                id          TEXT PRIMARY KEY,
                name        TEXT NOT NULL,
                tagline     TEXT,
                description TEXT,
                personality TEXT,
                scenario    TEXT,
                first_msg   TEXT,
                avatar_path TEXT,
                updated_at  TEXT DEFAULT (datetime('now'))
            );

            CREATE TABLE IF NOT EXISTS conversations (
                id           TEXT PRIMARY KEY,
                card_id      TEXT NOT NULL,
                title        TEXT NOT NULL,
                created_at   TEXT DEFAULT (datetime('now')),
                updated_at   TEXT DEFAULT (datetime('now')),
                FOREIGN KEY(card_id) REFERENCES character_cards(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS messages (
                id              INTEGER PRIMARY KEY AUTOINCREMENT,
                conversation_id TEXT NOT NULL,
                role            TEXT NOT NULL,
                content         TEXT NOT NULL,
                msg_uuid        TEXT,
                created_at      TEXT DEFAULT (datetime('now')),
                FOREIGN KEY(conversation_id) REFERENCES conversations(id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS idx_messages_conv ON messages(conversation_id);
            CREATE INDEX IF NOT EXISTS idx_messages_uuid ON messages(msg_uuid);

            CREATE TABLE IF NOT EXISTS memories (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                card_id     TEXT NOT NULL,
                fact        TEXT NOT NULL,
                category    TEXT DEFAULT 'general',
                created_at  TEXT DEFAULT (datetime('now'))
            );
            """;
        cmd.ExecuteNonQuery();
    }

    public Task<string?> GetSetting(string key, string? defaultValue = null) => Task.Run(() =>
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT value FROM server_settings WHERE key = $k";
        cmd.Parameters.AddWithValue("$k", key);
        var obj = cmd.ExecuteScalar();
        return obj != null && obj != DBNull.Value ? obj.ToString() : defaultValue;
    });

    public Task SetSetting(string key, string value) => Task.Run(() =>
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO server_settings (key, value, updated_at) VALUES ($k, $v, datetime('now'))
            ON CONFLICT(key) DO UPDATE SET value = $v, updated_at = datetime('now');
            """;
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        cmd.ExecuteNonQuery();
    });

    public Task AddMessage(string conversationId, string role, string content, string? uuid = null) => Task.Run(() =>
    {
        using var conn = Open();

        if (!string.IsNullOrEmpty(uuid))
        {
            using var checkUuid = conn.CreateCommand();
            checkUuid.CommandText = "SELECT COUNT(*) FROM messages WHERE msg_uuid = $u";
            checkUuid.Parameters.AddWithValue("$u", uuid);
            if (Convert.ToInt32(checkUuid.ExecuteScalar()) > 0) return;
        }

        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO messages (conversation_id, role, content, msg_uuid) VALUES ($c, $r, $cnt, $u);
            UPDATE conversations SET updated_at = datetime('now') WHERE id = $c;
            """;
        cmd.Parameters.AddWithValue("$c", conversationId);
        cmd.Parameters.AddWithValue("$r", role);
        cmd.Parameters.AddWithValue("$cnt", content);
        cmd.Parameters.AddWithValue("$u", (object?)uuid ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    });
}
