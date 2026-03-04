using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Components;
using Dalamud.Plugin.Services;
using Dalamud.Interface;
using Dalamud.Bindings.ImGui;
using CharacterProfileSwitch;

namespace CharacterProfileSwitch.UI;

public class ConfigWindow : Window, IDisposable
{
    private readonly Configuration _configuration;
    private readonly ProfileManagerBridge _profileBridge;
    private readonly IPlayerState _playerState;
    private readonly IObjectTable _objectTable;
    private readonly WindowSystem _windowSystem;

    private readonly List<ProfileEditWindow> _editWindows = new();
    private bool _wasOpen;
    private int _lastTabIndex = -1;
    private int _currentTabIndex;

    public ConfigWindow(Configuration configuration, ProfileManagerBridge profileBridge,
        WindowSystem windowSystem, IPlayerState playerState, IObjectTable objectTable)
        : base($"{Locs.PluginName} - {Locs.Config_Title}###CPSConfig")
    {
        _configuration = configuration;
        _profileBridge = profileBridge;
        _windowSystem = windowSystem;
        _playerState = playerState;
        _objectTable = objectTable;
        Size = new Vector2(520, 520);
        SizeCondition = ImGuiCond.FirstUseEver;
        Flags = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
    }

    public void Dispose() { }

    private string GetCurrentCharacterKey()
    {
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


    }

    private void DrawGeneralTab()
    {
        ImGui.Text(Locs.Config_Profiles);
        ImGui.SameLine();
        using (Plugin.PluginInterface.UiBuilder.IconFontFixedWidthHandle.Push())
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

        float footerHeight = ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y * 2;
        float minListHeight = (3 * ImGui.GetFrameHeightWithSpacing()) + (ImGui.GetStyle().ItemSpacing.Y * 2);
        float listHeight = Math.Max(minListHeight, ImGui.GetContentRegionAvail().Y - footerHeight);
        using (var listChild = ImRaii.Child("ProfileListScroll", new Vector2(-1f, listHeight), true))
        {
            if (listChild)
            {
                string currentKey = GetCurrentCharacterKey();
                for (int i = 0; i < _configuration.Profiles.Count; i++)
                {
                    var profile = _configuration.Profiles[i];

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
                    float btnSize = ImGui.GetFrameHeight();
                    float twoButtonsW = btnSize * 2 + ImGui.GetStyle().ItemSpacing.X;
                    ImGui.SameLine(ImGui.GetContentRegionAvail().X - twoButtonsW);

                    using (Plugin.PluginInterface.UiBuilder.IconFontFixedWidthHandle.Push())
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
                    using (Plugin.PluginInterface.UiBuilder.IconFontFixedWidthHandle.Push())
                    {
                        if (ImGui.Button($"{FontAwesomeIcon.Pen.ToIconString()}##edit{i}"))
                        {
                            _configuration.ReloadFromFile();
                            var existing = _editWindows.FirstOrDefault(w => w.IsOpen && ReferenceEquals(w.Profile, profile));
                            if (existing != null)
                                existing.IsOpen = true;
                            else
                            {
                                var editWin = new ProfileEditWindow(_configuration, _profileBridge,
                                    _playerState, _objectTable, profile);
                                var parentPos = ImGui.GetWindowPos();
                                var parentSize = ImGui.GetWindowSize();
                                var editSize = editWin.Size ?? new Vector2(420, 420);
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

        ImGui.Spacing();
        string currentKeyForApply = GetCurrentCharacterKey();
        var activeProfilesForCurrent = _configuration.Profiles
            .Where(p => !string.IsNullOrEmpty(currentKeyForApply) && p.CharacterKeys.Any(k => string.Equals(k, currentKeyForApply, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        var pluginsToApply = activeProfilesForCurrent
            .SelectMany(p => p.PluginInternalNames ?? new List<string>())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        bool canApply = !_profileBridge.IsBusy;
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
