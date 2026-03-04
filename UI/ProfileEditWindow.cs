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

public class ProfileEditWindow : Window
{
    [ThreadStatic]
    private static string? _nextWindowId;

    private readonly Configuration _configuration;
    private readonly ProfileManagerBridge _profileBridge;
    private readonly IPlayerState _playerState;
    private readonly IObjectTable _objectTable;
    private readonly CharacterProfile _profile;
    private readonly string _instanceId;

    public CharacterProfile Profile => _profile;

    private string _addPluginSearch = string.Empty;
    private bool _addPluginModalOpen;
    private bool _addPluginPopupWasOpen;
    private Vector2 _addPluginAnchorPos;
    private float _addPluginAnchorHeight;
    private bool _deleteConfirmOpen;

    public ProfileEditWindow(Configuration configuration, ProfileManagerBridge profileBridge,
        IPlayerState playerState, IObjectTable objectTable, CharacterProfile profile)
        : base($"Editar: {profile.Name}###CPSEdit_{(_nextWindowId = Guid.NewGuid().ToString("N")[..12])}")
    {
        _configuration = configuration;
        _profileBridge = profileBridge;
        _playerState = playerState;
        _objectTable = objectTable;
        _profile = profile;
        _instanceId = _nextWindowId ?? Guid.NewGuid().ToString("N")[..12];
        Size = new Vector2(420, 420);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        WindowName = $"Editar: {_profile.Name}###CPSEdit_{_instanceId}";

        using (var child = ImRaii.Child("ProfileEditScroll", new Vector2(-1, -1), true))
        {
        if (!child) return;

        var name = _profile.Name;
        ImGui.SetNextItemWidth(200);
        if (ImGui.InputText($"##profileName", ref name, 128))
        {
            _profile.Name = name;
            _configuration.Save();
        }
        ImGui.SameLine();
        using (Plugin.PluginInterface.UiBuilder.IconFontFixedWidthHandle.Push())
        {
            if (ImGui.Button($"{FontAwesomeIcon.Trash.ToIconString()}##deleteProfile"))
            {
                _deleteConfirmOpen = true;
                ImGui.OpenPopup(Locs.DeleteConfirm_Title + "###CPSDeleteProfileModal_" + _instanceId);
            }
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(Locs.Config_DeleteProfile);
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.Text(Locs.Config_Characters);
        var keyToRemove = -1;
        for (int j = 0; j < _profile.CharacterKeys.Count; j++)
        {
            ImGui.TextUnformatted(_profile.CharacterKeys[j]);
            float btnW = ImGui.GetFrameHeight();
            ImGui.SameLine(ImGui.GetContentRegionAvail().X - btnW);
            using (Plugin.PluginInterface.UiBuilder.IconFontFixedWidthHandle.Push())
            {
                if (ImGui.Button($"{FontAwesomeIcon.Trash.ToIconString()}##char_{j}"))
                    keyToRemove = j;
            }
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(Locs.Config_Remove);
            ImGui.Separator();
        }
        if (keyToRemove >= 0)
        {
            _profile.CharacterKeys.RemoveAt(keyToRemove);
            _configuration.Save();
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        ImGui.Text(Locs.Config_Plugins);
        ImGui.Spacing();

        DrawPluginList();
        ImGui.Spacing();
        ImGui.TextWrapped(Locs.Config_PluginsInfo);
        }

        DrawAddPluginPopup();



        DrawDeleteConfirmModal();
    }

    private void DrawPluginList()
    {
        var installed = _profileBridge.GetInstalledPlugins()
            .Where(p => !string.Equals(p.InternalName, Plugin.PluginInterface.InternalName ?? string.Empty, StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var toRemove = -1;
        var profilePluginsSorted = _profile.PluginInternalNames
            .Select(internalName => 
            {
                var match = installed.FirstOrDefault(p => p.InternalName == internalName);
                bool isMissing = match.InternalName == null;
                string displayName = isMissing ? $"{internalName} (?)" : match.DisplayName;
                if (!isMissing && match.IsDev)
                    displayName += " (DEV)";
                return (InternalName: internalName, DisplayName: displayName, IsMissing: isMissing);
            })
            .OrderBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        const float pluginLineHeight = 24f;
        for (int k = 0; k < profilePluginsSorted.Count; k++)
        {
            var (internalName, displayName, isMissing) = profilePluginsSorted[k];
            var idx = _profile.PluginInternalNames.IndexOf(internalName);
            var icon = _profileBridge.GetPluginIcon(internalName);
            if (icon != null)
            {
                ImGui.Image(icon.Handle, new Vector2(pluginLineHeight));
                ImGui.SameLine();
            }
            if (isMissing)
                ImGui.TextColored(new Vector4(1f, 0.5f, 0.5f, 1f), displayName);
            else
                ImGui.TextUnformatted(displayName);
            float btnW = ImGui.GetFrameHeight();
            ImGui.SameLine(ImGui.GetContentRegionAvail().X - btnW);
            using (Plugin.PluginInterface.UiBuilder.IconFontFixedWidthHandle.Push())
            {
                if (ImGui.Button($"{FontAwesomeIcon.Trash.ToIconString()}##plg_{idx}"))
                    toRemove = idx;
            }
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(Locs.Config_Remove);
            ImGui.Separator();
        }
        if (toRemove >= 0)
        {
            _profile.PluginInternalNames.RemoveAt(toRemove);
            _configuration.Save();
        }

        var available = installed.Where(p => !_profile.PluginInternalNames.Contains(p.InternalName)).ToList();
        if (available.Count > 0)
        {
            float avail = ImGui.GetContentRegionAvail().X;
            float btnSize = ImGui.GetFrameHeight();
            float spacing = 5f;
            float textW = ImGui.CalcTextSize(Locs.Config_AddPlugin).X;
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (avail - (btnSize + spacing + textW)) * 0.5f);
            if (ImGuiComponents.IconButton($"##addplg", FontAwesomeIcon.Plus))
            {
                _addPluginSearch = string.Empty;
                _addPluginAnchorPos = ImGui.GetItemRectMin();
                _addPluginAnchorHeight = ImGui.GetItemRectSize().Y;
                _addPluginModalOpen = true;
            }
            ImGui.SameLine();
            ImGuiHelpers.ScaledDummy(5);
            ImGui.SameLine();
            ImGui.Text(Locs.Config_AddPlugin);
        }
        else if (_profile.PluginInternalNames.Count == 0)
        {
            float avail = ImGui.GetContentRegionAvail().X;
            float textW = ImGui.CalcTextSize(Locs.Config_NoPlugins).X;
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (avail - textW) * 0.5f);
            ImGui.TextDisabled(Locs.Config_NoPlugins);
        }
    }

    private void DrawAddPluginPopup()
    {
        var size = new Vector2(400, 380);
        string fullId = Locs.AddPlugin_Title + "###CPSAddPlugin_" + _instanceId;
        ImGui.SetNextWindowSize(size, ImGuiCond.Always);
        ImGui.SetNextWindowSizeConstraints(size, size);
        if (_addPluginModalOpen)
        {
            var pos = new Vector2(_addPluginAnchorPos.X, _addPluginAnchorPos.Y - 4);
            ImGui.SetNextWindowPos(pos, ImGuiCond.Appearing, new Vector2(0f, 1f));
            ImGui.OpenPopup(fullId);
            _addPluginModalOpen = false;
        }
        if (ImGui.BeginPopup(fullId, ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar))
        {
            _addPluginPopupWasOpen = true;
            ImGui.Spacing();
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##addplg_search", Locs.AddPlugin_Search, ref _addPluginSearch, 128);
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            string searchVal = _addPluginSearch;
            var installed = _profileBridge.GetInstalledPlugins()
                .Where(p => !string.Equals(p.InternalName, Plugin.PluginInterface.InternalName ?? string.Empty, StringComparison.OrdinalIgnoreCase))
                .Where(p => !_profile.PluginInternalNames.Contains(p.InternalName))
                .Select(p => 
                {
                    string dName = p.DisplayName;
                    if (p.IsDev) dName += " (DEV)";
                    return (InternalName: p.InternalName, DisplayName: dName);
                })
                .Where(p => string.IsNullOrWhiteSpace(searchVal) ||
                           p.DisplayName.Contains(searchVal, StringComparison.OrdinalIgnoreCase) ||
                           p.InternalName.Contains(searchVal, StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            using (var child = ImRaii.Child("AddPluginList", new Vector2(-1, 260), true))
            {
                if (child)
                {
                    foreach (var (internalName, displayName) in installed)
                    {
                        if (ImGui.Selectable(displayName))
                        {
                            _profile.PluginInternalNames.Add(internalName);
                            _configuration.Save();
                            _addPluginModalOpen = false;
                            _addPluginPopupWasOpen = false;
                            ImGui.CloseCurrentPopup();
                        }
                    }
                    if (installed.Count == 0)
                        ImGui.TextDisabled("(Ninguno disponible o no coincide la búsqueda)");
                }
            }

            ImGui.Spacing();
            if (ImGui.Button(Locs.AddPlugin_Close, new Vector2(-1, 0)))
            {
                _addPluginModalOpen = false;
                _addPluginPopupWasOpen = false;
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }
        else
        {
            if (_addPluginPopupWasOpen)
            {
                _addPluginModalOpen = false;
                _addPluginPopupWasOpen = false;
            }
        }
    }

    private void DrawDeleteConfirmModal()
    {
        var center = ImGui.GetMainViewport().GetCenter();
        ImGui.SetNextWindowPos(center, ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));

        string popupId = Locs.DeleteConfirm_Title + "###CPSDeleteProfileModal_" + _instanceId;
        
        if (_deleteConfirmOpen)
        {
             ImGui.OpenPopup(popupId);
             _deleteConfirmOpen = false; // Lo reseteamos para no llamar a OpenPopup en cada frame
        }

        bool isOpen = true; // Para que la X cierre el modal si ImGui la provee
        if (ImGui.BeginPopupModal(popupId, ref isOpen, ImGuiWindowFlags.AlwaysAutoResize))
        {
            string message = _profile.CharacterKeys.Count == 0
                ? Locs.DeleteConfirm_MessageNoCharacters
                : Locs.DeleteConfirm_Message;
            ImGui.TextUnformatted(message.Replace("{0}", _profile.Name));
            ImGui.Spacing();
            if (_profile.CharacterKeys.Count > 0)
            {
                ImGui.Text(Locs.DeleteConfirm_CharactersUsing);
                using (var listChild = ImRaii.Child("DeleteConfirmChars", new Vector2(320, 120), true))
                {
                    if (listChild)
                    {
                        foreach (var key in _profile.CharacterKeys)
                            ImGui.TextUnformatted(key);
                    }
                }
            }
            ImGui.Spacing();
            if (ImGui.Button(Locs.DeleteConfirm_Cancel, new Vector2(140, 0)))
            {
                ImGui.CloseCurrentPopup();
            }
            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.6f, 0.2f, 0.2f, 1f));
            if (ImGui.Button(Locs.DeleteConfirm_Delete, new Vector2(140, 0)))
            {
                _configuration.Profiles.Remove(_profile);
                _configuration.Save();
                IsOpen = false;
                ImGui.CloseCurrentPopup();
            }
            ImGui.PopStyleColor();
            ImGui.EndPopup();
        }
        else if (!isOpen)
        {
            // El usuario cerró con la 'X' o ESC
            // Solo limpiar cosas si fuera necesario, el popup ya se está cerrando.
        }
    }
}
