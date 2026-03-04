using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using CharacterProfileSwitch;

namespace CharacterProfileSwitch.Data;

public class CpsDatabase
{
    private readonly string _connectionString;
    private const int BusyTimeoutMs = 15000;

    public CpsDatabase(string databasePath)
    {
        var dir = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString();
    }

    private static void ConfigureConnectionForConcurrentAccess(SqliteConnection conn)
    {
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA busy_timeout=" + BusyTimeoutMs + "; PRAGMA synchronous=NORMAL;";
            cmd.ExecuteNonQuery();
        }
    }

    public void EnsureCreated()
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        ConfigureConnectionForConcurrentAccess(conn);

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = @"
                CREATE TABLE IF NOT EXISTS settings (key TEXT PRIMARY KEY, value_text TEXT, value_int INTEGER, value_real REAL);
                CREATE TABLE IF NOT EXISTS profiles (id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL, is_enabled INTEGER NOT NULL DEFAULT 0);
            ";
            cmd.ExecuteNonQuery();
        }

        CreateTablesIfNotExist(conn);
    }

    private static long GetOrInsertCharacterId(SqliteConnection conn, SqliteTransaction trans, string characterKey)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = trans;
        cmd.CommandText = "SELECT id FROM characters WHERE character_key = $k";
        cmd.Parameters.AddWithValue("$k", characterKey ?? "");
        var v = cmd.ExecuteScalar();
        if (v is long l) return l;
        if (v is int i) return i;
        using var ins = conn.CreateCommand();
        ins.Transaction = trans;
        ins.CommandText = "INSERT INTO characters (character_key) VALUES ($k); SELECT last_insert_rowid()";
        ins.Parameters.AddWithValue("$k", characterKey ?? "");
        return (long)(ins.ExecuteScalar() ?? 0L);
    }

    private static long GetOrInsertPluginId(SqliteConnection conn, SqliteTransaction trans, string internalName)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = trans;
        cmd.CommandText = "SELECT id FROM plugins WHERE internal_name = $n";
        cmd.Parameters.AddWithValue("$n", internalName ?? "");
        var v = cmd.ExecuteScalar();
        if (v is long l) return l;
        if (v is int i) return i;
        using var ins = conn.CreateCommand();
        ins.Transaction = trans;
        ins.CommandText = "INSERT INTO plugins (internal_name) VALUES ($n); SELECT last_insert_rowid()";
        ins.Parameters.AddWithValue("$n", internalName ?? "");
        return (long)(ins.ExecuteScalar() ?? 0L);
    }

    private static void CreateTablesIfNotExist(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            CREATE TABLE IF NOT EXISTS characters (id INTEGER PRIMARY KEY AUTOINCREMENT, character_key TEXT UNIQUE NOT NULL);
            CREATE TABLE IF NOT EXISTS plugins (id INTEGER PRIMARY KEY AUTOINCREMENT, internal_name TEXT UNIQUE NOT NULL);
            CREATE TABLE IF NOT EXISTS profile_characters (profile_id INTEGER NOT NULL, character_id INTEGER NOT NULL,
                PRIMARY KEY (profile_id, character_id), FOREIGN KEY (profile_id) REFERENCES profiles(id) ON DELETE CASCADE, FOREIGN KEY (character_id) REFERENCES characters(id) ON DELETE CASCADE);
            CREATE TABLE IF NOT EXISTS profile_plugins (profile_id INTEGER NOT NULL, plugin_id INTEGER NOT NULL,
                PRIMARY KEY (profile_id, plugin_id), FOREIGN KEY (profile_id) REFERENCES profiles(id) ON DELETE CASCADE, FOREIGN KEY (plugin_id) REFERENCES plugins(id) ON DELETE CASCADE);
        ";
        cmd.ExecuteNonQuery();
    }

    private static long InsertProfile(SqliteConnection conn, SqliteTransaction trans, CharacterProfile p)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = trans;
        cmd.CommandText = "INSERT INTO profiles (name, is_enabled) VALUES ($n, $e); SELECT last_insert_rowid()";
        cmd.Parameters.AddWithValue("$n", p.Name ?? "");
        cmd.Parameters.AddWithValue("$e", p.IsEnabled ? 1 : 0);
        var id = (long)(cmd.ExecuteScalar() ?? 0L);
        p.Id = id;
        var charKeys = p.CharacterKeys ?? new List<string>();
        foreach (var key in charKeys)
        {
            var cid = GetOrInsertCharacterId(conn, trans, key);
            using var ccmd = conn.CreateCommand();
            ccmd.Transaction = trans;
            ccmd.CommandText = "INSERT OR IGNORE INTO profile_characters (profile_id, character_id) VALUES ($pid, $cid)";
            ccmd.Parameters.AddWithValue("$pid", id);
            ccmd.Parameters.AddWithValue("$cid", cid);
            ccmd.ExecuteNonQuery();
        }
        var pluginNames = p.PluginInternalNames ?? new List<string>();
        foreach (var name in pluginNames)
        {
            var plugId = GetOrInsertPluginId(conn, trans, name);
            using var pcmd = conn.CreateCommand();
            pcmd.Transaction = trans;
            pcmd.CommandText = "INSERT OR IGNORE INTO profile_plugins (profile_id, plugin_id) VALUES ($pid, $plugid)";
            pcmd.Parameters.AddWithValue("$pid", id);
            pcmd.Parameters.AddWithValue("$plugid", plugId);
            pcmd.ExecuteNonQuery();
        }
        return id;
    }

    private static void InsertSeenKey(SqliteConnection conn, SqliteTransaction trans, string key)
    {
        GetOrInsertCharacterId(conn, trans, key);
    }

    private static void SetSettingInt(SqliteConnection conn, SqliteTransaction trans, string key, int value)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = trans;
        cmd.CommandText = "INSERT OR REPLACE INTO settings (key, value_int) VALUES ($k, $v)";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        cmd.ExecuteNonQuery();
    }

    private static void SetSettingReal(SqliteConnection conn, SqliteTransaction trans, string key, float value)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = trans;
        cmd.CommandText = "INSERT OR REPLACE INTO settings (key, value_real) VALUES ($k, $v)";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", (double)value);
        cmd.ExecuteNonQuery();
    }

    public void Reload(Configuration config)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        ConfigureConnectionForConcurrentAccess(conn);

        var dbProfiles = LoadAllProfiles(conn);
        var newList = new List<CharacterProfile>(dbProfiles.Count + config.Profiles.Count);
        foreach (var src in dbProfiles)
        {
            var existing = config.Profiles.Find(p => p.Id == src.Id);
            if (existing != null)
            {
                existing.Name = src.Name;
                existing.IsEnabled = src.IsEnabled;
                existing.CharacterKeys = new List<string>(src.CharacterKeys);
                existing.PluginInternalNames = new List<string>(src.PluginInternalNames);
                newList.Add(existing);
            }
            else
                newList.Add(src);
        }
        foreach (var p in config.Profiles.Where(p => p.Id == 0))
            newList.Add(p);
        config.Profiles.Clear();
        config.Profiles.AddRange(newList);

        config.SeenCharacterKeys = LoadSeenCharacterKeys(conn);
    }

    private Configuration LoadCurrentState()
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        ConfigureConnectionForConcurrentAccess(conn);
        var c = new Configuration
        {
            Profiles = LoadAllProfiles(conn),
            SeenCharacterKeys = LoadSeenCharacterKeys(conn)
        };
        return c;
    }

    private static Configuration Merge(Configuration ours, Configuration current)
    {
        var mergedProfiles = new List<CharacterProfile>();
        
        mergedProfiles.AddRange(ours.Profiles);
        
        foreach (var p in current.Profiles)
        {
            if (!ours.Profiles.Any(x => x.Id == p.Id))
                mergedProfiles.Add(p);
        }

        var mergedSeen = (current.SeenCharacterKeys ?? new List<string>())
            .Union(ours.SeenCharacterKeys ?? new List<string>(), StringComparer.OrdinalIgnoreCase)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new Configuration
        {
            Profiles = mergedProfiles,
            SeenCharacterKeys = mergedSeen
        };
    }

    public void Save(Configuration config)
    {
        var current = LoadCurrentState();
        var merged = Merge(config, current);
        WriteToDb(merged);
    }

    private void WriteToDb(Configuration config)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        ConfigureConnectionForConcurrentAccess(conn);
        using var trans = conn.BeginTransaction();
        try
        {
            var currentIds = new HashSet<long>();
            foreach (var p in config.Profiles)
            {
                if (p.Id == 0)
                {
                    var id = InsertProfile(conn, trans, p);
                    currentIds.Add(id);
                }
                else
                {
                    currentIds.Add(p.Id);
                    UpdateProfile(conn, trans, p);
                }
            }

            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = trans;
                if (currentIds.Count == 0)
                    cmd.CommandText = "DELETE FROM profiles";
                else
                    cmd.CommandText = "DELETE FROM profiles WHERE id NOT IN (" + string.Join(",", currentIds) + ")";
                cmd.ExecuteNonQuery();
            }


            foreach (var key in config.SeenCharacterKeys ?? new List<string>())
            {
                GetOrInsertCharacterId(conn, trans, key);
            }

            trans.Commit();
        }
        catch
        {
            trans.Rollback();
            throw;
        }
    }

    private static void UpdateProfile(SqliteConnection conn, SqliteTransaction trans, CharacterProfile p)
    {
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = trans;
            cmd.CommandText = "UPDATE profiles SET name = $n, is_enabled = $e WHERE id = $id";
            cmd.Parameters.AddWithValue("$n", p.Name ?? "");
            cmd.Parameters.AddWithValue("$e", p.IsEnabled ? 1 : 0);
            cmd.Parameters.AddWithValue("$id", p.Id);
            cmd.ExecuteNonQuery();
        }
        using (var del = conn.CreateCommand())
        {
            del.Transaction = trans;
            del.CommandText = "DELETE FROM profile_characters WHERE profile_id = $id";
            del.Parameters.AddWithValue("$id", p.Id);
            del.ExecuteNonQuery();
        }
        using (var del = conn.CreateCommand())
        {
            del.Transaction = trans;
            del.CommandText = "DELETE FROM profile_plugins WHERE profile_id = $id";
            del.Parameters.AddWithValue("$id", p.Id);
            del.ExecuteNonQuery();
        }
        var charKeys = p.CharacterKeys ?? new List<string>();
        foreach (var key in charKeys)
        {
            var cid = GetOrInsertCharacterId(conn, trans, key);
            using var ccmd = conn.CreateCommand();
            ccmd.Transaction = trans;
            ccmd.CommandText = "INSERT OR IGNORE INTO profile_characters (profile_id, character_id) VALUES ($pid, $cid)";
            ccmd.Parameters.AddWithValue("$pid", p.Id);
            ccmd.Parameters.AddWithValue("$cid", cid);
            ccmd.ExecuteNonQuery();
        }
        var pluginNames = p.PluginInternalNames ?? new List<string>();
        foreach (var name in pluginNames)
        {
            var plugId = GetOrInsertPluginId(conn, trans, name);
            using var pcmd = conn.CreateCommand();
            pcmd.Transaction = trans;
            pcmd.CommandText = "INSERT OR IGNORE INTO profile_plugins (profile_id, plugin_id) VALUES ($pid, $plugid)";
            pcmd.Parameters.AddWithValue("$pid", p.Id);
            pcmd.Parameters.AddWithValue("$plugid", plugId);
            pcmd.ExecuteNonQuery();
        }
    }

    private static List<CharacterProfile> LoadAllProfiles(SqliteConnection conn)
    {
        var list = new List<CharacterProfile>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT id, name, is_enabled FROM profiles ORDER BY id";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new CharacterProfile
                {
                    Id = r.GetInt64(0),
                    Name = r.GetString(1),
                    IsEnabled = r.GetInt32(2) != 0
                });
        }
        foreach (var p in list)
        {
            p.CharacterKeys = new List<string>();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT c.character_key FROM profile_characters pc
                    INNER JOIN characters c ON c.id = pc.character_id
                    WHERE pc.profile_id = $id ORDER BY c.character_key";
                cmd.Parameters.AddWithValue("$id", p.Id);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                    p.CharacterKeys.Add(r.GetString(0));
            }
            p.PluginInternalNames = new List<string>();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT pl.internal_name FROM profile_plugins pp
                    INNER JOIN plugins pl ON pl.id = pp.plugin_id
                    WHERE pp.profile_id = $id ORDER BY pl.internal_name";
                cmd.Parameters.AddWithValue("$id", p.Id);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                    p.PluginInternalNames.Add(r.GetString(0));
            }
        }
        return list;
    }

    private static List<string> LoadSeenCharacterKeys(SqliteConnection conn)
    {
        var list = new List<string>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT character_key FROM characters ORDER BY character_key";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(r.GetString(0));
        return list;
    }

    private static int GetSettingInt(SqliteConnection conn, string key, int defaultValue)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT value_int FROM settings WHERE key = $k";
        cmd.Parameters.AddWithValue("$k", key);
        var v = cmd.ExecuteScalar();
        if (v is long l) return (int)l;
        if (v is int i) return i;
        return defaultValue;
    }

    private static double GetSettingReal(SqliteConnection conn, string key, double defaultValue)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT value_real FROM settings WHERE key = $k";
        cmd.Parameters.AddWithValue("$k", key);
        var v = cmd.ExecuteScalar();
        if (v is double d) return d;
        if (v is long l) return l;
        return defaultValue;
    }

}
