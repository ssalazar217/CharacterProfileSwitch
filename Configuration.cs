using System;
using System.Collections.Generic;
using CharacterProfileSwitch.Data;
using Dalamud.Configuration;
using Dalamud.Plugin;

namespace CharacterProfileSwitch;

/// <summary>
/// Un perfil asocia un nombre, personajes y una lista de plugins (InternalName) que se aplican de forma exclusiva al hacer login.
/// </summary>
[Serializable]
public class CharacterProfile
{
    /// <summary>Identificador en la base de datos SQLite. 0 = no persistido aún.</summary>
    public long Id { get; set; }

    public string Name { get; set; } = string.Empty;
    /// <summary>Si false, el perfil se ignora al hacer login. Los perfiles nuevos se crean deshabilitados por defecto.</summary>
    public bool IsEnabled { get; set; } = false;
    public List<string> CharacterKeys { get; set; } = new();
    /// <summary>Plugins (InternalName) que se cargarán de forma exclusiva para este perfil al hacer login.</summary>
    public List<string> PluginInternalNames { get; set; } = new();
}

/// <summary>
/// Configuración unificada: versión, perfiles, historial de claves vistas, claves que ya vieron la bienvenida.
/// </summary>
[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    public List<CharacterProfile> Profiles { get; set; } = new();

    /// <summary>Claves (Nombre@Mundo) que hemos visto al hacer login (para el historial en la UI).</summary>
    public List<string> SeenCharacterKeys { get; set; } = new();

    /// <summary>Claves que ya vieron la ventana de bienvenida (no volver a mostrarla).</summary>
    public List<string> WelcomedCharacterKeys { get; set; } = new();

    /// <summary>Ancho de la ventana de configuración (0 = usar por defecto).</summary>
    public float ConfigWindowSizeX { get; set; }
    /// <summary>Alto de la ventana de configuración (0 = usar por defecto).</summary>
    public float ConfigWindowSizeY { get; set; }
    /// <summary>Ancho de la ventana Editar perfil (0 = usar por defecto).</summary>
    public float ProfileEditWindowSizeX { get; set; }
    /// <summary>Alto de la ventana Editar perfil (0 = usar por defecto).</summary>
    public float ProfileEditWindowSizeY { get; set; }

    [NonSerialized]
    private IDalamudPluginInterface? _pluginInterface;

    [NonSerialized]
    private CpsDatabase? _database;

    public void Initialize(IDalamudPluginInterface pluginInterface, CpsDatabase database)
    {
        _pluginInterface = pluginInterface;
        _database = database;
    }

    public void Save()
    {
        _database!.Save(this);
    }

    /// <summary>
    /// Recarga el contenido desde la base de datos SQLite (para uso simultáneo con otras ventanas/instancias).
    /// Actualiza listas y perfiles en el mismo objeto para no invalidar referencias en ventanas abiertas.
    /// </summary>
    public void ReloadFromFile()
    {
        if (_database == null) return;
        _database.Reload(this);
    }
}
