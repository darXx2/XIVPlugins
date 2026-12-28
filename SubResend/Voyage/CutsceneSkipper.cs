using System;
using Dalamud;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;

namespace SubResend.Voyage;

/// <summary>
/// Makes the game open its "Skip cutscene?" prompt at once, without pressing a key.
/// The game asks every frame whether the cancel key is down. While a skip is requested, that question is jumped over,
/// as if the answer was yes. Cutscenes that cannot be skipped are left alone.
/// </summary>
/// <remarks>
/// Method and signatures come from AutoCutsceneSkipper in ECommons, which TextAdvance uses:
/// https://github.com/NightmareXIV/ECommons (MIT License, Copyright (c) 2023 NightmareXIV).
/// </remarks>
internal sealed unsafe class CutsceneSkipper : IDisposable
{
    private const string HandleInputSignature =
        "48 89 5C 24 ?? 48 89 6C 24 ?? 48 89 74 24 ?? 57 48 83 EC 40 48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 44 24 ?? 80 79 29 00";

    /// <summary>A conditional jump over the key check, followed by the check itself.</summary>
    private const string KeyCheckSignature = "75 11 BA ?? ?? ?? ?? 48 8B CF E8 ?? ?? ?? ?? 84 C0 74 4C";

    private const byte ConditionalJump = 0x75;
    private const byte AlwaysJump = 0xEB;

    /// <summary>Holds a pointer that is only set when the cutscene can be skipped.</summary>
    private const int SkippableOffset = 56;

    /// <summary>A request runs out by itself, so nothing is skipped after a run has ended or was stopped.</summary>
    private const int RequestLifetimeMs = 250;

    private delegate byte HandleInputDelegate(nint cutscene, float deltaTime);

    private readonly ICondition condition;
    private readonly Hook<HandleInputDelegate>? hook;
    private readonly nint keyCheck;
    private long requestedUntil;

    public CutsceneSkipper(IGameInteropProvider interop, ISigScanner scanner, ICondition condition, IPluginLog log)
    {
        this.condition = condition;
        try
        {
            var matches = scanner.ScanAllText(KeyCheckSignature);
            if (matches.Length != 1) throw new InvalidOperationException($"Expected one key check, found {matches.Length}.");
            keyCheck = matches[0];

            hook = interop.HookFromAddress<HandleInputDelegate>(scanner.ScanText(HandleInputSignature), HandleInputDetour);
            hook.Enable();
        }
        catch (Exception e)
        {
            hook?.Dispose();
            hook = null;
            log.Warning(e, "The fast cutscene skip does not fit this game version, the Escape key is used instead");
        }
    }

    /// <summary>False when the game code was not found, usually after a patch.</summary>
    public bool IsAvailable => hook != null;

    public void Dispose() => hook?.Dispose();

    /// <summary>Asks for the skip prompt. Call this every tick for as long as the cutscene should be skipped.</summary>
    public void Request() => requestedUntil = Environment.TickCount64 + RequestLifetimeMs;

    private byte HandleInputDetour(nint cutscene, float deltaTime)
    {
        if (!ShouldSkip(cutscene) || !TryJumpOverKeyCheck()) return hook!.Original(cutscene, deltaTime);

        try
        {
            return hook!.Original(cutscene, deltaTime);
        }
        finally
        {
            // The game code is only changed for the length of this one call.
            SafeMemory.WriteBytes(keyCheck, [ConditionalJump]);
        }
    }

    private bool ShouldSkip(nint cutscene)
        => Environment.TickCount64 < requestedUntil
           && condition[ConditionFlag.OccupiedInCutSceneEvent]
           && *(nint*)(cutscene + SkippableOffset) != 0;

    /// <summary>Returns false when another plugin, such as TextAdvance, has already changed the jump. That one also restores it.</summary>
    private bool TryJumpOverKeyCheck()
        => *(byte*)keyCheck == ConditionalJump && SafeMemory.WriteBytes(keyCheck, [AlwaysJump]);
}
