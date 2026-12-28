using System;
using System.Collections.Generic;
using System.Linq;

namespace SubResend.Voyage;

/// <summary>What the checked submersibles need, what is in the inventory, and which buttons can be used.</summary>
/// <param name="ReadyCount">Checked submersibles that can be sent.</param>
/// <param name="ReportCount">Checked submersibles with a report to collect.</param>
/// <param name="MaxSlotsNeeded">The most inventory slots the reports can fill. Usually fewer are needed, because items stack.</param>
/// <param name="KitRuns">How many more runs the repair kits last, or null when that is unknown.</param>
/// <param name="FuelRuns">How many more runs the fuel lasts, or null when that is unknown.</param>
/// <param name="ResendProblem">Why a full run cannot start, or null when it can.</param>
/// <param name="CollectProblem">Why the reports cannot be collected, or null when they can.</param>
public sealed record SupplyCheck(
    int ReadyCount, int ReportCount,
    int KitsNeeded, int KitsAvailable, int? KitRuns,
    int FuelNeeded, int FuelAvailable, int? FuelRuns,
    int MaxSlotsNeeded, int FreeSlots,
    string? ResendProblem, string? CollectProblem)
{
    public string? ProblemFor(RunMode mode) => mode == RunMode.CollectOnly ? CollectProblem : ResendProblem;
}

/// <summary>Works out how long the supplies last. One run sends every submersible once on its last route.</summary>
public static class SupplyForecast
{
    /// <summary>Counting stops here. More than this is shown as "99+".</summary>
    public const int MaxRuns = 99;

    public static int? CountFuelRuns(IReadOnlyList<SubInfo> subs, int fuel)
    {
        var perRun = subs.Sum(x => x.FuelCost ?? 0);
        return perRun == 0 ? null : Math.Min(MaxRuns, fuel / perRun);
    }

    /// <summary>Plays the coming runs through part by part, since a part only costs kits once it has worn down to 0%.</summary>
    public static int? CountKitRuns(IReadOnlyList<SubInfo> subs, int kits)
    {
        var parts = subs.SelectMany(x => x.Parts).Where(x => x.ItemId != 0 && x.VoyageWear > 0).ToArray();
        if (parts.Length == 0) return null;

        var condition = parts.Select(x => x.ExpectedCondition).ToArray();
        for (var run = 0; run < MaxRuns; run++)
        {
            for (var i = 0; i < parts.Length; i++)
            {
                if (condition[i] <= 0)
                {
                    kits -= parts[i].RepairCost;
                    condition[i] = SubPart.FullCondition;
                }

                condition[i] -= parts[i].VoyageWear;
            }

            if (kits < 0) return run;
        }

        return MaxRuns;
    }
}
