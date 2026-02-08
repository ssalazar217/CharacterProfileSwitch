using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Dalamud.Plugin;
using CharacterProfileSwitch;

namespace CharacterProfileSwitch.Data;

/// <summary>
/// Persistencia en SQLite para perfiles, personajes, plugins y ajustes de ventanas.
/// Usa una ruta compartida fija (AppData\XIVLauncher\pluginData\CharacterProfileSwitch\cps.db) para que
/// todas las instancias de FFXIV/Dalamud (ej. 3 ventanas de juego = 3 CPS activos) lean/escriban la misma base.
/// Configurado para uso simultáneo entre procesos: WAL + busy_timeout.
/// </summary>
public class CpsDatabase
{
    private readonly string _connectionString;
    private const int CurrentSchemaVersion = 1;
    /// <summary>Milisegundos que SQLite espera si la base está bloqueada (varias conexiones).</summary>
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

    /// <summary>
    /// Aplica PRAGMAs para uso concurrente: WAL (lectores no bloquean escritores) y busy_timeout (esperar en bloqueo).
    /// Debe llamarse tras Open() en cada conexión.
    /// </summary>
    private static void ConfigureConnectionForConcurrentAccess(SqliteConnection conn)
    {
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA busy_timeout=" + BusyTimeoutMs + "; PRAGMA synchronous=NORMAL;";
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Crea las tablas si no existen.
    /// </summary>
    public void EnsureCreated()
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        ConfigureConnectionForConcurrentAccess(conn);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            CREATE TABLE IF NOT EXISTS settings (key TEXT PRIMARY KEY, value_text TEXT, value_int INTEGER, value_real REAL);
            CREATE TABLE IF NOT EXISTS profiles (id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL, is_enabled INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS profile_characters (profile_id INTEGER NOT NULL, character_key TEXT NOT NULL,
                PRIMARY KEY (profile_id, character_key), FOREIGN KEY (profile_id) REFERENCES profiles(id) ON DELETE CASCADE);
            CREATE TABLE IF NOT EXISTS profile_plugins (profile_id INTEGER NOT NULL, plugin_internal_name TEXT NOT NULL,
                PRIMARY KEY (profile_id, plugin_internal_name), FOREIGN KEY (profile_id) REFERENCES profiles(id) ON DELETE CASCADE);
            CREATE TABLE IF NOT EXISTS seen_character_keys (character_key TEXT PRIMARY KEY);
            CREATE TABLE IF NOT EXISTS welcomed_character_keys (character_key TEXT PRIMARY KEY);
        ";
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Si la base de datos está vacía, intenta migrar datos desde la configuración JSON de Dalamud.
    /// </summary>
    public void TryMigrateFromJson(IDalamudPluginInterface pluginInterface)
    {
        var existing = pluginInterface.GetPluginConfig() as Configuration;
        if (existing == null || existing.Profiles.Count == 0 &&
            existing.SeenCharacterKeys.Count == 0 && existing.WelcomedCharacterKeys.Count == 0)
            return;

        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        ConfigureConnectionForConcurrentAccess(conn);
        using var check = conn.CreateCommand();
        check.CommandText = "SELECT COUNT(*) FROM profiles";
        var count = Convert.ToInt32(check.ExecuteScalar());
        if (count > 0)
            return;

        using var trans = conn.BeginTransaction();
        try
        {
            foreach (var p in existing.Profiles)
            {
                InsertProfile(conn, trans, p);
            }
            foreach (var key in existing.SeenCharacterKeys)
                InsertSeenKey(conn, trans, key);
            foreach (var key in existing.WelcomedCharacterKeys)
                InsertWelcomedKey(conn, trans, key);
            SetSettingInt(conn, trans, "Version", existing.Version);
            SetSettingReal(conn, trans, "ConfigWindowSizeX", existing.ConfigWindowSizeX);
            SetSettingReal(conn, trans, "ConfigWindowSizeY", existing.ConfigWindowSizeY);
            SetSettingReal(conn, trans, "ProfileEditWindowSizeX", existing.ProfileEditWindowSizeX);
            SetSettingReal(conn, trans, "ProfileEditWindowSizeY", existing.ProfileEditWindowSizeY);
            trans.Commit();
        }
        catch
        {
            trans.Rollback();
            throw;
        }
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
            using var ccmd = conn.CreateCommand();
            ccmd.Transaction = trans;
            ccmd.CommandText = "INSERT INTO profile_characters (profile_id, character_key) VALUES ($pid, $k)";
            ccmd.Parameters.AddWithValue("$pid", id);
            ccmd.Parameters.AddWithValue("$k", key ?? "");
            ccmd.ExecuteNonQuery();
        }
        var pluginNames = p.PluginInternalNames ?? new List<string>();
        foreach (var name in pluginNames)
        {
            using var pcmd = conn.CreateCommand();
            pcmd.Transaction = trans;
            pcmd.CommandText = "INSERT INTO profile_plugins (profile_id, plugin_internal_name) VALUES ($pid, $n)";
            pcmd.Parameters.AddWithValue("$pid", id);
            pcmd.Parameters.AddWithValue("$n", name ?? "");
            pcmd.ExecuteNonQuery();
        }
        return id;
    }

    private static void InsertSeenKey(SqliteConnection conn, SqliteTransaction trans, string key)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = trans;
        cmd.CommandText = "INSERT OR IGNORE INTO seen_character_keys (character_key) VALUES ($k)";
        cmd.Parameters.AddWithValue("$k", key ?? "");
        cmd.ExecuteNonQuery();
    }

