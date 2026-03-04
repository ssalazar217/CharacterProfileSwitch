using System;
using System.Collections.Generic;
using CharacterProfileSwitch.Data;
using Dalamud.Configuration;

namespace CharacterProfileSwitch;

[Serializable]
public class CharacterProfile
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = false;
    public List<string> CharacterKeys { get; set; } = new();
    public List<string> PluginInternalNames { get; set; } = new();
}

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;
    public List<CharacterProfile> Profiles { get; set; } = new();
    public List<string> SeenCharacterKeys { get; set; } = new();

    [NonSerialized]
    private CpsDatabase? _database;

    public void Initialize(CpsDatabase database)
    {
        _database = database;
    }

    public void Save()
    {
        _database!.Save(this);
    }

    public void ReloadFromFile()
    {
        if (_database == null) return;
        _database.Reload(this);
    }
}
