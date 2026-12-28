using System;
using System.Collections.Generic;
using System.Linq;

namespace SubResend.Voyage;

/// <summary>Which of the voyage control panel's list menus is open.</summary>
public enum PanelMenu
{
    /// <summary>No list menu is open.</summary>
    Closed,

    /// <summary>A list menu is open, but not one this plugin knows.</summary>
    Unknown,

    /// <summary>Airship Management / Submersible Management / Cancel.</summary>
    Root,

    /// <summary>The list of submersibles.</summary>
    SubList,

    /// <summary>The actions of one submersible: deploy, previous log, change components, repair, quit.</summary>
    SubActions,

    /// <summary>"Skip cutscene?"</summary>
    CutsceneSkip,
}

/// <summary>Menu entries the plugin clicks. Their text comes from the game's own data, so any client language works.</summary>
public enum MenuEntry
{
    SubmersibleManagement,
    ViewPreviousLog,
    RepairComponents,
    QuitSubActions,
    QuitSubList,
    CancelRoot,
}

/// <summary>Error messages from the game that change what happens next.</summary>
public enum GameError
{
    None,
    NotAuthorized,
    InventoryFull,
    MissingRepairMaterials,
}

/// <param name="Slot">0 hull, 1 stern, 2 bow, 3 bridge.</param>
/// <param name="Condition">Raw condition: 0 is broken, 30000 is 100%.</param>
/// <param name="RepairCost">Magitek Repair Materials needed to repair the part.</param>
/// <param name="VoyageWear">Condition one voyage on the current route takes off.</param>
/// <param name="IsWearPending">Whether the current voyage has not been taken off yet. The game does that when the report is collected.</param>
public readonly record struct SubPart(int Slot, uint ItemId, ushort Condition, int RepairCost, int VoyageWear, bool IsWearPending)
{
    public const int FullCondition = 30_000;

    /// <summary>Broken right now.</summary>
    public bool IsBroken => ItemId != 0 && Condition == 0;

    public int ExpectedCondition => Math.Max(0, Condition - (IsWearPending ? VoyageWear : 0));

    /// <summary>Broken now, or going to be once the report is collected.</summary>
    public bool WillNeedRepair => ItemId != 0 && ExpectedCondition == 0;
}

/// <param name="MenuIndex">Position in the submersible list menu.</param>
/// <param name="ReturnTime">Unix time of return, 0 when the submersible is docked without a voyage.</param>
/// <param name="FuelCost">Ceruleum Tanks for repeating the last route, or null when the game has no route for it.</param>
/// <param name="SectorCount">Sectors on the last route.</param>
public sealed record SubInfo(
    int MenuIndex, string Name, int Rank, uint ReturnTime, int? FuelCost, int SectorCount, IReadOnlyList<SubPart> Parts)
{
    /// <summary>The most inventory slots its report can fill: two different items per sector.</summary>
    public int MaxSlotsNeeded => ReturnTime == 0 ? 0 : SectorCount * 2;

    /// <summary>Repair materials needed before the submersible can be sent again.</summary>
    public int KitsNeeded => Parts.Where(x => x.WillNeedRepair).Sum(x => x.RepairCost);
}

/// <summary>
/// Everything the resend routine needs from the game. Methods returning bool report whether the click
/// was actually made; they return false when the window is not ready yet and can simply be tried again.
/// </summary>
public interface IVoyageGame
{
    bool IsInWorkshop { get; }
    bool IsOccupied { get; }
    bool IsPanelInReach { get; }
    bool IsInCutscene { get; }
    long ServerTime { get; }

    IReadOnlyList<SubInfo> GetSubs();

    /// <summary>Name of the submersible whose menu is open, or null.</summary>
    string? CurrentSubName { get; }

    int RepairMaterialCount { get; }
    int FuelCount { get; }
    int FreeInventorySlots { get; }

    PanelMenu Menu { get; }
    bool InteractWithPanel();
    bool Select(MenuEntry entry);
    bool HasEntry(MenuEntry entry);
    bool SelectSub(SubInfo sub);

    /// <summary>The voyage report ("AirShipExplorationResult"), for a fresh return as well as a previous log.</summary>
    bool IsReportOpen { get; }
    bool CloseReport();
    bool Redeploy();

    /// <summary>The deployment window ("AirShipExplorationDetail").</summary>
    bool IsDeployOpen { get; }
    bool Deploy();
    bool CancelDeploy();
    (int Needed, int Available)? DeployFuel { get; }
    (int Needed, int Available)? DeployDistance { get; }

    bool IsRepairOpen { get; }
    bool RequestRepair(int slot);
    bool CloseRepair();
    bool IsRepairConfirmOpen { get; }
    bool AnswerRepairConfirm(bool yes);

    /// <summary>False when a game update broke the fast skip and the Escape key is used instead.</summary>
    bool HasFastCutsceneSkip { get; }

    /// <summary>Asks the game for its skip prompt. Meant to be called every tick during the cutscene.</summary>
    void RequestCutsceneSkip();
    bool ConfirmCutsceneSkip();

    /// <summary>Returns the last relevant error since the previous call and clears it.</summary>
    GameError TakeError();
}
