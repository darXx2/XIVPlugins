using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using Lumina.Text.ReadOnly;
using ClientFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace SubResend.Voyage;

/// <summary>
/// Reads the workshop from game memory and clicks through the voyage windows.
/// Clicks go through the same window callbacks that the real buttons use.
/// </summary>
internal sealed unsafe class VoyageGame : IVoyageGame, IDisposable
{
    private const uint RepairMaterialItem = 10373;
    private const uint CeruleumTankItem = 10155;
    private const int MaxSubs = 4;
    private const int PartsPerSub = 4;
    private const int InventorySlotsPerSub = 5;
    private const int CurrentSubPointer = 4;
    private const float PanelReach = 4.5f;
    private const int EscapeIntervalMs = 700;

    private readonly IDalamudPluginInterface pluginInterface;
    private readonly IGameGui gameGui;
    private readonly ICondition condition;
    private readonly IObjectTable objects;
    private readonly ITargetManager targets;
    private readonly IToastGui toasts;
    private readonly CutsceneSkipper cutsceneSkipper;
    private readonly GameText text;
    private readonly ExcelSheet<SubmarinePart> partSheet;
    private readonly ExcelSheet<SubmarineExploration> sectorSheet;

    private GameError lastError;
    private long nextEscapeAt;

    public VoyageGame(
        IDalamudPluginInterface pluginInterface, IGameGui gameGui, ICondition condition, IObjectTable objects,
        ITargetManager targets, IToastGui toasts, IDataManager data, CutsceneSkipper cutsceneSkipper)
    {
        this.pluginInterface = pluginInterface;
        this.gameGui = gameGui;
        this.condition = condition;
        this.objects = objects;
        this.targets = targets;
        this.toasts = toasts;
        this.cutsceneSkipper = cutsceneSkipper;
        text = new GameText(data);
        partSheet = data.GetExcelSheet<SubmarinePart>();
        sectorSheet = data.GetExcelSheet<SubmarineExploration>();
        toasts.ErrorToast += OnErrorToast;
    }

    public void Dispose() => toasts.ErrorToast -= OnErrorToast;

    // ----- State -----

    public bool IsInWorkshop => Workshop != null;

    public bool IsOccupied => condition[ConditionFlag.OccupiedInEvent] || condition[ConditionFlag.OccupiedInQuestEvent];

    public bool IsInCutscene => condition[ConditionFlag.OccupiedInCutSceneEvent] || condition[ConditionFlag.WatchingCutscene78];

    public long ServerTime => ClientFramework.GetServerTime();

    public int RepairMaterialCount => CountItem(RepairMaterialItem);

    public int FuelCount => CountItem(CeruleumTankItem);

    public int FreeInventorySlots
    {
        get
        {
            var inventory = InventoryManager.Instance();
            return inventory == null ? 0 : (int)inventory->GetEmptySlotsInBag();
        }
    }

    private static WorkshopTerritory* Workshop
    {
        get
        {
            var housing = HousingManager.Instance();
            return housing == null ? null : housing->WorkshopTerritory;
        }
    }

    public string? CurrentSubName
    {
        get
        {
            if (Workshop == null) return null;
            var current = Workshop->Submersible.DataPointers[CurrentSubPointer].Value;
            return current == null ? null : current->NameString;
        }
    }

    public IReadOnlyList<SubInfo> GetSubs()
    {
        var workshop = Workshop;
        if (workshop == null) return [];

        var subs = new List<SubInfo>(MaxSubs);
        for (var i = 0; i < MaxSubs; i++)
        {
            // These pointers are in menu order, unlike the data they point to.
            var sub = workshop->Submersible.DataPointers[i].Value;
            if (sub == null) continue;

            var name = sub->NameString;
            if (name.Length == 0) continue;

            var route = GetRoute(sub);
            int? fuelCost = route.Count == 0 ? null : route.Sum(x => x.CeruleumTankReq);
            subs.Add(new(i, name, sub->RankId, sub->ReturnTime, fuelCost, route.Count, GetParts(workshop, sub, name, route)));
        }

        return subs;
    }

