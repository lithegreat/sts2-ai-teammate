using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Runs;
using SpireAdvisor.Advisor;
using SpireAdvisor.Game;
using Sts2Rl.Inference;
using Sts2Rl.Inference.SpireNet;

namespace Sts2AiTeammate;

/// <summary>
/// Lightweight STS2 AI Teammate add-on for Sts2AiAutoPlay.
/// Reuses Sts2AiAutoPlay's loaded Sts2Rl.Inference / Sts2Rl.SpireObs DLLs, SpireNet vocabulary,
/// and COOP.snm weights via MegaCrit's official ModStorage API (zero duplicate DLLs or models).
/// </summary>
[ModInitializer(nameof(Init))]
public static class AiTeammateMod
{
    public const string ModId = "Sts2AiTeammate";
    public const string PrerequisiteModId = "Sts2AiAutoPlay";
    private const string PrefsKey = "preferences.json";

    private static ModStorage? _storage;
    private static ModStorage? _sharedAssetStorage;
    private static Harmony? _harmony;
    private static FrameSource? _frames;
    private static RemoteSeatDriver? _driver;
    private static TeammateHudOverlay? _hud;

    private static readonly Dictionary<string, SpireNetModel> ModelCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Task<SpireNetModel>> ModelLoads = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, long> FailedModelRetryAfterMs = new(StringComparer.OrdinalIgnoreCase);
    private static readonly SaveLoadGuard SaveLoadTracker = new();

    private const long FailedModelRetryBackoffMs = 5000;

    private static SpireNetModel? _activeModel;
    private static string _activeModelKey = string.Empty;
    private static string _activeModelName = "COOP.snm";
    private static string _loadError = string.Empty;

    private static bool _prevF6;
    private static bool _wasInHostRun;
    private static long _lastHudRefreshMs;

    public static TeammatePreferences Preferences { get; private set; } = new();
    public static bool IsModelReady => _activeModel != null;
    public static string ActiveModelName => _activeModelName;

    public static string GameLanguage => TeammateLocalization.DetectGameLanguage();

    public static bool IsChineseLocale
    {
        get
        {
            string lang = GameLanguage;
            return lang is "zhs" or "zht";
        }
    }

    public static void Init()
    {
        try
        {
            _storage = ModStorage.For(ModId);
            _sharedAssetStorage = TryGetSharedAssetStorage();
            Preferences = TeammatePreferences.FromJson(_storage.ReadText(PrefsKey));

            _harmony = new Harmony("sts2rl.aiteammate");
            VirtualNetBridge.Install(_harmony);
            LobbyBotController.Install(_harmony);
            RemoteChoiceRouter.Install(_harmony);
            QuickSlCompat.TryInstall(_harmony);

            // Install shared SpireObs hooks (idempotent with Sts2AiAutoPlay via SpireObsBridge).
            InstallSpireObsSubsystem(_storage, _sharedAssetStorage);

            _hud = new TeammateHudOverlay();
            _hud.ManualPlayCardRequested += (botId, card, target) => _driver?.QueueManualPlayCard(botId, card, target);
            _hud.ManualUsePotionRequested += (botId, slot, target) => _driver?.QueueManualUsePotion(botId, slot, target);
            _hud.ManualEndTurnRequested += botId => _driver?.QueueManualEndTurn(botId);
            _hud.EnsureAttached();
            Callable.From(() => { _ = MainLoopAsync(); }).CallDeferred();
            GD.Print("[Sts2AiTeammate] Initialized successfully (reusing Sts2AiAutoPlay assets & engine).");
        }
        catch (Exception ex)
        {
            _loadError = $"Init error: {ex.Message}";
            GD.PrintErr($"[Sts2AiTeammate] {ex}");
        }
    }

    private static ModStorage? TryGetSharedAssetStorage()
    {
        try
        {
            return ModStorage.For(PrerequisiteModId);
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[Sts2AiTeammate] Prerequisite mod '{PrerequisiteModId}' storage unavailable: {ex.Message}");
            return null;
        }
    }

    private static string? ReadSharedModText(ModStorage ownStorage, ModStorage? sharedStorage, string relPath)
    {
        string? text = ownStorage.ReadModFolderText(relPath);
        if (!string.IsNullOrWhiteSpace(text))
        {
            return text;
        }
        return sharedStorage?.ReadModFolderText(relPath);
    }

    public static void SavePreferences()
    {
        try
        {
            _storage?.WriteText(PrefsKey, Preferences.ToJson());
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[Sts2AiTeammate] SavePreferences failed: {ex.Message}");
        }
    }

