using System.Numerics;
using Dalamud.Interface.Windowing;
using Dalamud.Bindings.ImGui;
using CharacterProfileSwitch;

namespace CharacterProfileSwitch.UI;

/// <summary>
/// Overlay que muestra "Se están aplicando los plugins..." mientras se aplica el perfil. IsOpen se controla desde Plugin.
/// </summary>
public class LoadingOverlayWindow : Window
{
    public LoadingOverlayWindow()
        : base("###CPSLoadingOverlay", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize
            | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoBackground
            | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoBringToFrontOnFocus)
    {
        RespectCloseHotkey = false;
    }

    public override void PreDraw()
    {
        var viewport = ImGui.GetMainViewport();
        Position = viewport.Pos;
        Size = viewport.Size;
        PositionCondition = ImGuiCond.Always;
        SizeCondition = ImGuiCond.Always;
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
