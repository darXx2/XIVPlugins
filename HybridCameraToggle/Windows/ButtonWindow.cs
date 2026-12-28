using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;

namespace HybridCameraToggle.Windows;

/// <summary>The floating button. Dalamud remembers where it was dragged to.</summary>
internal sealed class ButtonWindow : Window
{
    private static readonly Vector4 Background = new(0.09f, 0.07f, 0.06f, 0.85f);
    private static readonly Vector4 Border = new(0.48f, 0.35f, 0.17f, 1f);
    private static readonly Vector4 HoveredBorder = new(0.86f, 0.70f, 0.42f, 1f);
    private static readonly Vector4 On = new(0.59f, 0.80f, 0.35f, 1f);
    private static readonly Vector4 Off = new(0.60f, 0.58f, 0.55f, 1f);

    private readonly Configuration config;
    private readonly Func<bool> isAvailable;
    private readonly Action toggle;
    private readonly Action openSettings;

    private bool wasDragged;
    private Vector2 normalPadding;

    public ButtonWindow(Configuration config, Func<bool> isAvailable, Action toggle, Action openSettings)
        : base("###HybridCameraToggleButton")
    {
        this.config = config;
        this.isAvailable = isAvailable;
        this.toggle = toggle;
        this.openSettings = openSettings;

        Flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoNav
              | ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.AlwaysAutoResize;
        ForceMainWindow = true;
        RespectCloseHotkey = false;
        DisableWindowSounds = true;
        DisableFadeInFadeOut = true;
    }

    // Set on every frame, so nothing but the setting can close the button.
    public override void PreOpenCheck() => IsOpen = config.ShowButton;

    public override bool DrawConditions() => isAvailable();

    public override void PreDraw()
    {
        // Left of the minimap in the default layout, until it is dragged for the first time.
        Position = new Vector2(ImGuiHelpers.MainViewport.Size.X - (400 * ImGuiHelpers.GlobalScale), 50 * ImGuiHelpers.GlobalScale);
        PositionCondition = ImGuiCond.FirstUseEver;

        normalPadding = ImGui.GetStyle().WindowPadding;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
    }

    public override void PostDraw() => ImGui.PopStyleVar(2);

    public override void Draw()
    {
        var size = config.ButtonSize * ImGuiHelpers.GlobalScale;
        var clicked = ImGui.InvisibleButton("toggle", new Vector2(size));
        var hovered = ImGui.IsItemHovered();

        if (ImGui.IsItemActivated()) wasDragged = false;
        if (ImGui.IsItemActive() && !config.LockButton && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
        {
            wasDragged = true;
            ImGui.SetWindowPos(ImGui.GetWindowPos() + ImGui.GetIO().MouseDelta);
        }

        DrawIcon(ImGui.GetItemRectMin(), size, hovered);

        if (clicked && !wasDragged) toggle();
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right)) openSettings();
        if (hovered && !ImGui.IsItemActive()) DrawTooltip();
    }

    private void DrawTooltip()
    {
        var (now, next) = config.TurnedOn ? ("on", "off") : ("off", "on");
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, normalPadding);
        ImGui.SetTooltip($"Hybrid Camera is {now}\nLeft click: turn {next}\nRight click: settings{(config.LockButton ? string.Empty : "\nDrag: move")}");
        ImGui.PopStyleVar();
    }

    /// <summary>Draws a camera from simple shapes, so it stays sharp at every size.</summary>
    private void DrawIcon(Vector2 min, float size, bool hovered)
    {
        var list = ImGui.GetWindowDrawList();
        var max = min + new Vector2(size);
        var background = ImGui.GetColorU32(Background);
        var color = ImGui.GetColorU32(config.TurnedOn ? On : Off);

        // Positions are fractions of the button, measured from its center.
        Vector2 At(float x, float y) => min + (new Vector2(0.5f + x, 0.5f + y) * size);

        list.AddRectFilled(min, max, background, size * 0.2f);
        list.AddRectFilled(At(-0.11f, -0.24f), At(0.11f, -0.08f), color, size * 0.04f);
        list.AddRectFilled(At(-0.28f, -0.16f), At(0.28f, 0.23f), color, size * 0.07f);
        list.AddCircleFilled(At(0f, 0.035f), size * 0.13f, ImGui.GetColorU32(Background with { W = 1f }));
        list.AddCircleFilled(At(0f, 0.035f), size * 0.07f, color);

        if (!config.TurnedOn)
        {
            list.AddLine(At(-0.28f, 0.29f), At(0.28f, -0.29f), ImGui.GetColorU32(Background with { W = 1f }), size * 0.15f);
            list.AddLine(At(-0.28f, 0.29f), At(0.28f, -0.29f), color, size * 0.06f);
        }

        var line = MathF.Max(1f, size * 0.04f);
        var inset = new Vector2(line / 2);
        list.AddRect(min + inset, max - inset, ImGui.GetColorU32(hovered ? HoveredBorder : Border), size * 0.2f, ImDrawFlags.None, line);
    }
}