    private static void InsertWelcomedKey(SqliteConnection conn, SqliteTransaction trans, string key)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = trans;
        cmd.CommandText = "INSERT OR IGNORE INTO welcomed_character_keys (character_key) VALUES ($k)";
        cmd.Parameters.AddWithValue("$k", key ?? "");
        cmd.ExecuteNonQuery();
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

    /// <summary>
    /// Carga el estado desde la base de datos y actualiza el objeto Configuration en sitio (para no invalidar referencias).
    /// </summary>
    public void Reload(Configuration config)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        ConfigureConnectionForConcurrentAccess(conn);

        config.Version = GetSettingInt(conn, "Version", 1);
        config.ConfigWindowSizeX = (float)GetSettingReal(conn, "ConfigWindowSizeX", 0);
        config.ConfigWindowSizeY = (float)GetSettingReal(conn, "ConfigWindowSizeY", 0);
        config.ProfileEditWindowSizeX = (float)GetSettingReal(conn, "ProfileEditWindowSizeX", 0);
        config.ProfileEditWindowSizeY = (float)GetSettingReal(conn, "ProfileEditWindowSizeY", 0);

        var dbProfiles = LoadAllProfiles(conn);
        var newList = new List<CharacterProfile>(dbProfiles.Count);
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
        config.Profiles.Clear();
        config.Profiles.AddRange(newList);

