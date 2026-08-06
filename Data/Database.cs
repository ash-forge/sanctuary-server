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
        var appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SanctuaryServer");
        Directory.CreateDirectory(appData);
        _dbPath = Path.Combine(appData, "sanctuary.db");

        // Migrate legacy db from bin directory if present and new persistent db does not exist yet
        var legacyDbPath = Path.Combine(AppContext.BaseDirectory, "Data", "sanctuary.db");
        if (!File.Exists(_dbPath) && File.Exists(legacyDbPath))
        {
            try { File.Copy(legacyDbPath, _dbPath); } catch { }
        }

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

            CREATE TABLE IF NOT EXISTS lorebooks (
                id          TEXT PRIMARY KEY,
                card_id     TEXT NOT NULL,
                keywords    TEXT NOT NULL,
                content     TEXT NOT NULL,
                enabled     INTEGER DEFAULT 1
            );

            CREATE TABLE IF NOT EXISTS user_profiles (
                id              TEXT PRIMARY KEY,
                user_name       TEXT NOT NULL,
                user_nickname   TEXT,
                gender          TEXT,
                birthday        TEXT,
                occupation      TEXT,
                city            TEXT,
                hobbies         TEXT,
                favorite_foods  TEXT,
                love_language   TEXT,
                comfort_style   TEXT,
                stress_triggers TEXT,
                custom_notes    TEXT,
                updated_at      TEXT DEFAULT (datetime('now'))
            );

            CREATE TABLE IF NOT EXISTS partner_diaries (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                card_id     TEXT NOT NULL,
                entry_date  TEXT NOT NULL,
                mood        TEXT NOT NULL,
                content     TEXT NOT NULL,
                created_at  TEXT DEFAULT (datetime('now'))
            );

            CREATE TABLE IF NOT EXISTS love_notes (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                card_id     TEXT NOT NULL,
                note_text   TEXT NOT NULL,
                is_read     INTEGER DEFAULT 0,
                created_at  TEXT DEFAULT (datetime('now'))
            );

            CREATE TABLE IF NOT EXISTS gallery_items (
                id          TEXT PRIMARY KEY,
                card_id     TEXT NOT NULL,
                image_url   TEXT NOT NULL,
                prompt      TEXT,
                caption     TEXT,
                is_favorite INTEGER DEFAULT 0,
                created_at  TEXT DEFAULT (datetime('now'))
            );

            CREATE TABLE IF NOT EXISTS calendar_events (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                card_id     TEXT NOT NULL,
                event_title TEXT NOT NULL,
                event_date  TEXT NOT NULL,
                category    TEXT DEFAULT 'DateNight',
                description TEXT,
                created_at  TEXT DEFAULT (datetime('now'))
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

            CREATE TABLE IF NOT EXISTS group_chats (
                id         TEXT PRIMARY KEY,
                title      TEXT NOT NULL,
                created_at TEXT DEFAULT (datetime('now'))
            );

            CREATE TABLE IF NOT EXISTS group_members (
                group_id   TEXT NOT NULL,
                card_id    TEXT NOT NULL,
                PRIMARY KEY (group_id, card_id)
            );

            CREATE TABLE IF NOT EXISTS group_messages (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                group_id    TEXT NOT NULL,
                sender_id   TEXT NOT NULL,
                sender_name TEXT NOT NULL,
                content     TEXT NOT NULL,
                created_at  TEXT DEFAULT (datetime('now'))
            );

            INSERT INTO character_cards (id, name, tagline, description, personality, scenario, first_msg)
            VALUES ('default_card', 'Riley Jensen', 'Devoted Virtual Partner', 'A warm, intelligent, deeply loyal virtual partner.', 'Affectionate, witty, caring, devoted', 'Private roleplay', 'Hey babe! So glad you are here.')
            ON CONFLICT(id) DO NOTHING;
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
            INSERT INTO conversations (id, card_id, title) VALUES ($c, 'default_card', 'Private Session') ON CONFLICT(id) DO NOTHING;
            INSERT INTO messages (conversation_id, role, content, msg_uuid) VALUES ($c, $r, $cnt, $u);
            UPDATE conversations SET updated_at = datetime('now') WHERE id = $c;
            """;
        cmd.Parameters.AddWithValue("$c", conversationId);
        cmd.Parameters.AddWithValue("$r", role);
        cmd.Parameters.AddWithValue("$cnt", content);
        cmd.Parameters.AddWithValue("$u", (object?)uuid ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    });

    public Task<List<Models.CharacterCard>> GetCards() => Task.Run(() =>
    {
        var list = new List<Models.CharacterCard>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, name, tagline, description, personality, scenario, first_msg, avatar_path FROM character_cards ORDER BY updated_at DESC";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new Models.CharacterCard
            {
                Id = r.GetString(0),
                Name = r.GetString(1),
                Tagline = r.IsDBNull(2) ? "" : r.GetString(2),
                Description = r.IsDBNull(3) ? "" : r.GetString(3),
                Personality = r.IsDBNull(4) ? "" : r.GetString(4),
                Scenario = r.IsDBNull(5) ? "" : r.GetString(5),
                FirstMsg = r.IsDBNull(6) ? "" : r.GetString(6),
                AvatarPath = r.IsDBNull(7) ? "" : r.GetString(7)
            });
        }
        return list;
    });

    public Task<Models.CharacterCard?> GetCard(string id) => Task.Run(() =>
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, name, tagline, description, personality, scenario, first_msg, avatar_path FROM character_cards WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        using var r = cmd.ExecuteReader();
        if (r.Read())
        {
            return new Models.CharacterCard
            {
                Id = r.GetString(0),
                Name = r.GetString(1),
                Tagline = r.IsDBNull(2) ? "" : r.GetString(2),
                Description = r.IsDBNull(3) ? "" : r.GetString(3),
                Personality = r.IsDBNull(4) ? "" : r.GetString(4),
                Scenario = r.IsDBNull(5) ? "" : r.GetString(5),
                FirstMsg = r.IsDBNull(6) ? "" : r.GetString(6),
                AvatarPath = r.IsDBNull(7) ? "" : r.GetString(7)
            };
        }
        return (Models.CharacterCard?)null;
    });

    public Task SaveCard(Models.CharacterCard c) => Task.Run(() =>
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO character_cards (id, name, tagline, description, personality, scenario, first_msg, avatar_path, updated_at)
            VALUES ($id, $n, $t, $d, $p, $s, $f, $a, datetime('now'))
            ON CONFLICT(id) DO UPDATE SET
                name = $n, tagline = $t, description = $d, personality = $p, scenario = $s, first_msg = $f, avatar_path = $a, updated_at = datetime('now');
            """;
        cmd.Parameters.AddWithValue("$id", c.Id);
        cmd.Parameters.AddWithValue("$n", c.Name);
        cmd.Parameters.AddWithValue("$t", c.Tagline);
        cmd.Parameters.AddWithValue("$d", c.Description);
        cmd.Parameters.AddWithValue("$p", c.Personality);
        cmd.Parameters.AddWithValue("$s", c.Scenario);
        cmd.Parameters.AddWithValue("$f", c.FirstMsg);
        cmd.Parameters.AddWithValue("$a", c.AvatarPath);
        cmd.ExecuteNonQuery();
    });

    public Task<List<object>> GetMessages(string conversationId, int limit = 50) => Task.Run(() =>
    {
        var list = new List<object>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, role, content, created_at FROM messages WHERE conversation_id = $c ORDER BY id ASC LIMIT $l";
        cmd.Parameters.AddWithValue("$c", conversationId);
        cmd.Parameters.AddWithValue("$l", limit);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new
            {
                id = r.GetInt32(0),
                role = r.GetString(1),
                content = r.GetString(2),
                created_at = r.GetString(3)
            });
        }
        return list;
    });

    public Task<List<AI.LorebookEntry>> GetLorebooks(string cardId) => Task.Run(() =>
    {
        var list = new List<AI.LorebookEntry>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, card_id, keywords, content, enabled FROM lorebooks WHERE card_id = $cardId OR card_id = '' OR card_id = '*';";
        cmd.Parameters.AddWithValue("$cardId", cardId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var kws = r.GetString(2).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            list.Add(new AI.LorebookEntry
            {
                Id = r.GetString(0),
                CardId = r.GetString(1),
                Keywords = new List<string>(kws),
                Content = r.GetString(3),
                Enabled = r.GetInt32(4) == 1
            });
        }
        return list;
    });

    public Task SaveLorebook(AI.LorebookEntry entry) => Task.Run(() =>
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO lorebooks (id, card_id, keywords, content, enabled)
            VALUES ($id, $cardId, $keywords, $content, $enabled)
            ON CONFLICT(id) DO UPDATE SET
                keywords = excluded.keywords,
                content = excluded.content,
                enabled = excluded.enabled;
            """;
        cmd.Parameters.AddWithValue("$id", entry.Id);
        cmd.Parameters.AddWithValue("$cardId", entry.CardId);
        cmd.Parameters.AddWithValue("$keywords", string.Join(',', entry.Keywords));
        cmd.Parameters.AddWithValue("$content", entry.Content);
        cmd.Parameters.AddWithValue("$enabled", entry.Enabled ? 1 : 0);
        cmd.ExecuteNonQuery();
    });

    public Task<Models.UserProfile> GetUserProfile(string id = "default_user") => Task.Run(() =>
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, user_name, user_nickname, gender, birthday, occupation, city, hobbies, favorite_foods, love_language, comfort_style, stress_triggers, custom_notes FROM user_profiles WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        using var r = cmd.ExecuteReader();
        if (r.Read())
        {
            return new Models.UserProfile
            {
                Id = r.GetString(0),
                UserName = r.GetString(1),
                UserNickname = r.IsDBNull(2) ? "" : r.GetString(2),
                Gender = r.IsDBNull(3) ? "" : r.GetString(3),
                Birthday = r.IsDBNull(4) ? "" : r.GetString(4),
                Occupation = r.IsDBNull(5) ? "" : r.GetString(5),
                City = r.IsDBNull(6) ? "" : r.GetString(6),
                Hobbies = r.IsDBNull(7) ? "" : r.GetString(7),
                FavoriteFoods = r.IsDBNull(8) ? "" : r.GetString(8),
                LoveLanguage = r.IsDBNull(9) ? "" : r.GetString(9),
                ComfortStyle = r.IsDBNull(10) ? "" : r.GetString(10),
                StressTriggers = r.IsDBNull(11) ? "" : r.GetString(11),
                CustomNotes = r.IsDBNull(12) ? "" : r.GetString(12)
            };
        }
        return new Models.UserProfile();
    });

    public Task SaveUserProfile(Models.UserProfile p) => Task.Run(() =>
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO user_profiles (id, user_name, user_nickname, gender, birthday, occupation, city, hobbies, favorite_foods, love_language, comfort_style, stress_triggers, custom_notes)
            VALUES ($id, $u, $n, $g, $b, $o, $c, $h, $f, $l, $cs, $st, $cn)
            ON CONFLICT(id) DO UPDATE SET
                user_name = excluded.user_name,
                user_nickname = excluded.user_nickname,
                gender = excluded.gender,
                birthday = excluded.birthday,
                occupation = excluded.occupation,
                city = excluded.city,
                hobbies = excluded.hobbies,
                favorite_foods = excluded.favorite_foods,
                love_language = excluded.love_language,
                comfort_style = excluded.comfort_style,
                stress_triggers = excluded.stress_triggers,
                custom_notes = excluded.custom_notes;
            """;
        cmd.Parameters.AddWithValue("$id", p.Id);
        cmd.Parameters.AddWithValue("$u", p.UserName);
        cmd.Parameters.AddWithValue("$n", p.UserNickname ?? "");
        cmd.Parameters.AddWithValue("$g", p.Gender ?? "");
        cmd.Parameters.AddWithValue("$b", p.Birthday ?? "");
        cmd.Parameters.AddWithValue("$o", p.Occupation ?? "");
        cmd.Parameters.AddWithValue("$c", p.City ?? "");
        cmd.Parameters.AddWithValue("$h", p.Hobbies ?? "");
        cmd.Parameters.AddWithValue("$f", p.FavoriteFoods ?? "");
        cmd.Parameters.AddWithValue("$l", p.LoveLanguage ?? "");
        cmd.Parameters.AddWithValue("$cs", p.ComfortStyle ?? "");
        cmd.Parameters.AddWithValue("$st", p.StressTriggers ?? "");
        cmd.Parameters.AddWithValue("$cn", p.CustomNotes ?? "");
        cmd.ExecuteNonQuery();
    });

    public Task<List<Models.PartnerDiaryEntry>> GetDiaryEntries(string cardId) => Task.Run(() =>
    {
        var list = new List<Models.PartnerDiaryEntry>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, card_id, entry_date, mood, content, created_at FROM partner_diaries WHERE card_id = $cardId ORDER BY id DESC LIMIT 20;";
        cmd.Parameters.AddWithValue("$cardId", cardId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new Models.PartnerDiaryEntry
            {
                Id = r.GetInt32(0),
                CardId = r.GetString(1),
                EntryDate = r.GetString(2),
                Mood = r.GetString(3),
                Content = r.GetString(4)
            });
        }
        return list;
    });

    public Task SaveDiaryEntry(Models.PartnerDiaryEntry d) => Task.Run(() =>
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO partner_diaries (card_id, entry_date, mood, content)
            VALUES ($cardId, $entryDate, $mood, $content);
            """;
        cmd.Parameters.AddWithValue("$cardId", d.CardId);
        cmd.Parameters.AddWithValue("$entryDate", d.EntryDate ?? DateTime.Now.ToString("yyyy-MM-dd"));
        cmd.Parameters.AddWithValue("$mood", d.Mood ?? "Thoughtful");
        cmd.Parameters.AddWithValue("$content", d.Content);
        cmd.ExecuteNonQuery();
    });

    public Task<List<Models.LoveNoteItem>> GetLoveNotes(string cardId) => Task.Run(() =>
    {
        var list = new List<Models.LoveNoteItem>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, card_id, note_text, is_read FROM love_notes WHERE card_id = $cardId ORDER BY id DESC LIMIT 20;";
        cmd.Parameters.AddWithValue("$cardId", cardId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new Models.LoveNoteItem
            {
                Id = r.GetInt32(0),
                CardId = r.GetString(1),
                NoteText = r.GetString(2),
                IsRead = r.GetInt32(3) == 1
            });
        }
        return list;
    });

    public Task SaveLoveNote(Models.LoveNoteItem n) => Task.Run(() =>
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO love_notes (card_id, note_text, is_read) VALUES ($cardId, $noteText, $isRead);";
        cmd.Parameters.AddWithValue("$cardId", n.CardId);
        cmd.Parameters.AddWithValue("$noteText", n.NoteText);
        cmd.Parameters.AddWithValue("$isRead", n.IsRead ? 1 : 0);
        cmd.ExecuteNonQuery();
    });

    public Task<List<Models.GalleryItem>> GetGalleryItems(string cardId) => Task.Run(() =>
    {
        var list = new List<Models.GalleryItem>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, card_id, image_url, prompt, caption, is_favorite FROM gallery_items WHERE card_id = $cardId ORDER BY created_at DESC;";
        cmd.Parameters.AddWithValue("$cardId", cardId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new Models.GalleryItem
            {
                Id = r.GetString(0),
                CardId = r.GetString(1),
                ImageUrl = r.GetString(2),
                Prompt = r.IsDBNull(3) ? "" : r.GetString(3),
                Caption = r.IsDBNull(4) ? "" : r.GetString(4),
                IsFavorite = r.GetInt32(5) == 1
            });
        }
        return list;
    });

    public Task SaveGalleryItem(Models.GalleryItem g) => Task.Run(() =>
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO gallery_items (id, card_id, image_url, prompt, caption, is_favorite)
            VALUES ($id, $cardId, $url, $prompt, $caption, $fav)
            ON CONFLICT(id) DO UPDATE SET
                caption = excluded.caption,
                is_favorite = excluded.is_favorite;
            """;
        cmd.Parameters.AddWithValue("$id", g.Id);
        cmd.Parameters.AddWithValue("$cardId", g.CardId);
        cmd.Parameters.AddWithValue("$url", g.ImageUrl);
        cmd.Parameters.AddWithValue("$prompt", g.Prompt ?? "");
        cmd.Parameters.AddWithValue("$caption", g.Caption ?? "");
        cmd.Parameters.AddWithValue("$fav", g.IsFavorite ? 1 : 0);
        cmd.ExecuteNonQuery();
    });

    public Task<List<Models.CalendarEventItem>> GetCalendarEvents(string cardId) => Task.Run(() =>
    {
        var list = new List<Models.CalendarEventItem>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, card_id, event_title, event_date, category, description FROM calendar_events WHERE card_id = $cardId ORDER BY event_date ASC;";
        cmd.Parameters.AddWithValue("$cardId", cardId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new Models.CalendarEventItem
            {
                Id = r.GetInt32(0),
                CardId = r.GetString(1),
                EventTitle = r.GetString(2),
                EventDate = r.GetString(3),
                Category = r.IsDBNull(4) ? "DateNight" : r.GetString(4),
                Description = r.IsDBNull(5) ? "" : r.GetString(5)
            });
        }
        return list;
    });

    public Task SaveCalendarEvent(Models.CalendarEventItem c) => Task.Run(() =>
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO calendar_events (card_id, event_title, event_date, category, description)
            VALUES ($cardId, $t, $d, $cat, $desc);
            """;
        cmd.Parameters.AddWithValue("$cardId", c.CardId);
        cmd.Parameters.AddWithValue("$t", c.EventTitle);
        cmd.Parameters.AddWithValue("$d", c.EventDate);
        cmd.Parameters.AddWithValue("$cat", c.Category ?? "DateNight");
        cmd.Parameters.AddWithValue("$desc", c.Description ?? "");
        cmd.ExecuteNonQuery();
    });

    public Task AddMemory(string cardId, string fact, string category = "general") => Task.Run(() =>
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO memories (card_id, fact, category) VALUES ($cardId, $fact, $cat);";
        cmd.Parameters.AddWithValue("$cardId", cardId);
        cmd.Parameters.AddWithValue("$fact", fact);
        cmd.Parameters.AddWithValue("$cat", category);
        cmd.ExecuteNonQuery();
    });

    public Task<List<string>> GetMemories(string cardId) => Task.Run(() =>
    {
        var list = new List<string>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT fact FROM memories WHERE card_id = $cardId ORDER BY id DESC LIMIT 20;";
        cmd.Parameters.AddWithValue("$cardId", cardId);
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(r.GetString(0));
        return list;
    });

    public Task CreateGroupChat(string groupId, string title, List<string> cardIds) => Task.Run(() =>
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO group_chats (id, title) VALUES ($g, $t) ON CONFLICT(id) DO NOTHING;";
        cmd.Parameters.AddWithValue("$g", groupId);
        cmd.Parameters.AddWithValue("$t", title);
        cmd.ExecuteNonQuery();

        foreach (var cid in cardIds)
        {
            using var mcmd = conn.CreateCommand();
            mcmd.CommandText = "INSERT INTO group_members (group_id, card_id) VALUES ($g, $c) ON CONFLICT(group_id, card_id) DO NOTHING;";
            mcmd.Parameters.AddWithValue("$g", groupId);
            mcmd.Parameters.AddWithValue("$c", cid);
            mcmd.ExecuteNonQuery();
        }
    });

    public Task<List<string>> GetGroupMembers(string groupId) => Task.Run(() =>
    {
        var list = new List<string>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT card_id FROM group_members WHERE group_id = $g;";
        cmd.Parameters.AddWithValue("$g", groupId);
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(r.GetString(0));
        return list;
    });

    public Task AddGroupMessage(string groupId, string senderId, string senderName, string content) => Task.Run(() =>
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO group_messages (group_id, sender_id, sender_name, content) VALUES ($g, $s, $n, $c);";
        cmd.Parameters.AddWithValue("$g", groupId);
        cmd.Parameters.AddWithValue("$s", senderId);
        cmd.Parameters.AddWithValue("$n", senderName);
        cmd.Parameters.AddWithValue("$c", content);
        cmd.ExecuteNonQuery();
    });

    public Task<List<object>> GetGroupMessages(string groupId) => Task.Run(() =>
    {
        var list = new List<object>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT sender_id, sender_name, content, created_at FROM group_messages WHERE group_id = $g ORDER BY id ASC;";
        cmd.Parameters.AddWithValue("$g", groupId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new
            {
                senderId = r.GetString(0),
                senderName = r.GetString(1),
                content = r.GetString(2),
                createdAt = r.GetString(3)
            });
        }
        return list;
    });
}