    private static void InstallSpireObsSubsystem(ModStorage storage, ModStorage? sharedStorage)
    {
        string? vocabJson = ReadSharedModText(storage, sharedStorage, "data/spirenet/vocab.json");
        if (string.IsNullOrWhiteSpace(vocabJson))
        {
            _loadError = $"Missing data/spirenet/vocab.json (requires {PrerequisiteModId})";
            GD.PrintErr($"[Sts2AiTeammate] {_loadError}");
            return;
        }
        string? engLocJson = ReadSharedModText(storage, sharedStorage, "data/spirenet/fair-localization-eng.json");

        SpireAdvisor.SpireObsBridge.EnsureObsHooksInstalled("sts2rl.spireobs.capture");

        int catalogHash = -1799481386;
        if (TryEnsureCoopModel(playerCount: 2, nowMs: 0, wait: true) && _activeModel != null)
        {
            catalogHash = _activeModel.CatalogHash;
        }

        _frames = new FrameSource(vocabJson, catalogHash, engLocJson, FrameSource.ResetFlags);
        if (_activeModel != null)
        {
            _frames.SetResetFlags(_activeModel.ResetFlags);
        }
        _driver = new RemoteSeatDriver(_frames);
        GD.Print($"[Sts2AiTeammate] SpireNet pure-.NET engine ready (model={_activeModelName}, rf={_frames.EffectiveResetFlags}).");
    }

    private static bool TryResolveModelSource(
        int playerCount,
        out ModStorage? sourceStorage,
        out bool fromUserData,
        out string? relPath,
        out string displayName)
    {
        // Search order:
        //   1) Sts2AiTeammate user data override
        //   2) Sts2AiTeammate mod folder (if user manually dropped a custom .snm)
        //   3) Sts2AiAutoPlay user data override
        //   4) Sts2AiAutoPlay shipped mod folder (default zero-duplication path)
        (ModStorage? Storage, bool UserData, string Tag)[] sources =
        {
            (_storage, true, "own-user"),
            (_storage, false, "own-mod"),
            (_sharedAssetStorage, true, "autoplay-user"),
            (_sharedAssetStorage, false, "autoplay-mod"),
        };

        for (int i = 0; i < sources.Length; i++)
        {
            ModStorage? st = sources[i].Storage;
            if (st == null)
            {
                continue;
            }
            bool userData = sources[i].UserData;
            Func<string, bool> exists = userData ? st.Exists : st.ModFolderFileExists;
            (string? path, string name) = CharacterModelResolver.ResolveCoopSnm(exists, characterKey: null, playerCount: playerCount);
            if (!string.IsNullOrEmpty(path))
            {
                sourceStorage = st;
                fromUserData = userData;
                relPath = path;
                displayName = name;
                return true;
            }
        }

        sourceStorage = null;
        fromUserData = false;
        relPath = null;
        displayName = string.Empty;
        return false;
    }

    private static bool TryEnsureCoopModel(int playerCount, long nowMs, bool wait = false)
    {
        if (!TryResolveModelSource(playerCount, out ModStorage? sourceStorage, out bool fromUserData, out string? relPath, out string displayName)
            || sourceStorage == null
            || string.IsNullOrEmpty(relPath))
        {
            _loadError = $"Missing models/COOP.snm (requires {PrerequisiteModId})";
            return false;
        }

        string cacheKey = $"{sourceStorage.ModId}:{(fromUserData ? "user" : "mod")}:{relPath}";
        if (_activeModel != null && string.Equals(_activeModelKey, cacheKey, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!wait && FailedModelRetryAfterMs.TryGetValue(cacheKey, out long retryAfter) && nowMs < retryAfter)
        {
            return false;
        }

        if (!ModelCache.TryGetValue(cacheKey, out SpireNetModel? model))
        {
            if (!ModelLoads.TryGetValue(cacheKey, out Task<SpireNetModel>? task))
            {
                byte[]? bytes = fromUserData ? sourceStorage.ReadBytes(relPath) : sourceStorage.ReadModFolderBytes(relPath);
                if (bytes == null || bytes.Length == 0)
                {
                    _loadError = $"Failed to read {relPath} from {sourceStorage.ModId}";
                    FailedModelRetryAfterMs[cacheKey] = nowMs + FailedModelRetryBackoffMs;
                    return false;
                }
                task = Task.Run(() => SpireNetModel.LoadFromBytes(bytes));
                ModelLoads[cacheKey] = task;
            }
            if (!task.IsCompleted)
            {
                if (!wait)
                {
                    return false;
                }
                try
                {
                    task.Wait();
                }
                catch
                {
                    // Handled uniformly below via task.IsFaulted without aborting Init().
                }
            }
            ModelLoads.Remove(cacheKey);
            if (task.IsFaulted || task.IsCanceled)
            {
                _loadError = $"Model load error: {task.Exception?.GetBaseException().Message ?? "canceled"}";
                FailedModelRetryAfterMs[cacheKey] = nowMs + FailedModelRetryBackoffMs;
                GD.PrintErr($"[Sts2AiTeammate] {_loadError}");
                return false;
            }
            model = task.Result;
            FailedModelRetryAfterMs.Remove(cacheKey);
            ModelCache[cacheKey] = model;
        }

        _activeModel = model;
        _activeModelKey = cacheKey;
        _activeModelName = displayName;
        _loadError = string.Empty;
        _frames?.SetResetFlags(model.ResetFlags);
        return true;
    }

    private static async Task MainLoopAsync()
    {
        var clock = Stopwatch.StartNew();
        bool checkedDeferredCompat = false;
        while (true)
        {
            try
            {
                SceneTree? tree = Engine.GetMainLoop() as SceneTree;
                if (tree == null)
                {
                    await Task.Delay(100);
                    continue;
                }
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);

                if (!checkedDeferredCompat && _harmony != null)
                {
                    checkedDeferredCompat = true;
                    QuickSlCompat.TryInstall(_harmony);
                }

                HandleHotkeys();
                TickRun(clock.ElapsedMilliseconds);
            }
            catch (Exception ex)
            {
                GD.PrintErr($"[Sts2AiTeammate] MainLoop tick error: {ex.Message}");
                await Task.Delay(250);
            }
        }
    }

