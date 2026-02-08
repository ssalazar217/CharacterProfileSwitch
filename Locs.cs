using CharacterProfileSwitch.Properties;

namespace CharacterProfileSwitch;

/// <summary>
/// Single entry point for UI strings. Uses Resources (resx); language is resolved from the culture
/// set at startup from Dalamud's language setting (Resources.Culture = Localization.DalamudLanguageCultureInfo).
/// Default language is English (Resources.resx). To add more: add Resources.xx.resx (e.g. Resources.de.resx) with the same keys.
/// </summary>
public static class Locs
{
    public static string PluginName => Resources.PluginName;
    public static string Welcome_Title => Resources.Welcome_Title;
    public static string Welcome_Intro => Resources.Welcome_Intro;
    public static string Welcome_OpenConfig => Resources.Welcome_OpenConfig;
    public static string Config_Title => Resources.Config_Title;
    public static string Config_Profiles => Resources.Config_Profiles;
    public static string Config_History => Resources.Config_History;
    public static string Config_AddProfile => Resources.Config_AddProfile;
    public static string Config_NewProfileName => Resources.Config_NewProfileName;
    public static string Config_Characters => Resources.Config_Characters;
    public static string Config_AddCurrent => Resources.Config_AddCurrent;
    public static string Config_Remove => Resources.Config_Remove;
    public static string Config_DeleteProfile => Resources.Config_DeleteProfile;
    public static string Config_CloneProfile => Resources.Config_CloneProfile;
    public static string Config_EditProfile => Resources.Config_EditProfile;
    public static string AddPlugin_Search => Resources.AddPlugin_Search;
    public static string AddPlugin_Close => Resources.AddPlugin_Close;
    public static string DeleteConfirm_Title => Resources.DeleteConfirm_Title;
    public static string DeleteConfirm_Message => Resources.DeleteConfirm_Message;
    public static string DeleteConfirm_MessageNoCharacters => Resources.DeleteConfirm_MessageNoCharacters;
    public static string DeleteConfirm_CharactersUsing => Resources.DeleteConfirm_CharactersUsing;
    public static string DeleteConfirm_Cancel => Resources.DeleteConfirm_Cancel;
    public static string DeleteConfirm_Delete => Resources.DeleteConfirm_Delete;
    public static string Config_Plugins => Resources.Config_Plugins;
    public static string Config_PluginsInfo => Resources.Config_PluginsInfo;
    public static string Config_AddPlugin => Resources.Config_AddPlugin;
    public static string AddPlugin_Title => Resources.AddPlugin_Title;
    public static string Config_NoPlugins => Resources.Config_NoPlugins;
    public static string Config_ApplyPlugins => Resources.Config_ApplyPlugins;
    public static string Config_ApplyPluginsTip => Resources.Config_ApplyPluginsTip;
    public static string Tab_General => Resources.Tab_General;
    public static string Tab_History => Resources.Tab_History;
    public static string History_Empty => Resources.History_Empty;
    public static string Loading_Applying => Resources.Loading_Applying;
    public static string Command_HelpMessage => Resources.Command_HelpMessage;
    public static string Notification_ApplySuccess => Resources.Notification_ApplySuccess;
    public static string Notification_ApplyError => Resources.Notification_ApplyError;
}
