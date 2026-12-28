using System;
using System.Linq;
using Dalamud.Game.Config;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace HybridCameraToggle;

/// <summary>Adds an entry to the server info bar that sends "/phcam on" or "/phcam off" when it is clicked.</summary>
public sealed class Plugin : IDalamudPlugin
{
    private const string HybridCamera = "HybridCamera";
    private const uint StandardMovement = 0;
    private const int CheckIntervalMs = 250;

    private readonly IDalamudPluginInterface pluginInterface;
    private readonly ICommandManager commands;
    private readonly IFramework framework;
    private readonly IClientState clientState;
    private readonly IGameConfig gameConfig;
    private readonly Configuration config;
    private readonly IDtrBarEntry button;

    private long nextCheck;
    private bool isLoaded;
    private bool usesStandardMovement;

    public Plugin(
        IDalamudPluginInterface pluginInterface,
        ICommandManager commands,
        IFramework framework,
        IClientState clientState,
        IGameConfig gameConfig,
        IDtrBar infoBar)
    {
        this.pluginInterface = pluginInterface;
        this.commands = commands;
        this.framework = framework;
        this.clientState = clientState;
        this.gameConfig = gameConfig;
        config = pluginInterface.GetPluginConfig() as Configuration ?? new Configuration();

        button = infoBar.Get("Hybrid Camera Toggle");
        button.Shown = false;
        button.OnClick = OnClick;
        framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        framework.Update -= OnUpdate;
        button.Remove();
    }

    private void OnClick(DtrInteractionEvent click)
    {
        if (click.ClickType != MouseClickType.Left || !isLoaded) return;

        config.TurnedOn = !config.TurnedOn;
        pluginInterface.SavePluginConfig(config);
        Apply();
    }

    private void OnUpdate(IFramework _)
    {
        if (Environment.TickCount64 < nextCheck) return;
        nextCheck = Environment.TickCount64 + CheckIntervalMs;

        var wasLoaded = isLoaded;
        isLoaded = pluginInterface.InstalledPlugins.Any(x => x.InternalName == HybridCamera && x.IsLoaded);
        button.Shown = isLoaded;

        // Hybrid Camera does not tell other plugins whether it is on, so it is told once after it has loaded.
        if (isLoaded && !wasLoaded) Apply();

        if (!clientState.IsLoggedIn) usesStandardMovement = false;
        else if (gameConfig.TryGet(UiControlOption.MoveMode, out uint mode) && mode == StandardMovement) usesStandardMovement = true;
    }

    /// <summary>Sends the current setting to Hybrid Camera and shows it on the button.</summary>
    private void Apply()
    {
        commands.ProcessCommand(config.TurnedOn ? "/phcam on" : "/phcam off");
        button.Text = config.TurnedOn ? "HCam: On" : "HCam: Off";
        button.Tooltip = config.TurnedOn ? "Click to turn Hybrid Camera off" : "Click to turn Hybrid Camera on";

        // Hybrid Camera switches the game to Legacy movement while you move and back when you stop.
        // Turned off in the middle of a run, it would leave the game on Legacy.
        if (!config.TurnedOn && usesStandardMovement) gameConfig.Set(UiControlOption.MoveMode, StandardMovement);
    }
}
