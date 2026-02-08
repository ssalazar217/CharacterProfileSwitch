using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Components;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Dalamud.Interface;
using Dalamud.Bindings.ImGui;
using CharacterProfileSwitch;

namespace CharacterProfileSwitch.UI;

public class ConfigWindow : Window, IDisposable
{
    private readonly Configuration _configuration;
    private readonly ProfileManagerBridge _profileBridge;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly IPluginLog _log;
    private readonly IPlayerState _playerState;
    private readonly IObjectTable _objectTable;
    private readonly WindowSystem _windowSystem;

    private readonly List<ProfileEditWindow> _editWindows = new();
    private bool _wasOpen;
    private int _lastTabIndex = -1;
    private int _currentTabIndex;

    public ConfigWindow(Configuration configuration, ProfileManagerBridge profileBridge,
        IDalamudPluginInterface pluginInterface, IPluginLog log, WindowSystem windowSystem,
        IPlayerState? playerState = null, IObjectTable? objectTable = null)
        : base($"{Locs.PluginName} - {Locs.Config_Title}###CPSConfig")
    {
        _configuration = configuration;
        _profileBridge = profileBridge;
        _pluginInterface = pluginInterface;
        _log = log;
        _windowSystem = windowSystem;
        _playerState = playerState ?? null!;
        _objectTable = objectTable ?? null!;
        const float minSize = 400f;
        if (_configuration.ConfigWindowSizeX >= minSize && _configuration.ConfigWindowSizeY >= minSize)
        {
            Size = new Vector2(_configuration.ConfigWindowSizeX, _configuration.ConfigWindowSizeY);
            SizeCondition = ImGuiCond.Once;
        }
        else
        {
            Size = new Vector2(520, 520);
            SizeCondition = ImGuiCond.FirstUseEver;
        }
        Flags = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(minSize, minSize),
            MaximumSize = new Vector2(2000, 2000)
        };
    }

    public void Dispose() { }

    public new void Toggle()
    {
        IsOpen = !IsOpen;
    }

    private string GetCurrentCharacterKey()
    {
        if (_playerState == null || _objectTable == null) return string.Empty;
        var player = _objectTable.LocalPlayer;
        if (player == null) return string.Empty;
        var name = _playerState.CharacterName.ToString();
        if (string.IsNullOrEmpty(name)) return string.Empty;
        var worldRow = player.HomeWorld.Value;
        var world = worldRow.Name.ToString();
        if (string.IsNullOrEmpty(world)) world = "Unknown";
        return $"{name}@{world}";
    }

    public override void Draw()
    {
        bool justOpened = IsOpen && !_wasOpen;
        _wasOpen = IsOpen;
        _currentTabIndex = 0;

        if (justOpened)
        {
            _configuration.ReloadFromFile();
            for (int i = _editWindows.Count - 1; i >= 0; i--)
            {
                if (!_configuration.Profiles.Contains(_editWindows[i].Profile))
                {
                    _windowSystem.RemoveWindow(_editWindows[i]);
                    _editWindows.RemoveAt(i);
                }
            }
        }

        // Limpiar ventanas de edición cerradas
        for (int i = _editWindows.Count - 1; i >= 0; i--)
        {
            if (!_editWindows[i].IsOpen)
            {
                _windowSystem.RemoveWindow(_editWindows[i]);
                _editWindows.RemoveAt(i);
            }
        }

        using (var tabBar = ImRaii.TabBar("CPSConfigTabs"))
        {
            if (!tabBar) return;

            using (var tabItem = ImRaii.TabItem($"{Locs.Tab_General}###CPSTabGeneral"))
            {
                if (tabItem) { _currentTabIndex = 0; DrawGeneralTab(); }
            }

            using (var tabItem = ImRaii.TabItem($"{Locs.Tab_History}###CPSTabHistory"))
            {
                if (tabItem) { _currentTabIndex = 1; DrawCharactersTab(); }
            }
        }

        // Recargar desde archivo al cambiar de pestaña (ejecución simultánea con otras ventanas)
        if (IsOpen && _currentTabIndex != _lastTabIndex)
        {
            _configuration.ReloadFromFile();
            for (int i = _editWindows.Count - 1; i >= 0; i--)
            {
                if (!_configuration.Profiles.Contains(_editWindows[i].Profile))
                {
                    _windowSystem.RemoveWindow(_editWindows[i]);
                    _editWindows.RemoveAt(i);
                }
            }
        }
        _lastTabIndex = _currentTabIndex;

        // Persistir tamaño si el usuario redimensionó la ventana
        if (!ImGui.IsWindowCollapsed())
        {
            var sz = ImGui.GetWindowSize();
            const float minSize = 400f;
            if (sz.X >= minSize && sz.Y >= minSize && (Math.Abs(_configuration.ConfigWindowSizeX - sz.X) > 0.5f || Math.Abs(_configuration.ConfigWindowSizeY - sz.Y) > 0.5f))
            {
                _configuration.ConfigWindowSizeX = sz.X;
                _configuration.ConfigWindowSizeY = sz.Y;
                _configuration.Save();
            }
        }

    }

    private void DrawGeneralTab()
    {
        // Parte superior fija: título y botón añadir perfil
        ImGui.Text(Locs.Config_Profiles);
        ImGui.SameLine();
        using (_pluginInterface.UiBuilder.IconFontFixedWidthHandle.Push())
        {
            if (ImGui.Button($"{FontAwesomeIcon.Plus.ToIconString()}##addprf"))
            {
                _configuration.Profiles.Add(new CharacterProfile { Name = Locs.Config_NewProfileName });
                _configuration.Save();
            }
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(Locs.Config_AddProfile);
        ImGui.Spacing();

        // Zona central con scroll: solo el listado de perfiles
        float footerHeight = ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y * 2;
        float listHeight = Math.Max(100f, ImGui.GetContentRegionAvail().Y - footerHeight);
        using (var listChild = ImRaii.Child("ProfileListScroll", new Vector2(-1f, listHeight), true))
        {
            if (listChild)
            {
                string currentKey = GetCurrentCharacterKey();
                for (int i = 0; i < _configuration.Profiles.Count; i++)
                {
                    var profile = _configuration.Profiles[i];

                    // Toggle = "¿el personaje actual está en este perfil?" (siempre según datos actuales)
                    bool hasCurrent = !string.IsNullOrEmpty(currentKey) && profile.CharacterKeys.Any(k => string.Equals(k, currentKey, StringComparison.OrdinalIgnoreCase));
                    bool enabled = hasCurrent;
                    if (ImGuiComponents.ToggleButton($"##onoff{i}", ref enabled))
                    {
                        if (enabled)
                        {
                            if (!string.IsNullOrEmpty(currentKey) && !profile.CharacterKeys.Any(k => string.Equals(k, currentKey, StringComparison.OrdinalIgnoreCase)))
                                profile.CharacterKeys.Add(currentKey);
                            profile.IsEnabled = true;
                        }
                        else
                        {
                            if (!string.IsNullOrEmpty(currentKey))
                                profile.CharacterKeys.RemoveAll(k => string.Equals(k, currentKey, StringComparison.OrdinalIgnoreCase));
                            if (profile.CharacterKeys.Count == 0)
                                profile.IsEnabled = false;
                        }
                        _configuration.Save();
                    }
                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                        ImGui.SetTooltip(enabled ? "On" : "Off");
                    ImGui.SameLine();
                    ImGui.TextUnformatted(profile.Name);
                    // Alinear Clonar y Editar a la derecha
                    float btnSize = ImGui.GetFrameHeight();
                    float twoButtonsW = btnSize * 2 + ImGui.GetStyle().ItemSpacing.X;
                    ImGui.SameLine(ImGui.GetContentRegionAvail().X - twoButtonsW);

                    using (_pluginInterface.UiBuilder.IconFontFixedWidthHandle.Push())
                    {
                        if (ImGui.Button($"{FontAwesomeIcon.Clone.ToIconString()}##clone{i}"))
                        {
                            _configuration.Profiles.Add(new CharacterProfile
                            {
                                Id = 0,
                                Name = profile.Name + " (copia)",
                                IsEnabled = profile.IsEnabled,
                                CharacterKeys = new List<string>(profile.CharacterKeys),
                                PluginInternalNames = new List<string>(profile.PluginInternalNames)
                            });
                            _configuration.Save();
                        }
                    }
                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                        ImGui.SetTooltip(Locs.Config_CloneProfile);
                    ImGui.SameLine();
                    using (_pluginInterface.UiBuilder.IconFontFixedWidthHandle.Push())
                    {
                        if (ImGui.Button($"{FontAwesomeIcon.Pen.ToIconString()}##edit{i}"))
                        {
                            _configuration.ReloadFromFile();
                            var existing = _editWindows.FirstOrDefault(w => w.IsOpen && ReferenceEquals(w.Profile, profile));
                            if (existing != null)
                                existing.IsOpen = true;
                            else
                            {
                                Vector2? savedEditSize = null;
                                const float minSize = 400f;
                                if (_configuration.ProfileEditWindowSizeX >= minSize && _configuration.ProfileEditWindowSizeY >= minSize)
                                    savedEditSize = new Vector2(_configuration.ProfileEditWindowSizeX, _configuration.ProfileEditWindowSizeY);
                                var editWin = new ProfileEditWindow(_configuration, _profileBridge, _pluginInterface,
                                    _playerState, _objectTable, profile, _pluginInterface.InternalName, savedEditSize);
                                var parentPos = ImGui.GetWindowPos();
                                var parentSize = ImGui.GetWindowSize();
                                var editSize = (editWin.Size ?? new Vector2(420, 420)) * ImGuiHelpers.GlobalScale;
                                editWin.Position = parentPos + (parentSize - editSize) * 0.5f;
                                editWin.PositionCondition = ImGuiCond.Appearing;
                                _windowSystem.AddWindow(editWin);
                                _editWindows.Add(editWin);
                                editWin.IsOpen = true;
                            }
                        }
                    }
                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                        ImGui.SetTooltip(Locs.Config_EditProfile);

                    ImGui.Separator();
                }
            }
        }

        // Parte inferior fija: botón Aplicar
        ImGui.Spacing();
        string currentKeyForApply = GetCurrentCharacterKey();
        var activeProfilesForCurrent = _configuration.Profiles
            .Where(p => !string.IsNullOrEmpty(currentKeyForApply) && p.CharacterKeys.Any(k => string.Equals(k, currentKeyForApply, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        var pluginsToApply = activeProfilesForCurrent
            .SelectMany(p => p.PluginInternalNames ?? new List<string>())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        bool canApply = pluginsToApply.Count > 0 && !_profileBridge.IsBusy;
        if (!canApply)
            ImGui.BeginDisabled();
        if (ImGui.Button(Locs.Config_ApplyPlugins + "##applyAllPlugins"))
        {
            _ = _profileBridge.ApplyPluginsExclusiveAsync(pluginsToApply);
        }
        if (!canApply)
            ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(Locs.Config_ApplyPluginsTip);
    }

    private void DrawCharactersTab()
    {
        using var child = ImRaii.Child("CharactersScroll", new Vector2(-1, -1), true);
        if (!child) return;

        ImGui.Text(Locs.Config_History);
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        foreach (var key in _configuration.SeenCharacterKeys)
            ImGui.TextUnformatted(key);

        if (_configuration.SeenCharacterKeys.Count == 0)
            ImGui.TextDisabled(Locs.History_Empty);
    }
}
