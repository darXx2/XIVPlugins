using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SubResend.Voyage;

public readonly record struct SubResult(string Name, bool Succeeded, string Message);

public enum RunMode
{
    /// <summary>Collect the reports, repair what is broken and send everything out again.</summary>
    Resend,

    /// <summary>Only collect the reports and leave the submersibles docked.</summary>
    CollectOnly,
}

/// <summary>
/// The resend routine. It runs on the framework thread and advances one game tick at a time:
/// each step clicks something, then waits until the game shows that the click had its effect.
/// </summary>
public sealed class ResendRunner(
    IVoyageGame game, Configuration config, Func<CancellationToken, Task> nextTick, Func<long> clockMs, Action<string> log)
{
    private const int RetryMs = 2_000;
    private const int CutsceneRetryMs = 500;

    // The local estimate of the server clock can run slightly ahead of the server.
    private const int ReturnGraceSeconds = 5;

    private const string MoveToPanel = "Stand next to the voyage control panel.";

    private readonly List<SubResult> results = [];

    /// <summary>Submersibles unchecked by the user, with the return time they had then.</summary>
    private readonly Dictionary<string, uint> deselected = [];

    private CancellationToken cancel;
    private long nextCutsceneConfirmAt;

    public bool IsRunning { get; private set; }
    /// <summary>What the run is doing, or how the last one ended. Empty before the first run.</summary>
    public string Status { get; private set; } = "";
    public IReadOnlyList<SubResult> Results => results;

    /// <summary>This submersible cannot be sent; carry on with the next one.</summary>
    private sealed class SubSkippedException(string message) : Exception(message);

    /// <summary>Nothing more can be done in this run.</summary>
    private sealed class RunAbortedException(string message) : Exception(message);

    public bool IsAvailable(SubInfo sub) => HasReturned(sub) || (config.IncludeDocked && sub.ReturnTime == 0);

    private bool HasReturned(SubInfo sub) => sub.ReturnTime != 0 && sub.ReturnTime + ReturnGraceSeconds <= game.ServerTime;

    private bool IsUnderWay(string name) => game.GetSubs().Any(x => x.Name == name && x.ReturnTime > game.ServerTime);

    /// <summary>
    /// Every submersible starts out checked. Unchecking one holds until it has been on another voyage,
    /// also when its report is collected by hand in between.
    /// </summary>
    public bool IsSelected(SubInfo sub)
    {
        if (!deselected.TryGetValue(sub.Name, out var returnTime)) return true;
        if (sub.ReturnTime == 0 || sub.ReturnTime == returnTime) return false;
        deselected.Remove(sub.Name);
        return true;
    }

    public void SetSelected(SubInfo sub, bool isSelected)
    {
        if (isSelected) deselected.Remove(sub.Name);
        else deselected[sub.Name] = sub.ReturnTime;
    }

    /// <summary>Adds up what every checked submersible needs and compares it with the inventory.</summary>
    public SupplyCheck CheckSupplies()
    {
        var subs = game.GetSubs();
        var available = subs.Where(IsAvailable).ToList();
        var ready = available.Where(IsSelected).ToList();
        var reports = ready.Where(HasReturned).ToList();
        var kitsNeeded = ready.Sum(x => x.KitsNeeded);
        var fuelNeeded = ready.Sum(x => x.FuelCost ?? 0);
        var kits = game.RepairMaterialCount;
        var fuel = game.FuelCount;
        var freeSlots = game.FreeInventorySlots;

        string? resendProblem = null;
        if (!game.IsInWorkshop) resendProblem = "Go to your company workshop.";
        else if (available.Count == 0) resendProblem = DescribeWait(subs);
        else if (ready.Count == 0) resendProblem = "Check at least one submersible.";
        else if (reports.Count > 0 && freeSlots == 0) resendProblem = "Your inventory is full.";
        else if (kits < kitsNeeded && fuel < fuelNeeded) resendProblem = $"Missing repair kits: {kitsNeeded - kits}. Missing fuel: {fuelNeeded - fuel}.";
        else if (kits < kitsNeeded) resendProblem = $"Missing repair kits: {kitsNeeded - kits}.";
        else if (fuel < fuelNeeded) resendProblem = $"Missing fuel: {fuelNeeded - fuel}.";
        else if (!IsPanelUsable) resendProblem = MoveToPanel;

        string? collectProblem = null;
        if (!game.IsInWorkshop) collectProblem = "Go to your company workshop.";
        else if (reports.Count == 0) collectProblem = "There is no report to collect.";
        else if (freeSlots == 0) collectProblem = "Your inventory is full.";
        else if (!IsPanelUsable) collectProblem = MoveToPanel;

        return new(
            ready.Count, reports.Count,
            kitsNeeded, kits, SupplyForecast.CountKitRuns(subs, kits),
            fuelNeeded, fuel, SupplyForecast.CountFuelRuns(subs, fuel),
            reports.Sum(x => x.MaxSlotsNeeded), freeSlots,
            resendProblem, collectProblem);
    }

    private bool IsPanelUsable => game.IsPanelInReach || game.Menu != PanelMenu.Closed;

    private string DescribeWait(IReadOnlyList<SubInfo> subs)
    {
        var next = subs.Where(x => x.ReturnTime != 0).Select(x => (long)x.ReturnTime).DefaultIfEmpty().Min();
        return next == 0
            ? "No submersible is ready."
            : $"No submersible is ready. The next one returns in {FormatTimeLeft(next - game.ServerTime)}.";
    }

    public static string FormatTimeLeft(long seconds)
    {
        var left = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return left.TotalHours >= 1 ? $"{(int)left.TotalHours}h {left.Minutes:D2}m" : $"{left.Minutes}m {left.Seconds:D2}s";
    }

    public async Task RunAsync(RunMode mode, CancellationToken cancellationToken)
    {
        if (IsRunning) return;
        IsRunning = true;
        cancel = cancellationToken;
        results.Clear();
        game.TakeError();

        try
        {
            // Checked here as well, so that no way of starting a run gets around it.
            if (CheckSupplies().ProblemFor(mode) is { } problem) throw new RunAbortedException(problem);

            var handled = new HashSet<string>();
            while (NextSub(handled, mode) is { } sub)
            {
                handled.Add(sub.Name);
                await OpenSubList();
                await Handle(sub, mode);
            }

            // Also sits out the last departure cutscene.
            await OpenSubList();
            if (config.CloseWhenDone) await ClosePanel();

            var action = mode == RunMode.CollectOnly ? "collected" : "sent";
            SetStatus($"Done: {results.Count(x => x.Succeeded)} {action}, {results.Count(x => !x.Succeeded)} skipped.");
        }
        catch (OperationCanceledException)
        {
            SetStatus("Stopped.");
        }
        catch (Exception e) when (e is RunAbortedException or SubSkippedException or TimeoutException)
        {
            SetStatus($"Stopped: {e.Message}");
        }
        finally
        {
            IsRunning = false;
        }
    }

    /// <summary>Returned submersibles come first, then docked ones. Checked again every round, since more may return meanwhile.</summary>
    private SubInfo? NextSub(HashSet<string> handled, RunMode mode)
        => game.GetSubs()
               .Where(x => !handled.Contains(x.Name) && IsSelected(x))
               .Where(x => mode == RunMode.CollectOnly ? HasReturned(x) : IsAvailable(x))
               .OrderByDescending(HasReturned)
               .ThenBy(x => x.MenuIndex)
               .FirstOrDefault();

    private async Task Handle(SubInfo sub, RunMode mode)
    {
        try
        {
            // This already collects the report if there is one.
            await OpenSubActions(sub);
            if (mode == RunMode.CollectOnly)
            {
                AddResult(new(sub.Name, true, "Collected"));
                return;
            }

            await RepairBrokenParts(sub.Name);
            await Resend(sub.Name);
            AddResult(new(sub.Name, true, "Sent"));
        }
        catch (Exception e) when (e is SubSkippedException or TimeoutException)
        {
            AddResult(new(sub.Name, false, e.Message));
        }
    }

    /// <summary>Selects the submersible and, if it has just returned, finalizes its report.</summary>
    private async Task OpenSubActions(SubInfo sub)
    {
        await Step($"Selecting {sub.Name}",
            () => game.IsReportOpen || game.Menu == PanelMenu.SubActions,
            () => game.SelectSub(sub));

        if (game.IsReportOpen)
        {
            await Step($"Collecting the report of {sub.Name}",
                () => !game.IsReportOpen && game.Menu == PanelMenu.SubActions,
                game.CloseReport,
                timeoutMs: 20_000);
        }

        // Never repair or launch anything but the submersible that was asked for.
        if (game.CurrentSubName != sub.Name)
            throw new SubSkippedException($"The game opened \"{game.CurrentSubName}\" instead.");
    }

    private async Task RepairBrokenParts(string name)
    {
        var broken = PartsOf(name).Where(x => x.IsBroken).ToList();
        if (broken.Count == 0) return;

        var needed = broken.Sum(x => x.RepairCost);
        if (game.RepairMaterialCount < needed)
            throw new SubSkippedException($"Repair needs {needed} repair kits, you have {game.RepairMaterialCount}.");

        await Step($"Opening repairs for {name}", () => game.IsRepairOpen, () => game.Select(MenuEntry.RepairComponents));

        foreach (var part in broken)
        {
            bool IsRepaired() => PartsOf(name).Any(x => x.Slot == part.Slot && !x.IsBroken);

            await Step($"Repairing part {part.Slot + 1} of {name}", () => game.IsRepairConfirmOpen, () => game.RequestRepair(part.Slot));
            await Step($"Confirming repair of {name}", () => !game.IsRepairConfirmOpen, () => game.AnswerRepairConfirm(true));
            await Step($"Waiting for repair of {name}", IsRepaired);
        }

        await Step($"Closing repairs for {name}", () => !game.IsRepairOpen && game.Menu == PanelMenu.SubActions, game.CloseRepair);
    }

    private IReadOnlyList<SubPart> PartsOf(string name) => game.GetSubs().FirstOrDefault(x => x.Name == name)?.Parts ?? [];

    /// <summary>Repeats the last voyage through its log: previous voyage log, redeploy, deploy.</summary>
    private async Task Resend(string name)
    {
        if (!game.HasEntry(MenuEntry.ViewPreviousLog))
            throw new SubSkippedException("There is no previous voyage to repeat. Send it once by hand.");

        await Step($"Opening the last voyage of {name}", () => game.IsReportOpen, () => game.Select(MenuEntry.ViewPreviousLog));
        await Step($"Preparing {name}", () => game.IsDeployOpen, game.Redeploy, timeoutMs: 20_000);

        if (game.DeployFuel is { } fuel && fuel.Needed > fuel.Available)
            throw new SubSkippedException($"Voyage needs {fuel.Needed} fuel, you have {fuel.Available}.");
        if (game.DeployDistance is { } distance && distance.Needed > distance.Available)
            throw new SubSkippedException("The last route is out of range with the current components.");

        await Step($"Sending {name}", () => IsUnderWay(name), game.Deploy, timeoutMs: 20_000);
    }

    /// <summary>Gets to the submersible list from wherever the panel currently is.</summary>
    private Task OpenSubList()
        => Step("Opening the submersible list", () => !game.IsInCutscene && !IsWindowOpen() && game.Menu == PanelMenu.SubList, () =>
        {
            if (CloseOpenWindow() is { } closed) return closed;

            switch (game.Menu)
            {
                case PanelMenu.Root: return game.Select(MenuEntry.SubmersibleManagement);
                case PanelMenu.SubActions: return game.Select(MenuEntry.QuitSubActions);
                case PanelMenu.Closed when !game.IsOccupied:
                    if (!game.IsPanelInReach) throw new RunAbortedException(MoveToPanel);
                    return game.InteractWithPanel();
                default: return false;
            }
        }, timeoutMs: 30_000);

    private Task ClosePanel()
        => Step("Closing the panel", () => game.Menu == PanelMenu.Closed && !game.IsOccupied, () => game.Menu switch
        {
            PanelMenu.SubList => game.Select(MenuEntry.QuitSubList),
            PanelMenu.Root => game.Select(MenuEntry.CancelRoot),
            _ => false,
        });

    private bool IsWindowOpen() => game.IsRepairConfirmOpen || game.IsRepairOpen || game.IsDeployOpen || game.IsReportOpen;

    /// <summary>Closes the topmost voyage window. Returns null when none is open.</summary>
    private bool? CloseOpenWindow()
    {
        if (game.IsRepairConfirmOpen) return game.AnswerRepairConfirm(false);
        if (game.IsRepairOpen) return game.CloseRepair();
        if (game.IsDeployOpen) return game.CancelDeploy();
        if (game.IsReportOpen) return game.CloseReport();
        return null;
    }

    /// <summary>
    /// Repeats <paramref name="act"/> until <paramref name="done"/>. After a successful click the next attempt waits
    /// <see cref="RetryMs"/>, so a slow server never gets the same request twice in a row.
    /// </summary>
    private async Task Step(string what, Func<bool> done, Func<bool>? act = null, int timeoutMs = 10_000)
    {
        SetStatus(what);
        var startedAt = clockMs();
        var nextActAt = startedAt + config.ActionDelayMs;

        while (true)
        {
            cancel.ThrowIfCancellationRequested();
            ThrowOnGameError();
            if (done()) return;

            if (game.IsInCutscene)
            {
                SkipCutscene();
                startedAt = clockMs();
                nextActAt = startedAt + config.ActionDelayMs;
            }
            else if (clockMs() - startedAt > timeoutMs)
            {
                throw new TimeoutException($"No response from the game while: {what}.");
            }
            else if (act != null && clockMs() >= nextActAt && act())
            {
                nextActAt = clockMs() + RetryMs;
            }

            await nextTick(cancel);
        }
    }

    private void SkipCutscene()
    {
        if (!config.SkipCutscene) return;

        if (game.Menu != PanelMenu.CutsceneSkip)
        {
            game.RequestCutsceneSkip();
        }
        else if (clockMs() >= nextCutsceneConfirmAt && game.ConfirmCutsceneSkip())
        {
            nextCutsceneConfirmAt = clockMs() + CutsceneRetryMs;
        }
    }

    private void ThrowOnGameError()
    {
        switch (game.TakeError())
        {
            case GameError.NotAuthorized: throw new RunAbortedException("Your free company rank may not manage voyages.");
            case GameError.InventoryFull: throw new RunAbortedException("Your inventory is full.");
            case GameError.MissingRepairMaterials: throw new SubSkippedException("Not enough repair kits.");
        }
    }

    private void AddResult(SubResult result)
    {
        results.Add(result);
        log($"{result.Name}: {result.Message}");
    }

    private void SetStatus(string status)
    {
        if (Status == status) return;
        Status = status;
        log(status);
    }
}
