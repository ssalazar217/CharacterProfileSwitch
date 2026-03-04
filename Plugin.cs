using System;
using CharacterProfileSwitch.Data;
using CharacterProfileSwitch.UI;
using CharacterProfileSwitch.Properties;
using Dalamud;
using Dalamud.Game.Command;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Dalamud.Interface.Windowing;
using Dalamud.Interface.ImGuiNotification;

namespace CharacterProfileSwitch;

public sealed class Plugin : IDalamudPlugin
{
    public string Name => "Character Profile Switch";

    private const string CommandName = "/cps";

    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] internal static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] internal static IPluginLog PluginLog { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static INotificationManager NotificationManager { get; private set; } = null!;
    [PluginService] internal static Localization Localization { get; private set; } = null!;

    private Configuration _configuration = null!;
    private ProfileManagerBridge _profileBridge = null!;
    private WindowSystem _windowSystem = null!;
    private ConfigWindow? _configWindow;
    private WelcomeWindow? _welcomeWindow;
    private LoadingOverlayWindow? _loadingOverlay;
    private bool _pendingProfileApply;
    private bool _isApplyingProfile;

    public Plugin()
    {
        try
        {
            Resources.Culture = Localization.DalamudLanguageCultureInfo;
            Localization.LocalizationChanged += OnLocalizationChanged;

            _configuration = LoadConfiguration();
            _profileBridge = new ProfileManagerBridge(PluginLog);

            _windowSystem = new WindowSystem("CharacterProfileSwitch");
            _configWindow = new ConfigWindow(_configuration, _profileBridge, _windowSystem, PlayerState, ObjectTable);
            _windowSystem.AddWindow(_configWindow);

            _welcomeWindow = new WelcomeWindow(_configuration, _configWindow);
            _welcomeWindow.Closed += OnWelcomeClosed;
            _windowSystem.AddWindow(_welcomeWindow);

            _loadingOverlay = new LoadingOverlayWindow();
            _windowSystem.AddWindow(_loadingOverlay);

            PluginInterface.UiBuilder.Draw += OnDraw;
            PluginInterface.UiBuilder.OpenConfigUi += OpenConfig;
            PluginInterface.UiBuilder.OpenMainUi += OpenConfig;

            CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
            {
                HelpMessage = "Opens Character Profile Switch settings."
            });

            ClientState.Login += OnLogin;
            Framework.Update += OnFrameworkUpdate;

            if (ClientState.IsLoggedIn)
                _pendingProfileApply = true;

            PluginLog.Info($"{Name} loaded.");
        }
        catch (Exception ex)
        {
            PluginLog.Error(ex, "Error fatal al inicializar el plugin. Limpiando para evitar zombies...");
            Dispose();
            throw;
        }
    }

    private Configuration LoadConfiguration()
    {
        var configDir = PluginInterface.GetPluginConfigDirectory();
        var dbPath = Path.Combine(configDir, "cps.db");
        var database = new CpsDatabase(dbPath);
        database.EnsureCreated();

        var config = new Configuration();
        config.Initialize(database);
        database.Reload(config);
        PluginLog.Info($"CPS DB: {dbPath} ({config.Profiles.Count} perfiles)");
        return config;
    }

    private void OnLogin()
    {
        _pendingProfileApply = true;
        PluginLog.Debug("Login detectado, esperando PlayerState.IsLoaded.");
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        if (!_pendingProfileApply || !ClientState.IsLoggedIn)
            return;

        if (!PlayerState.IsLoaded)
            return;

        var player = ObjectTable.LocalPlayer!;
        _pendingProfileApply = false;

        var worldRow = player.HomeWorld.Value;
        string worldName = worldRow.Name.ToString();
        if (string.IsNullOrEmpty(worldName)) worldName = "Unknown";
        string characterName = PlayerState.CharacterName.ToString();
        if (string.IsNullOrEmpty(characterName))
            return;

        string key = $"{characterName}@{worldName}";

        try
        {
            bool alreadySeen = _configuration.SeenCharacterKeys.Contains(key);
            if (!alreadySeen)
            {
                _configuration.SeenCharacterKeys.Add(key);
                _configuration.Save();
            }

            var matchingProfiles = new List<CharacterProfile>();
            foreach (var p in _configuration.Profiles)
            {
                if (!p.IsEnabled) continue;
                if (p.CharacterKeys.Contains(key))
                    matchingProfiles.Add(p);
            }

            var pluginsToApply = matchingProfiles
                .SelectMany(p => p.PluginInternalNames ?? new List<string>())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (pluginsToApply.Count > 0)
            {
                var profileNames = string.Join(", ", matchingProfiles.Select(p => p.Name));
                _isApplyingProfile = true;
                _ = _profileBridge.ApplyPluginsExclusiveAsync(pluginsToApply).ContinueWith(t =>
                {
                    var ok = t.IsCompletedSuccessfully && t.Result;
                    Framework.RunOnFrameworkThread(() =>
                    {
                        _isApplyingProfile = false;
                        ShowProfileApplyNotification(profileNames, ok);
                    });
                });
            }

            bool hasProfileWithContent = pluginsToApply.Count > 0;
            if (!hasProfileWithContent && !alreadySeen)
            {
                _welcomeWindow?.SetCharacterKey(key);
                _welcomeWindow!.IsOpen = true;
            }

        }
        catch (Exception ex)
        {
            PluginLog.Error(ex, "Error al procesar login.");
        }
    }

    private void OnDraw()
    {
        if (_loadingOverlay != null)
            _loadingOverlay.IsOpen = _isApplyingProfile || _profileBridge.IsBusy;
        _windowSystem.Draw();
    }

    private void OnWelcomeClosed()
    {
        _configuration.Save();
    }

    private static void OnLocalizationChanged(string _)
    {
        Resources.Culture = Localization.DalamudLanguageCultureInfo;
    }

    private static void ShowProfileApplyNotification(string profileName, bool success)
    {
        if (success)
        {
            NotificationManager.AddNotification(new Notification
            {
                Content = string.Format(Locs.Notification_ApplySuccess, profileName),
                Title = Locs.PluginName,
                Type = NotificationType.Success,
            });
        }
        else
        {
            NotificationManager.AddNotification(new Notification
            {
                Content = string.Format(Locs.Notification_ApplyError, profileName),
                Title = Locs.PluginName,
                Type = NotificationType.Error,
            });
        }
    }

    private void OnCommand(string command, string args)
    {
        OpenConfig();
    }

    private void OpenConfig()
    {
        _configWindow?.Toggle();
    }

    public void Dispose()
    {
        _windowSystem?.RemoveAllWindows();

        if (_welcomeWindow != null)
        {
            _welcomeWindow.Closed -= OnWelcomeClosed;
            _welcomeWindow = null;
        }
        if (_configWindow != null)
        {
            _configWindow.Dispose();
            _configWindow = null;
        }

        Localization.LocalizationChanged -= OnLocalizationChanged;
        Framework.Update -= OnFrameworkUpdate;
        ClientState.Login -= OnLogin;
        CommandManager.RemoveHandler(CommandName);
        PluginInterface.UiBuilder.Draw -= OnDraw;
        PluginInterface.UiBuilder.OpenConfigUi -= OpenConfig;
        PluginInterface.UiBuilder.OpenMainUi -= OpenConfig;
    }
}
