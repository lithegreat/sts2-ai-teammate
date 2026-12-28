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
/// Pure-.NET 9 STS2 AI Teammate Mod entry point.
/// Reuses Sts2Rl.Inference &amp; Sts2Rl.SpireObs from sts2-ai-core and drives 1-3 virtual AI
/// teammates in multiplayer Host runs using the SpireNet Co-op model (COOP.snm / COOP_2P.snm).
/// All asset &amp; preference reads/writes go exclusively through MegaCrit's official ModStorage API.
/// </summary>
[ModInitializer(nameof(Init))]
public static class AiTeammateMod
{
    public const string ModId = "Sts2AiTeammate";
    private const string PrefsKey = "preferences.json";

    private static ModStorage? _storage;
    private static FrameSource? _frames;
    private static RemoteSeatDriver? _driver;
    private static TeammateHudOverlay? _hud;

    private static readonly Dictionary<string, SpireNetModel> ModelCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Task<SpireNetModel>> ModelLoads = new(StringComparer.OrdinalIgnoreCase);
    private static readonly SaveLoadGuard SaveLoadTracker = new();

    private static SpireNetModel? _activeModel;
    private static string _activeModelKey = string.Empty;
    private static string _activeModelName = "COOP.snm";
    private static string _loadError = string.Empty;

    private static bool _prevF6;
    private static bool _prevF11;
    private static long _lastHudRefreshMs;

    public static TeammatePreferences Preferences { get; private set; } = new();
    public static bool IsModelReady => _activeModel != null;
    public static string ActiveModelName => _activeModelName;

    public static string GameLanguage
    {
        get
        {
            try
            {
                string? loc = MegaCrit.Sts2.Core.Localization.LocManager.Instance?.Language;
                if (!string.IsNullOrWhiteSpace(loc))
                {
                    return loc.ToLowerInvariant();
                }
                string lang = PlatformUtil.GetThreeLetterLanguageCode() ?? "eng";
                return lang.ToLowerInvariant();
            }
            catch
            {
                return "eng";
            }
        }
    }

    public static bool IsChineseLocale
    {
        get
        {
            string lang = GameLanguage;
            return lang.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
                || lang.StartsWith("chi", StringComparison.OrdinalIgnoreCase);
        }
    }

    public static void Init()
    {
        try
        {
            _storage = ModStorage.For(ModId);
            Preferences = TeammatePreferences.FromJson(_storage.ReadText(PrefsKey));

            var harmony = new Harmony("sts2rl.aiteammate");
            VirtualNetBridge.Install(harmony);
            LobbyBotController.Install(harmony);
            RemoteChoiceRouter.Install(harmony);

            // Install shared SpireObs hooks (idempotent with Sts2AiAutoPlay via distinct Harmony ID or safe patches).
            InstallSpireObsSubsystem(_storage);

            _hud = new TeammateHudOverlay();
            Callable.From(() => { _ = MainLoopAsync(); }).CallDeferred();
            GD.Print("[Sts2AiTeammate] Initialized successfully.");
        }
        catch (Exception ex)
        {
            _loadError = $"Init error: {ex.Message}";
            GD.PrintErr($"[Sts2AiTeammate] {ex}");
        }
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

    private static void InstallSpireObsSubsystem(ModStorage storage)
    {
        string? vocabJson = storage.ReadModFolderText("data/spirenet/vocab.json");
        if (string.IsNullOrWhiteSpace(vocabJson))
        {
            _loadError = "Missing data/spirenet/vocab.json";
            GD.PrintErr($"[Sts2AiTeammate] {_loadError}");
            return;
        }
        string? engLocJson = storage.ReadModFolderText("data/spirenet/fair-localization-eng.json");

        var obsHarmony = new Harmony("sts2rl.aiteammate.spireobs");
        SelectionCapture.Install(obsHarmony);
        IntentTracker.Install(obsHarmony);
        PreviewCloneGuard.Install(obsHarmony);
        AsyncActivityTracker.Install(obsHarmony);
        DrawKnowledgeTracker.Install(obsHarmony);

        int catalogHash = -1799481386;
        if (TryEnsureCoopModel(playerCount: 2, wait: true) && _activeModel != null)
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

    private static bool TryEnsureCoopModel(int playerCount, bool wait = false)
    {
        if (_storage == null)
        {
            return false;
        }
        ModStorage storage = _storage;

        (string? relPath, string displayName) = CharacterModelResolver.ResolveCoopSnm(
            name => storage.Exists(name), characterKey: null, playerCount: playerCount);
        bool fromUserData = relPath != null;
        if (relPath == null)
        {
            (relPath, displayName) = CharacterModelResolver.ResolveCoopSnm(
                name => storage.ModFolderFileExists(name), characterKey: null, playerCount: playerCount);
        }

        if (string.IsNullOrEmpty(relPath))
        {
            _loadError = "Missing models/COOP.snm";
            return false;
        }

        string cacheKey = (fromUserData ? "user:" : "mod:") + relPath;
        if (_activeModel != null && string.Equals(_activeModelKey, cacheKey, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!ModelCache.TryGetValue(cacheKey, out SpireNetModel? model))
        {
            if (!ModelLoads.TryGetValue(cacheKey, out Task<SpireNetModel>? task))
            {
                byte[]? bytes = fromUserData ? storage.ReadBytes(relPath) : storage.ReadModFolderBytes(relPath);
                if (bytes == null || bytes.Length == 0)
                {
                    _loadError = $"Failed to read {relPath}";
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
                task.Wait();
            }
            ModelLoads.Remove(cacheKey);
            if (task.IsFaulted)
            {
                _loadError = $"Model load error: {task.Exception?.GetBaseException().Message}";
                GD.PrintErr($"[Sts2AiTeammate] {_loadError}");
                return false;
            }
            model = task.Result;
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

        bool f11 = Input.IsKeyPressed(Key.F11);
        if (f11 && !_prevF11)
        {
            _hud?.ToggleCollapse();
        }
        _prevF11 = f11;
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
            return;
        }

        // Check if this run actually has any virtual AI teammates.
        bool hasBotsInRun = false;
        for (int i = 0; i < run.Players.Count; i++)
        {
            if (AiBotIds.IsBotId(run.Players[i].NetId))
            {
                hasBotsInRun = true;
                break;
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

        if (!TryEnsureCoopModel(run.Players.Count, wait: false) || _activeModel == null || _driver == null)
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
        _hud.Refresh(_driver.BuildStatusSnapshots(run), warning);
    }
}
