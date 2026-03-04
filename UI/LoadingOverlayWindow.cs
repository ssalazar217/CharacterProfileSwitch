using System.Numerics;
using Dalamud.Interface.Windowing;
using Dalamud.Bindings.ImGui;
using CharacterProfileSwitch;

namespace CharacterProfileSwitch.UI;

public class LoadingOverlayWindow : Window
{
    public LoadingOverlayWindow()
        : base("###CPSLoadingOverlay", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize
            | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoBackground
            | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoBringToFrontOnFocus)
    {
        RespectCloseHotkey = false;
        ForceMainWindow = true;
    }

    public override void Draw()
    {
        var winSize = ImGui.GetWindowSize();
        var text = Locs.Loading_Applying;
        var textSize = ImGui.CalcTextSize(text);
        ImGui.SetCursorPos(new Vector2(winSize.X * 0.5f - textSize.X * 0.5f, winSize.Y * 0.5f - textSize.Y * 0.5f));
        ImGui.TextUnformatted(text);
    }
}
