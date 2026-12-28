using System;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;

namespace HybridCameraToggle.Windows;

internal sealed class SettingsWindow : Window
{
    private const int MinButtonSize = 16;
    private const int MaxButtonSize = 96;

    private readonly Configuration config;
    private readonly Action save;

    public SettingsWindow(Configuration config, Action save)
        : base("Hybrid Camera Toggle###HybridCameraToggleSettings", ImGuiWindowFlags.AlwaysAutoResize)
    {
        this.config = config;
        this.save = save;
    }

    public override void Draw()
    {
        Checkbox("Show the floating button", config.ShowButton, x => config.ShowButton = x);

        ImGui.BeginDisabled(!config.ShowButton);
        Checkbox("Lock its position", config.LockButton, x => config.LockButton = x);

        var size = config.ButtonSize;
        ImGui.SetNextItemWidth(200 * ImGuiHelpers.GlobalScale);
        if (ImGui.SliderInt("Button size", ref size, MinButtonSize, MaxButtonSize, "%d px", ImGuiSliderFlags.AlwaysClamp)) config.ButtonSize = size;
        if (ImGui.IsItemDeactivatedAfterEdit()) save();
        ImGui.EndDisabled();

        Checkbox("Show the text in the server info bar", config.ShowInInfoBar, x => config.ShowInInfoBar = x);

        ImGui.Separator();
        ImGui.TextDisabled("/hcam turns Hybrid Camera on or off, also in a macro.");
    }

    private void Checkbox(string label, bool value, Action<bool> set)
    {
        if (!ImGui.Checkbox(label, ref value)) return;
        set(value);
        save();
    }
}
