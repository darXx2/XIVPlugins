using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Dalamud.Plugin.Services;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;

namespace SubResend.Voyage;

/// <summary>Texts of the voyage control panel, read from the game data in the client's own language.</summary>
internal sealed class GameText
{
    private const string SubDialogueSheet = "custom/004/HouFixCompanySubmarine_00447";

    private readonly Dictionary<MenuEntry, string> entries;
    private readonly string[] cutscenePrompts;
    private readonly string[] repairConfirm;
    private readonly string[] notAuthorized;
    private readonly string[] inventoryFull;
    private readonly string[][] missingMaterials;

    public string PanelName { get; }

    public GameText(IDataManager data)
    {
        var addon = data.GetExcelSheet<Addon>();
        var logMessage = data.GetExcelSheet<LogMessage>();
        var dialogue = data.GetExcelSheet<RawRow>(name: SubDialogueSheet);

        entries = new()
        {
            [MenuEntry.SubmersibleManagement] = Opening(data.GetExcelSheet<CustomTalk>().GetRow(721343).MainOption),
            [MenuEntry.ViewPreviousLog] = Opening(dialogue.GetRow(9).ReadStringColumn(1)),
            [MenuEntry.RepairComponents] = Opening(dialogue.GetRow(11).ReadStringColumn(1)),
            [MenuEntry.QuitSubActions] = Opening(addon.GetRow(5).Text),
            [MenuEntry.QuitSubList] = Opening(dialogue.GetRow(6).ReadStringColumn(1)),
            [MenuEntry.CancelRoot] = Opening(addon.GetRow(2).Text),
        };

        // An empty text would match every menu entry.
        foreach (var (entry, text) in entries)
        {
            if (text.Length == 0) throw new InvalidOperationException($"The game data has no text for menu entry {entry}.");
        }

        PanelName = Clean(data.GetExcelSheet<EObjName>().GetRow(2005274).Singular.ExtractText());
        cutscenePrompts = new uint[] { 281, 5882 }
            .Select(x => Clean(addon.GetRow(x).Text.ExtractText()))
            .Where(x => x.Length > 0)
            .ToArray();
        repairConfirm = FixedParts(addon.GetRow(6587).Text);
        notAuthorized = FixedParts(logMessage.GetRow(4141).Text);
        inventoryFull = FixedParts(logMessage.GetRow(4160).Text);
        missingMaterials = [FixedParts(logMessage.GetRow(4169).Text), FixedParts(logMessage.GetRow(4272).Text)];
    }

    public bool IsEntry(MenuEntry entry, string cleanText) => cleanText.StartsWith(entries[entry], StringComparison.Ordinal);

    public bool IsCutscenePrompt(string cleanText) => cutscenePrompts.Contains(cleanText);

    public bool IsRepairConfirm(string cleanText) => Matches(cleanText, repairConfirm);

    public GameError GetError(string cleanText)
    {
        if (Matches(cleanText, notAuthorized)) return GameError.NotAuthorized;
        if (Matches(cleanText, inventoryFull)) return GameError.InventoryFull;
        if (missingMaterials.Any(x => Matches(cleanText, x))) return GameError.MissingRepairMaterials;
        return GameError.None;
    }

    /// <summary>Drops whitespace, soft hyphens and control characters, which differ between the game data and the screen.</summary>
    public static string Clean(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (!char.IsWhiteSpace(c) && !char.IsControl(c) && c != '\u00AD') result.Append(c);
        }

        return result.ToString();
    }

    /// <summary>The text up to the first variable part, since a menu entry may end with an amount.</summary>
    private static string Opening(ReadOnlySeString text)
    {
        var result = new StringBuilder();
        foreach (var payload in text)
        {
            if (payload.Type == ReadOnlySePayloadType.Text) result.Append(Encoding.UTF8.GetString(payload.Body.Span));
            else if (payload.MacroCode is not (MacroCode.SoftHyphen or MacroCode.NonBreakingSpace)) break;
        }

        return Clean(result.ToString());
    }

    /// <summary>The pieces of a text that stay the same whatever item names and amounts are filled in.</summary>
    private static string[] FixedParts(ReadOnlySeString text)
    {
        var parts = new List<string>();
        foreach (var payload in text)
        {
            if (payload.Type != ReadOnlySePayloadType.Text) continue;
            var part = Clean(Encoding.UTF8.GetString(payload.Body.Span));
            if (part.Length > 0) parts.Add(part);
        }

        return parts.ToArray();
    }

    /// <summary>Whether all fixed parts appear in the text in order.</summary>
    private static bool Matches(string cleanText, string[] parts)
    {
        if (parts.Length == 0) return false;

        var position = 0;
        foreach (var part in parts)
        {
            position = cleanText.IndexOf(part, position, StringComparison.OrdinalIgnoreCase);
            if (position < 0) return false;
            position += part.Length;
        }

        return true;
    }
}
