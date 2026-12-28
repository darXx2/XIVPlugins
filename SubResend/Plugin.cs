using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using SubResend.Voyage;
using SubResend.Windows;

namespace SubResend;

public sealed class Plugin : IDalamudPlugin
{
    private const string CommandName = "/subresend";

    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] private static ICommandManager CommandManager { get; set; } = null!;
    [PluginService] private static IFramework Framework { get; set; } = null!;
    [PluginService] private static IGameGui GameGui { get; set; } = null!;
    [PluginService] private static ICondition Condition { get; set; } = null!;
    [PluginService] private static IObjectTable Objects { get; set; } = null!;
    [PluginService] private static ITargetManager Targets { get; set; } = null!;
    [PluginService] private static IToastGui Toasts { get; set; } = null!;
    [PluginService] private static IDataManager Data { get; set; } = null!;
    [PluginService] private static IGameInteropProvider Interop { get; set; } = null!;
    [PluginService] private static ISigScanner Scanner { get; set; } = null!;
    [PluginService] private static IKeyState Keys { get; set; } = null!;
    [PluginService] private static IChatGui Chat { get; set; } = null!;
    [PluginService] private static IPluginLog Log { get; set; } = null!;

    private readonly WindowSystem windows = new("SubResend");
    private readonly MainWindow mainWindow;
    private readonly Configuration config;
    private readonly CutsceneSkipper cutsceneSkipper;
    private readonly VoyageGame game;
    private readonly ResendRunner runner;

    private CancellationTokenSource? run;
    private bool visitHandled;

    public Plugin()
    {
        config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        cutsceneSkipper = new CutsceneSkipper(Interop, Scanner, Condition, Log);
        game = new VoyageGame(PluginInterface, GameGui, Condition, Objects, Targets, Toasts, Data, cutsceneSkipper);
        runner = new ResendRunner(game, config, ct => Framework.DelayTicks(1, ct), () => Environment.TickCount64, x => Log.Information(x));

        mainWindow = new MainWindow(game, runner, config, Start, Stop);
        windows.AddWindow(mainWindow);

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Opens the window. \"start\" collects, repairs and resends, \"collect\" only collects reports, \"stop\" stops.",
        });
        PluginInterface.UiBuilder.Draw += windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi += mainWindow.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi += mainWindow.Toggle;
        Framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        Stop();
        Framework.Update -= OnUpdate;
        PluginInterface.UiBuilder.Draw -= windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= mainWindow.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi -= mainWindow.Toggle;
        CommandManager.RemoveHandler(CommandName);
        windows.RemoveAllWindows();
        game.Dispose();
        cutsceneSkipper.Dispose();
    }

    private void OnCommand(string command, string arguments)
    {
        switch (arguments.Trim().ToLowerInvariant())
        {
            case "start": Start(RunMode.Resend); break;
            case "collect": Start(RunMode.CollectOnly); break;
            case "stop": Stop(); break;
            default: mainWindow.Toggle(); break;
        }
    }

    private void Start(RunMode mode)
    {
        if (runner.IsRunning) return;
        if (runner.CheckSupplies().ProblemFor(mode) is { } problem)
        {
            Chat.PrintError(problem, "SubResend");
            return;
        }

        run?.Dispose();
        run = new CancellationTokenSource();
        var token = run.Token;
        _ = Framework.Run(async () =>
        {
            try
            {
                await runner.RunAsync(mode, token);
            }
            catch (Exception e)
            {
                Log.Error(e, "The run ended with an unexpected error");
            }
        });
    }

    private void Stop() => run?.Cancel();

    /// <summary>Reacts once each time the panel is opened by hand: shows the window and starts a run, if those are enabled.</summary>
    private void OnUpdate(IFramework framework)
    {
        if (!game.IsInWorkshop || (!game.IsOccupied && !game.IsInCutscene))
        {
            visitHandled = false;
            return;
        }

        if (visitHandled || game.Menu is not (PanelMenu.Root or PanelMenu.SubList)) return;
        visitHandled = true;
        if (runner.IsRunning) return;

        if (config.OpenWithPanel) mainWindow.IsOpen = true;
        if (config.AutoStart && !Keys[VirtualKey.SHIFT] && runner.CheckSupplies().ReadyCount > 0) Start(RunMode.Resend);
    }
}
