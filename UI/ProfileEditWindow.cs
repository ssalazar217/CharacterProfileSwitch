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

public class ProfileEditWindow : Window
{
    [ThreadStatic]
    private static string? _nextWindowId;

    private readonly Configuration _configuration;
    private readonly ProfileManagerBridge _profileBridge;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly IPlayerState _playerState;
    private readonly IObjectTable _objectTable;
    private readonly CharacterProfile _profile;
    private readonly string _instanceId;
    /// <summary>InternalName del plugin CPS para excluirlo del listado (no puede activar/desactivar a sí mismo).</summary>
    private readonly string _selfPluginInternalName;

    /// <summary>Perfil que se está editando (referencia para reutilizar ventana o comprobar igualdad).</summary>
    public CharacterProfile Profile => _profile;

    private string _addPluginSearch = string.Empty;
    private bool _addPluginModalOpen;
    private bool _addPluginPopupWasOpen; // Para no cerrar el flag hasta que el popup haya llegado a abrirse (OpenPopup → BeginPopup true al frame siguiente)
    private Vector2 _addPluginAnchorPos;
    private float _addPluginAnchorHeight;
    private bool _deleteConfirmOpen;

    public ProfileEditWindow(Configuration configuration, ProfileManagerBridge profileBridge,
        IDalamudPluginInterface pluginInterface, IPlayerState? playerState, IObjectTable? objectTable,
        CharacterProfile profile, string? selfPluginInternalName = null, Vector2? savedSize = null)
        : base($"Editar: {profile.Name}###CPSEdit_{(_nextWindowId = Guid.NewGuid().ToString("N")[..12])}")
    {
        _configuration = configuration;
        _profileBridge = profileBridge;
        _pluginInterface = pluginInterface;
        _playerState = playerState ?? null!;
        _objectTable = objectTable ?? null!;
        _profile = profile;
        _instanceId = _nextWindowId ?? Guid.NewGuid().ToString("N")[..12];
        _selfPluginInternalName = selfPluginInternalName ?? string.Empty;
        const float minSize = 400f;
        if (savedSize.HasValue && savedSize.Value.X >= minSize && savedSize.Value.Y >= minSize)
        {
            Size = savedSize.Value;
            SizeCondition = ImGuiCond.Once;
        }
        else
        {
            Size = new Vector2(420, 420);
            SizeCondition = ImGuiCond.FirstUseEver;
        }
        // Evitar que la ventana se encoja (como en Dalamud: restricción de tamaño mínimo)
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(400, 400),
            MaximumSize = new Vector2(2000, 2000)
        };
    }

    public override void Draw()
    {
        WindowName = $"Editar: {_profile.Name}###CPSEdit_{_instanceId}";

        using (var child = ImRaii.Child("ProfileEditScroll", new Vector2(-1, -1), true))
        {
        if (!child) return;

        // Cabecera: nombre del perfil + papelera al lado (sin botón exportar ni regresar)
        var name = _profile.Name;
        ImGui.SetNextItemWidth(200);
        if (ImGui.InputText($"##profileName", ref name, 128))
        {
            _profile.Name = name;
            _configuration.Save();
        }
        ImGui.SameLine();
        using (_pluginInterface.UiBuilder.IconFontFixedWidthHandle.Push())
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
            using (_pluginInterface.UiBuilder.IconFontFixedWidthHandle.Push())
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
        // Los personajes se consideran activos cuando se activa el perfil en el listado de perfiles (no se añaden aquí)

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        ImGui.Text(Locs.Config_Plugins);
        ImGui.Spacing();

        DrawPluginList();
        ImGui.Spacing();
        ImGui.TextWrapped(Locs.Config_PluginsInfo);
        }
        // Cierre Child para que los popups se dibujen al nivel de la ventana (mismo ID stack que OpenPopup)

        DrawAddPluginPopup();

        // Persistir tamaño si el usuario redimensionó la ventana
        if (!ImGui.IsWindowCollapsed())
        {
            var sz = ImGui.GetWindowSize();
            const float minSize = 400f;
            if (sz.X >= minSize && sz.Y >= minSize && (Math.Abs(_configuration.ProfileEditWindowSizeX - sz.X) > 0.5f || Math.Abs(_configuration.ProfileEditWindowSizeY - sz.Y) > 0.5f))
            {
                _configuration.ProfileEditWindowSizeX = sz.X;
                _configuration.ProfileEditWindowSizeY = sz.Y;
                _configuration.Save();
            }
        }

        DrawDeleteConfirmModal();
    }

    private void DrawPluginList()
    {
        var installed = _profileBridge.GetInstalledPlugins()
            .Where(p => !string.Equals(p.InternalName, _selfPluginInternalName, StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var toRemove = -1;
        var profilePluginsSorted = _profile.PluginInternalNames
            .Select(internalName => (InternalName: internalName, DisplayName: installed.FirstOrDefault(p => p.InternalName == internalName).DisplayName ?? internalName))
            .OrderBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        const float pluginLineHeight = 24f;
        for (int k = 0; k < profilePluginsSorted.Count; k++)
        {
            var (internalName, displayName) = profilePluginsSorted[k];
            var idx = _profile.PluginInternalNames.IndexOf(internalName);
            var icon = _profileBridge.GetPluginIcon(internalName);
            if (icon != null)
            {
                ImGui.Image(icon.Handle, new Vector2(pluginLineHeight));
                ImGui.SameLine();
            }
            ImGui.TextUnformatted(displayName);
            float btnW = ImGui.GetFrameHeight();
            ImGui.SameLine(ImGui.GetContentRegionAvail().X - btnW);
            using (_pluginInterface.UiBuilder.IconFontFixedWidthHandle.Push())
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
            float spacing = 5 * ImGuiHelpers.GlobalScale;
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
        float scale = ImGuiHelpers.GlobalScale;
        var size = new Vector2(400 * scale, 380 * scale);
        string fullId = Locs.AddPlugin_Title + "###CPSAddPlugin_" + _instanceId;
        // Tamaño fijo cada frame para evitar que la ventana se encoja
        ImGui.SetNextWindowSize(size, ImGuiCond.Always);
        ImGui.SetNextWindowSizeConstraints(size, size);
        // OpenPopup y BeginPopup en el mismo nivel del ID stack; posición solo al abrir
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
                .Where(p => !string.Equals(p.InternalName, _selfPluginInternalName, StringComparison.OrdinalIgnoreCase))
                .Where(p => !_profile.PluginInternalNames.Contains(p.InternalName))
                .Where(p => string.IsNullOrWhiteSpace(searchVal) ||
                           p.DisplayName.Contains(searchVal, StringComparison.OrdinalIgnoreCase) ||
                           p.InternalName.Contains(searchVal, StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            using (var child = ImRaii.Child("AddPluginList", new Vector2(-1, 260 * scale), true))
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
            // Solo cerrar el flag si el popup ya había llegado a abrirse (evita que OpenPopup no llegue a mostrarse)
            if (_addPluginPopupWasOpen)
            {
                _addPluginModalOpen = false;
                _addPluginPopupWasOpen = false;
            }
        }
    }

    private void DrawDeleteConfirmModal()
    {
        if (!_deleteConfirmOpen) return;

        var center = ImGui.GetMainViewport().GetCenter();
        ImGui.SetNextWindowPos(center, ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));

        string popupId = "###CPSDeleteProfileModal_" + _instanceId;
        if (ImGui.BeginPopupModal(Locs.DeleteConfirm_Title + popupId, ref _deleteConfirmOpen, ImGuiWindowFlags.AlwaysAutoResize))
        {
            string message = _profile.CharacterKeys.Count == 0
                ? Locs.DeleteConfirm_MessageNoCharacters
                : Locs.DeleteConfirm_Message;
            ImGui.TextUnformatted(message.Replace("{0}", _profile.Name));
            ImGui.Spacing();
            if (_profile.CharacterKeys.Count > 0)
            {
                ImGui.Text(Locs.DeleteConfirm_CharactersUsing);
                float scale = ImGuiHelpers.GlobalScale;
                using (var listChild = ImRaii.Child("DeleteConfirmChars", new Vector2(320 * scale, 120 * scale), true))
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
                _deleteConfirmOpen = false;
                ImGui.CloseCurrentPopup();
            }
            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.6f, 0.2f, 0.2f, 1f));
            if (ImGui.Button(Locs.DeleteConfirm_Delete, new Vector2(140, 0)))
            {
                _configuration.Profiles.Remove(_profile);
                _configuration.Save();
                _deleteConfirmOpen = false;
                IsOpen = false;
                ImGui.CloseCurrentPopup();
            }
            ImGui.PopStyleColor();
            ImGui.EndPopup();
        }
        else
            _deleteConfirmOpen = false;
    }
}
