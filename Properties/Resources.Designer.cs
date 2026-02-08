#nullable enable
namespace CharacterProfileSwitch.Properties;

public static class Resources
{
    private static global::System.Resources.ResourceManager? _resourceMan;
    private static global::System.Globalization.CultureInfo? _resourceCulture;

    public static global::System.Resources.ResourceManager ResourceManager
    {
        get
        {
            if (_resourceMan == null)
                _resourceMan = new global::System.Resources.ResourceManager("CharacterProfileSwitch.Properties.Resources", typeof(Resources).Assembly);
            return _resourceMan;
        }
    }

    public static global::System.Globalization.CultureInfo? Culture
    {
        get => _resourceCulture;
        set => _resourceCulture = value;
    }

    public static string PluginName => ResourceManager.GetString("PluginName", _resourceCulture) ?? "Character Profile Switch";
    public static string Welcome_Title => ResourceManager.GetString("Welcome_Title", _resourceCulture) ?? "Welcome";
    public static string Welcome_Intro => ResourceManager.GetString("Welcome_Intro", _resourceCulture) ?? "";
    public static string Welcome_OpenConfig => ResourceManager.GetString("Welcome_OpenConfig", _resourceCulture) ?? "Open settings";
    public static string Config_Title => ResourceManager.GetString("Config_Title", _resourceCulture) ?? "Settings";
    public static string Config_Profiles => ResourceManager.GetString("Config_Profiles", _resourceCulture) ?? "Profiles";
    public static string Config_Default => ResourceManager.GetString("Config_Default", _resourceCulture) ?? "Default collections";
    public static string Config_DefaultTip => ResourceManager.GetString("Config_DefaultTip", _resourceCulture) ?? "";
    public static string Config_History => ResourceManager.GetString("Config_History", _resourceCulture) ?? "Characters seen";
    public static string Config_AddProfile => ResourceManager.GetString("Config_AddProfile", _resourceCulture) ?? "Add profile";
    public static string Config_NewProfileName => ResourceManager.GetString("Config_NewProfileName", _resourceCulture) ?? "New profile";
    public static string Config_ProfileName => ResourceManager.GetString("Config_ProfileName", _resourceCulture) ?? "Profile name";
    public static string Config_Characters => ResourceManager.GetString("Config_Characters", _resourceCulture) ?? "Characters";
    public static string Config_Collections => ResourceManager.GetString("Config_Collections", _resourceCulture) ?? "Collections";
    public static string Config_AddCurrent => ResourceManager.GetString("Config_AddCurrent", _resourceCulture) ?? "Add current character";
    public static string Config_Remove => ResourceManager.GetString("Config_Remove", _resourceCulture) ?? "Remove";
    public static string Config_DeleteProfile => ResourceManager.GetString("Config_DeleteProfile", _resourceCulture) ?? "Delete profile";
    public static string Config_CloneProfile => ResourceManager.GetString("Config_CloneProfile", _resourceCulture) ?? "Clone profile";
    public static string Config_EditProfile => ResourceManager.GetString("Config_EditProfile", _resourceCulture) ?? "Edit profile";
    public static string AddCollection_Title => ResourceManager.GetString("AddCollection_Title", _resourceCulture) ?? "Add collection";
    public static string AddCollection_Search => ResourceManager.GetString("AddCollection_Search", _resourceCulture) ?? "Search...";
    public static string AddCollection_Close => ResourceManager.GetString("AddCollection_Close", _resourceCulture) ?? "Close";
    public static string DeleteConfirm_Title => ResourceManager.GetString("DeleteConfirm_Title", _resourceCulture) ?? "Delete profile?";
    public static string DeleteConfirm_Message => ResourceManager.GetString("DeleteConfirm_Message", _resourceCulture) ?? "";
    public static string DeleteConfirm_MessageNoCharacters => ResourceManager.GetString("DeleteConfirm_MessageNoCharacters", _resourceCulture) ?? "";
    public static string DeleteConfirm_CharactersUsing => ResourceManager.GetString("DeleteConfirm_CharactersUsing", _resourceCulture) ?? "Characters assigned to this profile:";
    public static string DeleteConfirm_NoCharacters => ResourceManager.GetString("DeleteConfirm_NoCharacters", _resourceCulture) ?? "(None)";
    public static string DeleteConfirm_Cancel => ResourceManager.GetString("DeleteConfirm_Cancel", _resourceCulture) ?? "Cancel";
    public static string DeleteConfirm_Delete => ResourceManager.GetString("DeleteConfirm_Delete", _resourceCulture) ?? "Delete";
    public static string Config_AddCollection => ResourceManager.GetString("Config_AddCollection", _resourceCulture) ?? "Add collection";
    public static string Config_NoCollections => ResourceManager.GetString("Config_NoCollections", _resourceCulture) ?? "(None added)";
    public static string Config_Plugins => ResourceManager.GetString("Config_Plugins", _resourceCulture) ?? "Plugins";
    public static string Config_PluginsInfo => ResourceManager.GetString("Config_PluginsInfo", _resourceCulture) ?? "";
    public static string Config_AddPlugin => ResourceManager.GetString("Config_AddPlugin", _resourceCulture) ?? "Add plugin";
    public static string AddPlugin_Title => ResourceManager.GetString("AddPlugin_Title", _resourceCulture) ?? "Add plugin";
    public static string AddPlugin_Search => ResourceManager.GetString("AddPlugin_Search", _resourceCulture) ?? "Search...";
    public static string AddPlugin_Close => ResourceManager.GetString("AddPlugin_Close", _resourceCulture) ?? "Close";
    public static string Config_NoPlugins => ResourceManager.GetString("Config_NoPlugins", _resourceCulture) ?? "(None assigned)";
    public static string Config_ApplyPlugins => ResourceManager.GetString("Config_ApplyPlugins", _resourceCulture) ?? "Apply";
    public static string Config_ApplyPluginsTip => ResourceManager.GetString("Config_ApplyPluginsTip", _resourceCulture) ?? "Enable or disable plugins according to the union of all active (On) profiles for the current character.";
    public static string Tab_General => ResourceManager.GetString("Tab_General", _resourceCulture) ?? "General";
    public static string Tab_History => ResourceManager.GetString("Tab_History", _resourceCulture) ?? "Characters";
    public static string History_Empty => ResourceManager.GetString("History_Empty", _resourceCulture) ?? "(No characters seen yet)";
    public static string Loading_Applying => ResourceManager.GetString("Loading_Applying", _resourceCulture) ?? "Applying plugins...";
    public static string Command_HelpMessage => ResourceManager.GetString("Command_HelpMessage", _resourceCulture) ?? "Opens Character Profile Switch settings.";
    public static string Notification_ApplySuccess => ResourceManager.GetString("Notification_ApplySuccess", _resourceCulture) ?? "Profile \"{0}\" plugins applied.";
    public static string Notification_ApplyError => ResourceManager.GetString("Notification_ApplyError", _resourceCulture) ?? "Could not apply profile \"{0}\".";
}
