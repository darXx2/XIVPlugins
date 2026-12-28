using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Windowing;
using SubResend.Voyage;

namespace SubResend.Windows;

internal sealed class MainWindow : Window
{
    private const ImGuiTableFlags TableStyle = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp;

    private readonly IVoyageGame game;
    private readonly ResendRunner runner;
    private readonly Configuration config;
    private readonly Action<RunMode> start;
    private readonly Action stop;

    public MainWindow(IVoyageGame game, ResendRunner runner, Configuration config, Action<RunMode> start, Action stop)
        : base("SubResend###SubResendMain")
    {
        this.game = game;
        this.runner = runner;
        this.config = config;
        this.start = start;
        this.stop = stop;

        Size = new(560, 460);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new(480, 280), MaximumSize = new(float.MaxValue) };

        // The runner may press Escape to skip cutscenes, which must not close this window.
        RespectCloseHotkey = false;
    }

    public override void Draw()
    {
        var check = runner.CheckSupplies();

        if (game.IsInWorkshop) DrawSupplies(check);
        DrawButtons(check);
        DrawResults();
        if (game.IsInWorkshop) DrawSubs(game.GetSubs());
        if (ImGui.CollapsingHeader("Settings")) DrawSettings();
    }

    // ----- Supplies -----

    /// <summary>What the checked submersibles need now, what is in the inventory, and how long it lasts.</summary>
    private void DrawSupplies(SupplyCheck check)
    {
        if (!ImGui.BeginTable("supplies", 4, TableStyle)) return;

        ImGui.TableSetupColumn("Supplies");
        ImGui.TableSetupColumn("Needed now");
        ImGui.TableSetupColumn("You have");
        ImGui.TableSetupColumn("Status");
        ImGui.TableHeadersRow();

        DrawSupplyCells("Repair kits", "Magitek Repair Materials", $"{check.KitsNeeded}", check.KitsAvailable);
        DrawStock(check.KitsNeeded, check.KitsAvailable, check.KitRuns);

        DrawSupplyCells("Fuel", "Ceruleum Tanks", $"{check.FuelNeeded}", check.FuelAvailable);
        DrawStock(check.FuelNeeded, check.FuelAvailable, check.FuelRuns);

        var slotsNeeded = check.MaxSlotsNeeded == 0 ? "0" : $"up to {check.MaxSlotsNeeded}";
        DrawSupplyCells("Inventory slots", "Free slots for the items in the reports", slotsNeeded, check.FreeSlots);
        DrawSlots(check);

        ImGui.EndTable();
    }

    private static void DrawSupplyCells(string label, string tooltip, string needed, int available)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TextUnformatted(label);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(tooltip);
        ImGui.TableNextColumn();
        ImGui.TextUnformatted(needed);
        ImGui.TableNextColumn();
        ImGui.TextUnformatted($"{available}");
        ImGui.TableNextColumn();
    }

    private void DrawStock(int needed, int available, int? runs)
    {
        if (available < needed)
        {
            ImGui.TextColored(ImGuiColors.DalamudRed, $"{needed - available} missing");
            return;
        }

        var text = runs switch
        {
            null => "Enough",
            0 => "Not enough for a full run",
            1 => "Enough for 1 more run",
            SupplyForecast.MaxRuns => $"Enough for {SupplyForecast.MaxRuns}+ more runs",
            _ => $"Enough for {runs} more runs",
        };
        ImGui.TextColored(runs < config.LowStockRuns ? ImGuiColors.DalamudYellow : ImGuiColors.HealerGreen, text);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("One run sends every submersible once on its last route.");
    }

    private static void DrawSlots(SupplyCheck check)
    {
        if (check.FreeSlots >= check.MaxSlotsNeeded)
        {
            ImGui.TextColored(ImGuiColors.HealerGreen, "Enough");
        }
        else if (check.FreeSlots == 0)
        {
            ImGui.TextColored(ImGuiColors.DalamudRed, "Inventory full");
        }
        else
        {
            ImGui.TextColored(ImGuiColors.DalamudYellow, "Might not fit");
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Items that stack need fewer slots. If a report does not fit, the run stops there.");
        }
    }

    // ----- Buttons and results -----

    private void DrawButtons(SupplyCheck check)
    {
        var height = ImGui.GetFrameHeight() * 1.6f;
        ImGui.Spacing();

        if (runner.IsRunning)
        {
            if (ImGui.Button("Stop", new Vector2(-1, height))) stop();
        }
        else
        {
            var spacing = ImGui.GetStyle().ItemSpacing.X;
            var width = ImGui.GetContentRegionAvail().X - spacing;
            DrawRunButton("Collect, repair and resend", check.ReadyCount, check.ResendProblem, RunMode.Resend, new(width * 0.65f, height));
            ImGui.SameLine();
            DrawRunButton("Collect only", check.ReportCount, check.CollectProblem, RunMode.CollectOnly, new(width * 0.35f, height));
            if (check.ResendProblem != null) DrawColoredText(ImGuiColors.DalamudOrange, check.ResendProblem);
        }

        if (runner.Status.Length > 0) ImGui.TextWrapped(runner.Status);
        ImGui.Spacing();
    }

    private void DrawRunButton(string label, int count, string? problem, RunMode mode, Vector2 size)
    {
        ImGui.BeginDisabled(problem != null);
        if (ImGui.Button($"{label} ({count})###{mode}", size)) start(mode);
        ImGui.EndDisabled();
        if (problem != null && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(problem);
    }

    private void DrawResults()
    {
        foreach (var result in runner.Results)
        {
            DrawColoredText(result.Succeeded ? ImGuiColors.HealerGreen : ImGuiColors.DalamudOrange, $"{result.Name}: {result.Message}");
        }
    }

    // ----- Submersibles -----

    private void DrawSubs(IReadOnlyList<SubInfo> subs)
    {
        if (subs.Count == 0 || !ImGui.BeginTable("subs", 5, TableStyle)) return;

        ImGui.TableSetupColumn("Submersible");
        ImGui.TableSetupColumn("Voyage");
        ImGui.TableSetupColumn("Condition");
        ImGui.TableSetupColumn("Kits");
        ImGui.TableSetupColumn("Fuel");
        ImGui.TableHeadersRow();

        foreach (var sub in subs)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            DrawSelection(sub);
            ImGui.TableNextColumn();
            DrawVoyage(sub);
            ImGui.TableNextColumn();
            DrawCondition(sub);
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{sub.KitsNeeded}");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(sub.FuelCost?.ToString() ?? "?");
        }

        ImGui.EndTable();
    }

    /// <summary>The checkbox can only be used while the submersible is ready, and is checked by default.</summary>
    private void DrawSelection(SubInfo sub)
    {
        var isAvailable = runner.IsAvailable(sub);
        var isSelected = isAvailable && runner.IsSelected(sub);

        ImGui.BeginDisabled(!isAvailable || runner.IsRunning);
        if (ImGui.Checkbox($"{sub.Name}###select{sub.MenuIndex}", ref isSelected)) runner.SetSelected(sub, isSelected);
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip($"Rank {sub.Rank}");
    }

    private void DrawVoyage(SubInfo sub)
    {
        if (sub.ReturnTime == 0) ImGui.TextUnformatted("Docked");
        else if (runner.IsAvailable(sub)) ImGui.TextColored(ImGuiColors.HealerGreen, "Returned");
        else ImGui.TextUnformatted(ResendRunner.FormatTimeLeft(sub.ReturnTime - game.ServerTime));
    }

    /// <summary>Condition of the weakest part, with the wear of the current voyage already taken off.</summary>
    private static void DrawCondition(SubInfo sub)
    {
        var parts = sub.Parts.Where(x => x.ItemId != 0).ToList();
        if (parts.Count == 0)
        {
            ImGui.TextUnformatted("-");
            return;
        }

        var weakest = parts.Min(x => x.ExpectedCondition);
        if (weakest == 0) ImGui.TextColored(ImGuiColors.DalamudRed, "Needs repair");
        else ImGui.TextUnformatted($"{Math.Max(1, weakest * 100 / SubPart.FullCondition)}%");
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Weakest part, after the current voyage");
    }

    private static void DrawColoredText(Vector4 color, string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    // ----- Settings -----

    private void DrawSettings()
    {
        var changed = false;

        var openWithPanel = config.OpenWithPanel;
        if (ImGui.Checkbox("Open this window with the voyage control panel", ref openWithPanel))
        {
            config.OpenWithPanel = openWithPanel;
            changed = true;
        }

        var autoStart = config.AutoStart;
        if (ImGui.Checkbox("Start by itself when I open the panel (hold Shift to prevent)", ref autoStart))
        {
            config.AutoStart = autoStart;
            changed = true;
        }

        var includeDocked = config.IncludeDocked;
        if (ImGui.Checkbox("Also send docked submersibles on their last voyage", ref includeDocked))
        {
            config.IncludeDocked = includeDocked;
            changed = true;
        }

        var skipCutscene = config.SkipCutscene;
        if (ImGui.Checkbox("Skip the departure cutscene", ref skipCutscene))
        {
            config.SkipCutscene = skipCutscene;
            changed = true;
        }

        if (config.SkipCutscene && !game.HasFastCutsceneSkip)
        {
            DrawColoredText(ImGuiColors.DalamudYellow, "The fast skip does not fit this game version. Using the slower Escape key instead.");
        }

        var closeWhenDone = config.CloseWhenDone;
        if (ImGui.Checkbox("Close the panel when done", ref closeWhenDone))
        {
            config.CloseWhenDone = closeWhenDone;
            changed = true;
        }

        var lowStockRuns = config.LowStockRuns;
        ImGui.SetNextItemWidth(160);
        if (ImGui.SliderInt("Mark supplies as low below this many runs", ref lowStockRuns, 1, 20))
        {
            config.LowStockRuns = Math.Clamp(lowStockRuns, 1, 20);
            changed = true;
        }

        var delay = config.ActionDelayMs;
        ImGui.SetNextItemWidth(160);
        if (ImGui.SliderInt("Delay before each click (ms)", ref delay, 100, 2000))
        {
            config.ActionDelayMs = Math.Clamp(delay, 100, 2000);
            changed = true;
        }

        if (changed) config.Save();
    }
}
