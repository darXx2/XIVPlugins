using System;
using Dalamud.Configuration;

namespace HybridCameraToggle;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>What Hybrid Camera was last set to. It gets this again every time it loads.</summary>
    public bool TurnedOn { get; set; } = true;

    /// <summary>Show the floating button.</summary>
    public bool ShowButton { get; set; } = true;

    /// <summary>Keep the floating button from being dragged.</summary>
    public bool LockButton { get; set; }

    /// <summary>Width and height of the floating button in pixels, before Dalamud's global font scale.</summary>
    public int ButtonSize { get; set; } = 32;

    /// <summary>Show the clickable text in the server info bar.</summary>
    public bool ShowInInfoBar { get; set; }
}