    private static void HandleHotkeys()
    {
        bool f6 = Input.IsKeyPressed(Key.F6);
        if (f6 && !_prevF6)
        {
            Preferences.Paused = !Preferences.Paused;
            SavePreferences();
        }
        _prevF6 = f6;
    }

    private static void TickRun(long nowMs)
    {
        RunManager? rm = RunManager.Instance;
        RunState? run = rm?.DebugOnlyGetState();
        bool inHostRun = rm != null
            && run != null
            && rm.IsInProgress
            && !rm.IsCleaningUp
            && !run.IsGameOver
            && rm.NetService is NetHostGameService;

        if (!inHostRun || run == null || rm == null)
        {
            _hud?.SetVisible(false);
            SaveLoadTracker.OnExitedRun(nowMs);
            if (_wasInHostRun)
            {
                _wasInHostRun = false;
                VirtualNetBridge.ResetSession();
                RemoteChoiceRouter.ResetForRun();
                _driver?.ResetForNewRun(null);
            }
            return;
        }

        _wasInHostRun = true;

        // Check if this run actually has any virtual AI teammates, and ensure VirtualNetBridge
        // keeps every bot registered across normal Load Game and QuickSL reloads.
        bool hasBotsInRun = false;
        for (int i = 0; i < run.Players.Count; i++)
        {
            var p = run.Players[i];
            if (AiBotIds.IsBotId(p.NetId))
            {
                hasBotsInRun = true;
                VirtualNetBridge.EnsureBotRegistered(
                    p.NetId,
                    LobbyBotController.ResolveBotDisplayName(p.NetId, p.Character?.Id.Entry));
            }
        }
        if (!hasBotsInRun)
        {
            _hud?.SetVisible(false);
            return;
        }

        NetHostGameService host = (NetHostGameService)rm.NetService;
        VirtualNetBridge.BindHost(host);

        _hud?.EnsureAttached();
        _hud?.SetVisible(true);

        CombatState? combat = CombatManager.Instance?.IsInProgress == true
            ? CombatManager.Instance.DebugOnlyGetState()
            : null;
        var snap = new SaveLoadSnapshot(
            RunToken: run,
            Episode: 0,
            CombatToken: combat,
            CombatRound: combat?.RoundNumber ?? 0,
            RoomToken: run.CurrentRoom,
            TotalFloor: run.TotalFloor,
            PlayerCount: run.Players.Count,
            LocalNetId: host.NetId,
            IsRealMultiplayer: true,
            IsNetConnected: host.IsConnected,
            IsNetGameLoading: host.IsGameLoading,
            IsCleaningUp: rm.IsCleaningUp);

        SaveLoadEvent sl = SaveLoadTracker.Observe(snap, nowMs);
        if (sl is SaveLoadEvent.RunReloaded or SaveLoadEvent.CombatReloaded or SaveLoadEvent.RoomReloaded or SaveLoadEvent.FloorRewound or SaveLoadEvent.MultiplayerResync)
        {
            _driver?.ResetForNewRun(run);
            SaveLoadTracker.SyncSnapshot(snap);
        }

        if (!TryEnsureCoopModel(run.Players.Count, nowMs, wait: false) || _activeModel == null || _driver == null)
        {
            RefreshHudThrottled(run, nowMs, string.IsNullOrEmpty(_loadError) ? "Loading COOP.snm..." : _loadError);
            return;
        }

        if (!SaveLoadTracker.IsInSettleGrace(nowMs) && !host.IsGameLoading)
        {
            _driver.Step(rm, run, host, _activeModel, Preferences, nowMs);
        }

        RefreshHudThrottled(run, nowMs, _loadError);
    }

    private static void RefreshHudThrottled(RunState run, long nowMs, string? warning)
    {
        if (_hud == null || _driver == null || nowMs - _lastHudRefreshMs < 150)
        {
            return;
        }
        _lastHudRefreshMs = nowMs;
        _hud.Refresh(_driver.BuildStatusSnapshots(run, _activeModel), warning);
    }
}