        config.SeenCharacterKeys = LoadSeenCharacterKeys(conn);
        config.WelcomedCharacterKeys = LoadWelcomedCharacterKeys(conn);
    }

    /// <summary>
    /// Carga el estado actual desde la base de datos en un nuevo objeto (para merge).
    /// </summary>
    private Configuration LoadCurrentState()
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        ConfigureConnectionForConcurrentAccess(conn);
        var c = new Configuration
        {
            Version = GetSettingInt(conn, "Version", 1),
            ConfigWindowSizeX = (float)GetSettingReal(conn, "ConfigWindowSizeX", 0),
            ConfigWindowSizeY = (float)GetSettingReal(conn, "ConfigWindowSizeY", 0),
            ProfileEditWindowSizeX = (float)GetSettingReal(conn, "ProfileEditWindowSizeX", 0),
            ProfileEditWindowSizeY = (float)GetSettingReal(conn, "ProfileEditWindowSizeY", 0),
            Profiles = LoadAllProfiles(conn),
            SeenCharacterKeys = LoadSeenCharacterKeys(conn),
            WelcomedCharacterKeys = LoadWelcomedCharacterKeys(conn)
        };
        return c;
    }

    /// <summary>
    /// Fusiona los cambios de esta ventana (ours) con el estado actual en DB (current).
    /// Perfiles: usamos nuestra versión si tenemos el mismo Id; conservamos perfiles de current que no tenemos (otra ventana los añadió).
    /// Listas de claves: unión, para no perder lo que otras ventanas registraron.
    /// Así cada personaje/ventana escribe sin borrar lo que escribieron las demás.
    /// </summary>
    private static Configuration Merge(Configuration ours, Configuration current)
    {
        var mergedProfiles = new List<CharacterProfile>();
        foreach (var p in current.Profiles)
        {
            var ourVersion = ours.Profiles.Find(x => x.Id == p.Id);
            if (ourVersion != null)
                mergedProfiles.Add(ourVersion);
            else
                mergedProfiles.Add(p);
        }
        foreach (var p in ours.Profiles.Where(p => p.Id == 0))
            mergedProfiles.Add(p);

        var mergedSeen = (current.SeenCharacterKeys ?? new List<string>())
            .Union(ours.SeenCharacterKeys ?? new List<string>(), StringComparer.OrdinalIgnoreCase)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var mergedWelcomed = (current.WelcomedCharacterKeys ?? new List<string>())
            .Union(ours.WelcomedCharacterKeys ?? new List<string>(), StringComparer.OrdinalIgnoreCase)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new Configuration
        {
            Version = ours.Version,
            ConfigWindowSizeX = ours.ConfigWindowSizeX,
            ConfigWindowSizeY = ours.ConfigWindowSizeY,
            ProfileEditWindowSizeX = ours.ProfileEditWindowSizeX,
            ProfileEditWindowSizeY = ours.ProfileEditWindowSizeY,
            Profiles = mergedProfiles,
            SeenCharacterKeys = mergedSeen,
            WelcomedCharacterKeys = mergedWelcomed
        };
    }

    /// <summary>
    /// Guarda en la base de datos fusionando primero con el estado actual (merge-on-save).
    /// Así cada ventana/personaje escribe sin pisar los cambios de las demás.
    /// </summary>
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

            using (var del = conn.CreateCommand())
            {
                del.Transaction = trans;
                del.CommandText = "DELETE FROM seen_character_keys";
                del.ExecuteNonQuery();
            }
            foreach (var key in config.SeenCharacterKeys ?? new List<string>())
                using (var ins = conn.CreateCommand())
                {
                    ins.Transaction = trans;
                    ins.CommandText = "INSERT INTO seen_character_keys (character_key) VALUES ($k)";
                    ins.Parameters.AddWithValue("$k", key ?? "");
                    ins.ExecuteNonQuery();
                }

            using (var del = conn.CreateCommand())
            {
                del.Transaction = trans;
                del.CommandText = "DELETE FROM welcomed_character_keys";
                del.ExecuteNonQuery();
            }
            foreach (var key in config.WelcomedCharacterKeys ?? new List<string>())
                using (var ins = conn.CreateCommand())
                {
                    ins.Transaction = trans;
                    ins.CommandText = "INSERT INTO welcomed_character_keys (character_key) VALUES ($k)";
                    ins.Parameters.AddWithValue("$k", key ?? "");
                    ins.ExecuteNonQuery();
                }

            SetSettingInt(conn, trans, "Version", config.Version);
            SetSettingReal(conn, trans, "ConfigWindowSizeX", config.ConfigWindowSizeX);
            SetSettingReal(conn, trans, "ConfigWindowSizeY", config.ConfigWindowSizeY);
            SetSettingReal(conn, trans, "ProfileEditWindowSizeX", config.ProfileEditWindowSizeX);
            SetSettingReal(conn, trans, "ProfileEditWindowSizeY", config.ProfileEditWindowSizeY);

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
            using var ccmd = conn.CreateCommand();
            ccmd.Transaction = trans;
            ccmd.CommandText = "INSERT INTO profile_characters (profile_id, character_key) VALUES ($pid, $k)";
            ccmd.Parameters.AddWithValue("$pid", p.Id);
            ccmd.Parameters.AddWithValue("$k", key ?? "");
            ccmd.ExecuteNonQuery();
        }
        var pluginNames = p.PluginInternalNames ?? new List<string>();
        foreach (var name in pluginNames)
        {
            using var pcmd = conn.CreateCommand();
            pcmd.Transaction = trans;
            pcmd.CommandText = "INSERT INTO profile_plugins (profile_id, plugin_internal_name) VALUES ($pid, $n)";
            pcmd.Parameters.AddWithValue("$pid", p.Id);
            pcmd.Parameters.AddWithValue("$n", name ?? "");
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
                cmd.CommandText = "SELECT character_key FROM profile_characters WHERE profile_id = $id ORDER BY character_key";
                cmd.Parameters.AddWithValue("$id", p.Id);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                    p.CharacterKeys.Add(r.GetString(0));
            }
            p.PluginInternalNames = new List<string>();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT plugin_internal_name FROM profile_plugins WHERE profile_id = $id ORDER BY plugin_internal_name";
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
        cmd.CommandText = "SELECT character_key FROM seen_character_keys ORDER BY character_key";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(r.GetString(0));
        return list;
    }

    private static List<string> LoadWelcomedCharacterKeys(SqliteConnection conn)
    {
        var list = new List<string>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT character_key FROM welcomed_character_keys ORDER BY character_key";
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

    /// <summary>
    /// Ruta del archivo de base de datos compartida por todas las instancias de FFXIV/Dalamud del mismo usuario.
    /// Así, si tienes 3 FFXIV abiertos (3 procesos de CPS), todos usan el mismo cps.db.
    /// </summary>
    public static string GetDatabasePath(IDalamudPluginInterface? pluginInterface = null)
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "XIVLauncher", "pluginData", "CharacterProfileSwitch", "cps.db");
    }
}