    /// <summary>The sectors of the current voyage, or of the last one when the submersible is docked.</summary>
    private List<SubmarineExploration> GetRoute(HousingWorkshopSubmersibleSubData* sub)
    {
        var route = new List<SubmarineExploration>();
        foreach (var point in sub->CurrentExplorationPoints)
        {
            if (point != 0 && sectorSheet.TryGetRow(point, out var sector)) route.Add(sector);
        }

        return route;
    }

    private SubPart[] GetParts(
        WorkshopTerritory* workshop, HousingWorkshopSubmersibleSubData* sub, string name, List<SubmarineExploration> route)
    {
        var inventory = InventoryManager.Instance();
        var container = inventory == null ? null : inventory->GetInventoryContainer(InventoryType.HousingInteriorPlacedItems2);
        if (container == null) return [];

        // Components are stored in data order, five slots per submersible.
        var dataIndex = -1;
        for (var i = 0; i < MaxSubs; i++)
        {
            if (workshop->Submersible.Data[i].NameString == name) dataIndex = i;
        }

        if (dataIndex < 0) return [];

        ReadOnlySpan<ushort> partIds = [sub->HullId, sub->SternId, sub->BowId, sub->BridgeId];
        var parts = new SubPart[PartsPerSub];
        for (var slot = 0; slot < PartsPerSub; slot++)
        {
            var item = container->GetInventorySlot(dataIndex * InventorySlotsPerSub + slot);
            var hasPart = partSheet.TryGetRow(partIds[slot], out var part);
            var cost = hasPart ? part.RepairMaterials : 0;
            var wear = hasPart ? route.Sum(x => GetWear(x, part)) : 0;
            var isPending = sub->ReturnTime != 0;
            parts[slot] = item == null
                ? new(slot, 0, 0, cost, wear, isPending)
                : new(slot, item->ItemId, item->Condition, cost, wear, isPending);
        }

        return parts;
    }

    /// <summary>Condition one part loses in one sector. Formula found by the community, also used by SubmarineTracker.</summary>
    private static int GetWear(SubmarineExploration sector, SubmarinePart part) => (335 + sector.RankReq - part.Rank) * 7;

    private static int CountItem(uint itemId)
    {
        var inventory = InventoryManager.Instance();
        return inventory == null ? 0 : inventory->GetInventoryItemCount(itemId);
    }

    // ----- Voyage control panel -----

    public bool IsPanelInReach => FindPanel() != null;

    private IGameObject? FindPanel()
    {
        if (objects.LocalPlayer is not { } player) return null;
        return objects
            .Where(x => x.IsTargetable && string.Equals(GameText.Clean(x.Name.TextValue), text.PanelName, StringComparison.OrdinalIgnoreCase))
            .Where(x => Vector3.Distance(x.Position, player.Position) <= PanelReach)
            .MinBy(x => Vector3.Distance(x.Position, player.Position));
    }

    public bool InteractWithPanel()
    {
        if (IsOccupied || FindPanel() is not { } panel) return false;
        targets.Target = panel;
        TargetSystem.Instance()->InteractWithObject((GameObject*)panel.Address, false);
        return true;
    }

    // ----- List menus -----

    public PanelMenu Menu
    {
        get
        {
            var addon = GetReady<AddonSelectString>("SelectString");
            if (addon == null) return PanelMenu.Closed;
            if (HasCutscenePrompt(&addon->AtkUnitBase)) return PanelMenu.CutsceneSkip;

            var entries = ReadEntries(addon);
            if (entries.Any(x => text.IsEntry(MenuEntry.SubmersibleManagement, x))) return PanelMenu.Root;
            if (entries.Any(x => text.IsEntry(MenuEntry.RepairComponents, x))) return PanelMenu.SubActions;

            var subs = GetSubs();
            return subs.Count > 0 && subs.All(x => IsSubEntry(entries, x)) ? PanelMenu.SubList : PanelMenu.Unknown;
        }
    }

