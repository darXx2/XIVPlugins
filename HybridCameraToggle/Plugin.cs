using System;
using System.Linq;
using Dalamud.Game.Command;
using Dalamud.Game.Config;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using HybridCameraToggle.Windows;

namespace HybridCameraToggle;

/// <summary>Sends "/phcam on" or "/phcam off" from a floating button, the server info bar or a command.</summary>
public sealed class Plugin : IDalamudPlugin
{
    private const string CommandName = "/hcam";
    private const string HybridCamera = "HybridCamera";
    private const uint StandardMovement = 0;
    private const int CheckIntervalMs = 250;

    private readonly IDalamudPluginInterface pluginInterface;
    private readonly ICommandManager commands;
    private readonly IFramework framework;
    private readonly IClientState clientState;
    private readonly IGameConfig gameConfig;
    private readonly IChatGui chat;
    private readonly Configuration config;
    private readonly IDtrBarEntry infoBarEntry;
    private readonly WindowSystem windows = new("HybridCameraToggle");
    private readonly SettingsWindow settings;

    private long nextCheck;
    private bool isLoaded;
    private bool usesStandardMovement;

    public Plugin(
        IDalamudPluginInterface pluginInterface,
        ICommandManager commands,
        IFramework framework,
        IClientState clientState,
        IGameConfig gameConfig,
        IChatGui chat,
        IDtrBar infoBar)
    {
        this.pluginInterface = pluginInterface;
        this.commands = commands;
        this.framework = framework;
        this.clientState = clientState;
        this.gameConfig = gameConfig;
        this.chat = chat;
        config = pluginInterface.GetPluginConfig() as Configuration ?? new Configuration();

        infoBarEntry = infoBar.Get("Hybrid Camera Toggle");
        infoBarEntry.Shown = false;
        infoBarEntry.OnClick = OnInfoBarClick;

        settings = new SettingsWindow(config, Save);
        windows.AddWindow(settings);
        windows.AddWindow(new ButtonWindow(config, () => isLoaded && clientState.IsLoggedIn, Toggle, settings.Toggle));

        commands.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Turns Hybrid Camera on or off. \"/hcam config\" opens the settings.",
        });
        pluginInterface.UiBuilder.Draw += windows.Draw;
        pluginInterface.UiBuilder.OpenMainUi += settings.Toggle;
        pluginInterface.UiBuilder.OpenConfigUi += settings.Toggle;
        framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        framework.Update -= OnUpdate;
        pluginInterface.UiBuilder.Draw -= windows.Draw;
        pluginInterface.UiBuilder.OpenMainUi -= settings.Toggle;
        pluginInterface.UiBuilder.OpenConfigUi -= settings.Toggle;
        commands.RemoveHandler(CommandName);
        windows.RemoveAllWindows();
        infoBarEntry.Remove();
    }

    private void OnCommand(string command, string arguments)
    {
        if (arguments.Trim().Equals("config", StringComparison.OrdinalIgnoreCase)) settings.Toggle();
        else if (isLoaded) Toggle();
        else chat.PrintError("Hybrid Camera is not installed or not enabled.", "Hybrid Camera Toggle");
    }

    private void OnInfoBarClick(DtrInteractionEvent click)
    {
        if (click.ClickType == MouseClickType.Left && isLoaded) Toggle();
    }

    private void OnUpdate(IFramework _)
    {
        if (Environment.TickCount64 < nextCheck) return;
        nextCheck = Environment.TickCount64 + CheckIntervalMs;

        var wasLoaded = isLoaded;
        isLoaded = pluginInterface.InstalledPlugins.Any(x => x.InternalName == HybridCamera && x.IsLoaded);
        infoBarEntry.Shown = isLoaded && config.ShowInInfoBar;

        // Hybrid Camera does not tell other plugins whether it is on, so it is told once after it has loaded.
        if (isLoaded && !wasLoaded) Apply();

        if (!clientState.IsLoggedIn) usesStandardMovement = false;
        else if (gameConfig.TryGet(UiControlOption.MoveMode, out uint mode) && mode == StandardMovement) usesStandardMovement = true;
    }

    private void Toggle()
    {
        config.TurnedOn = !config.TurnedOn;
        Save();
        Apply();
    }

    private void Save() => pluginInterface.SavePluginConfig(config);

    /// <summary>Sends the current setting to Hybrid Camera and shows it in the server info bar.</summary>
    private void Apply()
    {
        commands.ProcessCommand(config.TurnedOn ? "/phcam on" : "/phcam off");
        infoBarEntry.Text = config.TurnedOn ? "HCam: On" : "HCam: Off";
        infoBarEntry.Tooltip = config.TurnedOn ? "Click to turn Hybrid Camera off" : "Click to turn Hybrid Camera on";

        // Hybrid Camera switches the game to Legacy movement while you move and back when you stop.
        // Turned off in the middle of a run, it would leave the game on Legacy.
        if (!config.TurnedOn && usesStandardMovement) gameConfig.Set(UiControlOption.MoveMode, StandardMovement);
    }
}
