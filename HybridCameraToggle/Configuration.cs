using System;
using Dalamud.Configuration;

namespace HybridCameraToggle;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>What the button was last set to. Hybrid Camera gets it again every time it loads.</summary>
    public bool TurnedOn { get; set; } = true;
}
