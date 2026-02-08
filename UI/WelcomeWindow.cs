using System;
using System.Numerics;
using Dalamud.Interface.Windowing;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Dalamud.Bindings.ImGui;
using CharacterProfileSwitch;

namespace CharacterProfileSwitch.UI;

public class WelcomeWindow : Window
{
    private readonly Configuration _configuration;
    private readonly ConfigWindow _configWindow;
    private string _characterKey = string.Empty;

    public event Action? Closed;

    public WelcomeWindow(Configuration configuration, ConfigWindow configWindow,
        ProfileManagerBridge profileBridge, IDalamudPluginInterface pluginInterface, IPluginLog pluginLog)
        : base($"{Locs.PluginName} - {Locs.Welcome_Title}###CPSWelcome")
    {
        _configuration = configuration;
        _configWindow = configWindow;
        Size = new Vector2(480, 220);
        Flags = ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoResize;
    }

    public void SetCharacterKey(string key)
    {
        _characterKey = key;
    }

    public override void Draw()
    {
        using (ImRaii.PushIndent())
            ImGui.TextWrapped(Locs.Welcome_Intro);

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        if (ImGui.Button(Locs.Welcome_OpenConfig, new Vector2(-1, 0)))
        {
            _configWindow.IsOpen = true;
            IsOpen = false;
            _configuration.Save();
            Closed?.Invoke();
        }
    }
}