    public bool HasEntry(MenuEntry entry)
    {
        var addon = GetReady<AddonSelectString>("SelectString");
        return addon != null && ReadEntries(addon).Any(x => text.IsEntry(entry, x));
    }

    public bool Select(MenuEntry entry)
    {
        var addon = GetReady<AddonSelectString>("SelectString");
        if (addon == null) return false;

        var index = ReadEntries(addon).FindIndex(x => text.IsEntry(entry, x));
        if (index < 0) return false;
        Fire(&addon->AtkUnitBase, Int(index));
        return true;
    }

    public bool SelectSub(SubInfo sub)
    {
        var addon = GetReady<AddonSelectString>("SelectString");
        if (addon == null || !IsSubEntry(ReadEntries(addon), sub)) return false;
        Fire(&addon->AtkUnitBase, Int(sub.MenuIndex));
        return true;
    }

    private static bool IsSubEntry(List<string> entries, SubInfo sub)
        => sub.MenuIndex < entries.Count && entries[sub.MenuIndex].Contains(GameText.Clean(sub.Name), StringComparison.Ordinal);

    private static List<string> ReadEntries(AddonSelectString* addon)
    {
        ref var popup = ref addon->PopupMenu;
        var entries = new List<string>(popup.EntryCount);
        for (var i = 0; i < popup.EntryCount; i++)
        {
            entries.Add(CleanText(popup.EntryNames[i].AsSpan()));
        }

        return entries;
    }

    // ----- Voyage report -----

    public bool IsReportOpen => GetReady<AtkUnitBase>("AirShipExplorationResult") != null;

    public bool CloseReport() => FireOn("AirShipExplorationResult", Int(0));

    public bool Redeploy()
    {
        var addon = GetReady<AddonAirShipExplorationResult>("AirShipExplorationResult");

        // The button stays disabled until the report has finished its animation.
        if (addon == null || addon->RedeployButton == null || !addon->RedeployButton->IsEnabled) return false;
        Fire(&addon->AtkUnitBase, Int(1));
        return true;
    }

    // ----- Deployment window -----

    public bool IsDeployOpen => GetReady<AtkUnitBase>("AirShipExplorationDetail") != null;

    public bool Deploy() => FireOn("AirShipExplorationDetail", Int(0));

    public bool CancelDeploy() => FireOn("AirShipExplorationDetail", Int(-1));

    public (int Needed, int Available)? DeployFuel => ReadDeployPair(1);

    public (int Needed, int Available)? DeployDistance => ReadDeployPair(2);

    /// <summary>Reads a "needed/available" text from the deployment window.</summary>
    private (int Needed, int Available)? ReadDeployPair(int valueIndex)
    {
        var addon = GetReady<AtkUnitBase>("AirShipExplorationDetail");
        if (addon == null || addon->AtkValuesCount <= valueIndex) return null;

        ref var value = ref addon->AtkValues[valueIndex];
        var isText = value.Type is AtkValueType.String or AtkValueType.ManagedString or AtkValueType.ConstString;
        if (!isText || !value.String.HasValue) return null;

        var parts = CleanText(value.String.AsSpan()).Split('/');
        return parts.Length == 2 && ParseDigits(parts[0]) is { } needed && ParseDigits(parts[1]) is { } available
            ? (needed, available)
            : null;
    }

    private static int? ParseDigits(string value)
        => int.TryParse(string.Concat(value.Where(char.IsAsciiDigit)), out var number) ? number : null;

    // ----- Repair -----

    private AtkUnitBase* RepairWindow
    {
        get
        {
            var addon = GetReady<AtkUnitBase>("CompanyCraftSupply");
            return addon != null ? addon : GetReady<AtkUnitBase>("AirShipPartsMenu");
        }
    }

    public bool IsRepairOpen => RepairWindow != null;

