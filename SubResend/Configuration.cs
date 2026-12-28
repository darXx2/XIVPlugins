using System;
using Dalamud.Configuration;

namespace SubResend;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>Open the plugin window together with the voyage control panel.</summary>
    public bool OpenWithPanel { get; set; } = true;

    /// <summary>Supplies that last for fewer runs than this are marked as running low.</summary>
    public int LowStockRuns { get; set; } = 3;

    /// <summary>Start by itself as soon as the voyage control panel is opened. Holding Shift prevents it.</summary>
    public bool AutoStart { get; set; }

    /// <summary>Also send submersibles that sit in the dock without a voyage, using their last voyage log.</summary>
    public bool IncludeDocked { get; set; } = true;

    /// <summary>Press Escape during the departure cutscene and confirm the skip prompt.</summary>
    public bool SkipCutscene { get; set; } = true;

    /// <summary>Close the voyage control panel once everything has been handled.</summary>
    public bool CloseWhenDone { get; set; } = true;

    /// <summary>Pause before every click, in milliseconds.</summary>
    public int ActionDelayMs { get; set; } = 300;

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