    public bool RequestRepair(int slot)
    {
        var addon = RepairWindow;
        if (addon == null || IsRepairConfirmOpen) return false;
        Fire(addon, Int(3), default, Int(slot), default, default, default);
        return true;
    }

    public bool CloseRepair()
    {
        var addon = RepairWindow;
        if (addon == null) return false;
        Fire(addon, Int(5));
        return true;
    }

    public bool IsRepairConfirmOpen => RepairConfirm != null;

    public bool AnswerRepairConfirm(bool yes)
    {
        var addon = RepairConfirm;
        if (addon == null) return false;
        Fire(&addon->AtkUnitBase, Int(yes ? 0 : 1));
        return true;
    }

    /// <summary>The yes/no window, but only while it asks about repairing a vessel component.</summary>
    private AddonSelectYesno* RepairConfirm
    {
        get
        {
            var addon = GetReady<AddonSelectYesno>("SelectYesno");
            if (addon == null || addon->PromptText == null) return null;
            return text.IsRepairConfirm(CleanText(addon->PromptText->NodeText.AsSpan())) ? addon : null;
        }
    }

    // ----- Cutscene -----

    public bool HasFastCutsceneSkip => cutsceneSkipper.IsAvailable;

    public void RequestCutsceneSkip()
    {
        if (cutsceneSkipper.IsAvailable)
        {
            cutsceneSkipper.Request();
        }
        else if (Environment.TickCount64 >= nextEscapeAt)
        {
            nextEscapeAt = Environment.TickCount64 + EscapeIntervalMs;
            PressEscape();
        }
    }

    public bool ConfirmCutsceneSkip() => Menu == PanelMenu.CutsceneSkip && FireOn("SelectString", Int(0));

    private bool HasCutscenePrompt(AtkUnitBase* addon)
    {
        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node == null || node->Type != NodeType.Text) continue;
            if (text.IsCutscenePrompt(CleanText(((AtkTextNode*)node)->NodeText.AsSpan()))) return true;
        }

        return false;
    }

    private void PressEscape()
    {
        const uint keyDown = 0x0100;
        const uint keyUp = 0x0101;
        const nint escape = 0x1B;

        // The lower half of lParam is the repeat count, the upper half holds the scan code and the key state.
        PostMessage(pluginInterface.UiBuilder.WindowHandlePtr, keyDown, escape, 0x00010001);
        PostMessage(pluginInterface.UiBuilder.WindowHandlePtr, keyUp, escape, unchecked((nint)0xC0010001));
    }

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);

    // ----- Errors -----

    private void OnErrorToast(ref SeString message, ref bool isHandled)
    {
        var error = text.GetError(GameText.Clean(message.TextValue));
        if (error != GameError.None) lastError = error;
    }

    public GameError TakeError()
    {
        var error = lastError;
        lastError = GameError.None;
        return error;
    }

    // ----- Window helpers -----

    /// <summary>Returns the window only once it is visible and fully loaded, otherwise null.</summary>
    private T* GetReady<T>(string name) where T : unmanaged
    {
        var addon = (AtkUnitBase*)gameGui.GetAddonByName(name).Address;
        return addon != null && addon->IsVisible && addon->UldManager.LoadedState == AtkLoadState.Loaded && addon->IsFullyLoaded()
            ? (T*)addon
            : null;
    }

    private bool FireOn(string name, AtkValue value)
    {
        var addon = GetReady<AtkUnitBase>(name);
        if (addon == null) return false;
        Fire(addon, value);
        return true;
    }

    private static void Fire(AtkUnitBase* addon, params ReadOnlySpan<AtkValue> values)
    {
        fixed (AtkValue* pointer = values)
        {
            addon->FireCallback((uint)values.Length, pointer, true);
        }
    }

    private static AtkValue Int(int value) => new() { Type = AtkValueType.Int, Int = value };

    private static string CleanText(ReadOnlySpan<byte> bytes) => GameText.Clean(new ReadOnlySeStringSpan(bytes).ExtractText());
}
