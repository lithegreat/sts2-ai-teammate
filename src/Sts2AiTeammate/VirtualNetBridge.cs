using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Game;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Game.Sync;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Multiplayer.Transport;
using MegaCrit.Sts2.Core.Multiplayer.Transport.ENet;
using MegaCrit.Sts2.Core.Multiplayer.Transport.Steam;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Platform.Steam;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace Sts2AiTeammate;

/// <summary>
/// Bridges in-process virtual AI teammates into the game's real NetHostGameService.
///
/// Virtual bots register as standard connected peers via HandshakeSucceeded and transmit genuine
/// INetMessage payloads through NetHostGameService.OnPacketReceived:
///   - The Host processes every action/vote/choice/sync message through vanilla synchronizers.
///   - Messages with ShouldBroadcast == true are automatically relayed to any real human remote
///     clients in hybrid lobbies (e.g. 2 Humans + 1-2 AI Bots).
///   - Outbound ENetHost/SteamHost SendMessageToClient and DisconnectClient calls addressed to
///     virtual bot peer IDs are intercepted cleanly before touching real sockets.
/// </summary>
public static class VirtualNetBridge
{
    private static readonly object SyncLock = new();
    private static readonly Dictionary<ulong, string> ActiveBotNames = new();
    private static readonly NetMessageBus SerializerBus = new(new PacketReader(), new PacketWriter { WarnOnGrow = false });
    private static NetHostGameService? _activeHost;
    private static ActionQueueSet? _hookedQueues;
    private static bool _installed;
    private static bool _steamLoggedOnResolved;
    private static MethodInfo? _steamBLoggedOnMethod;
    private const int SteamHostFallbackTimeoutMs = 10000;

    public static NetHostGameService? ActiveHost => _activeHost;

    public static bool HasActiveBots
    {
        get
        {
            lock (SyncLock)
            {
                return ActiveBotNames.Count > 0;
            }
        }
    }

    public static List<ulong> GetActiveBotIds()
    {
        lock (SyncLock)
        {
            var ids = new List<ulong>(ActiveBotNames.Keys);
            ids.Sort();
            return ids;
        }
    }

    public static bool IsActiveBot(ulong peerId)
    {
        if (!AiBotIds.IsBotId(peerId))
        {
            return false;
        }
        lock (SyncLock)
        {
            return ActiveBotNames.ContainsKey(peerId);
        }
    }

    public static string GetDisplayName(ulong peerId)
    {
        lock (SyncLock)
        {
            if (ActiveBotNames.TryGetValue(peerId, out string? name) && !string.IsNullOrWhiteSpace(name))
            {
                return name;
            }
        }
        int slot = AiBotIds.SlotNumber(peerId);
        return slot >= 1
            ? TeammateLocalization.Current.BotDefaultName(slot)
            : TeammateLocalization.Current.LobbyTitle;
    }

    public static void SetDisplayName(ulong peerId, string name)
    {
        if (!AiBotIds.IsBotId(peerId))
        {
            return;
        }
        lock (SyncLock)
        {
            ActiveBotNames[peerId] = name;
        }
    }

    public static void EnsureBotRegistered(ulong peerId, string fallbackName)
    {
        if (!AiBotIds.IsBotId(peerId))
        {
            return;
        }
        lock (SyncLock)
        {
            if (!ActiveBotNames.ContainsKey(peerId))
            {
                ActiveBotNames[peerId] = fallbackName;
            }
        }
    }

    public static void BindHost(NetHostGameService host)
    {
        _activeHost = host;
    }

    public static void UnbindHost()
    {
        _activeHost = null;
    }

    public static void ClearBots()
    {
        lock (SyncLock)
        {
            ActiveBotNames.Clear();
        }
    }

    public static void ResetSession()
    {
        ClearBots();
        UnbindHost();
        if (_hookedQueues != null)
        {
            _hookedQueues.ActionEnqueued -= OnActionEnqueued;
            _hookedQueues = null;
        }
    }

    public static void EnsureQueueRelayHooked(RunManager? rm)
    {
        ActionQueueSet? queues = rm?.ActionQueueSet;
        if (ReferenceEquals(queues, _hookedQueues))
        {
            return;
        }
        if (_hookedQueues != null)
        {
            _hookedQueues.ActionEnqueued -= OnActionEnqueued;
        }
        _hookedQueues = queues;
        if (_hookedQueues != null)
        {
            _hookedQueues.ActionEnqueued += OnActionEnqueued;
        }
    }

    public static void ConnectBot(NetHostGameService host, ulong botId, string displayName)
    {
        BindHost(host);
        SetDisplayName(botId, displayName);
        host.HandshakeSucceeded(botId, host.LocalVersion);
    }

    public static void DisconnectBot(NetHostGameService host, ulong botId)
    {
        try
        {
            host.DisconnectClient(botId, NetError.Kicked, now: true, "AI teammate removed");
        }
        finally
        {
            lock (SyncLock)
            {
                ActiveBotNames.Remove(botId);
            }
        }
    }

    public static void SendFromBot<T>(NetHostGameService host, ulong botId, T message) where T : INetMessage
    {
        byte[] raw = SerializerBus.SerializeMessage(botId, message, out int length);
        byte[] packet = new byte[length];
        Buffer.BlockCopy(raw, 0, packet, 0, length);
        host.OnPacketReceived(botId, packet, message.Mode, channel: 0);
    }

    public static void SendActionFromBot(NetHostGameService host, RunManager rm, ulong botId, GameAction action)
    {
        RunLocation loc = rm.RunLocationTargetedBuffer.CurrentLocation;
        SendFromBot(host, botId, new RequestEnqueueActionMessage
        {
            action = action.ToNetAction(),
            location = loc,
        });
    }

    public static void Install(Harmony harmony)
    {
        if (_installed)
        {
            return;
        }
        _installed = true;

        PatchIfFound(harmony, typeof(ENetHost), nameof(ENetHost.SendMessageToClient),
            prefix: nameof(SwallowBotSendPrefix));
        PatchIfFound(harmony, typeof(SteamHost), nameof(SteamHost.SendMessageToClient),
            prefix: nameof(SwallowBotSendPrefix));

        PatchIfFound(harmony, typeof(ENetHost), nameof(ENetHost.DisconnectClient),
            prefix: nameof(HandleBotDisconnectPrefix));
        PatchIfFound(harmony, typeof(SteamHost), nameof(SteamHost.DisconnectClient),
            prefix: nameof(HandleBotDisconnectPrefix));

        PatchIfFound(harmony, typeof(NetHostGameService), nameof(NetHostGameService.StartSteamHost),
            prefix: nameof(StartSteamHostPrefix),
            postfix: nameof(StartSteamHostPostfix));

        PatchIfFound(harmony, typeof(NetHostGameService), nameof(NetHostGameService.StartENetHost),
            postfix: nameof(StartENetHostPostfix));

        PatchIfFound(harmony, typeof(PlatformUtil), nameof(PlatformUtil.TryOpenInviteDialog),
            prefix: nameof(TryOpenInviteDialogPrefix));

        PatchIfFound(harmony, typeof(NInvitePlayersButton), nameof(NInvitePlayersButton.UpdateVisibility),
            postfix: nameof(InviteButtonUpdateVisibilityPostfix));

        PatchIfFound(harmony, typeof(PlatformUtil), nameof(PlatformUtil.GetPlayerNameRaw),
            prefix: nameof(GetPlayerNameRawPrefix));

        PatchIfFound(harmony, typeof(CombatStateSynchronizer), nameof(CombatStateSynchronizer.StartSync),
            postfix: nameof(CombatStateStartSyncPostfix));

        PatchIfFound(harmony, typeof(RewardsSetSynchronizer), nameof(RewardsSetSynchronizer.BeforeLeavingRoom),
            postfix: nameof(RewardsBeforeLeavingRoomPostfix));

        PatchIfFound(harmony, typeof(RestSiteSynchronizer), nameof(RestSiteSynchronizer.BeforeLocalRestSiteExited),
            postfix: nameof(RestBeforeLocalExitedPostfix));

        PatchIfFound(harmony, typeof(MerchantSynchronizer), nameof(MerchantSynchronizer.BeforeLocalMerchantExited),
            postfix: nameof(MerchantBeforeLocalExitedPostfix));

        GD.Print("[Sts2AiTeammate] VirtualNetBridge Harmony patches installed.");
    }

    private static void PatchIfFound(Harmony harmony, Type targetType, string methodName, string? prefix = null, string? postfix = null)
    {
        var method = AccessTools.Method(targetType, methodName);
        if (method == null)
        {
            GD.PrintErr($"[Sts2AiTeammate] Patch target missing: {targetType.FullName}.{methodName}");
            return;
        }
        harmony.Patch(
            method,
            prefix: prefix != null ? new HarmonyMethod(typeof(VirtualNetBridge), prefix) : null,
            postfix: postfix != null ? new HarmonyMethod(typeof(VirtualNetBridge), postfix) : null);
    }

    private static bool SwallowBotSendPrefix(ulong peerId)
    {
        return !AiBotIds.IsBotId(peerId);
    }

    private static bool HandleBotDisconnectPrefix(NetHost __instance, ulong peerId, NetError reason)
    {
        if (!AiBotIds.IsBotId(peerId))
        {
            return true;
        }
        NetHostGameService? host = _activeHost;
        if (host != null && ReferenceEquals(host._netHost, __instance))
        {
            host.OnPeerDisconnected(peerId, new NetErrorInfo(reason, selfInitiated: true));
        }
        return false;
    }

    private static bool IsSteamOffline()
    {
        if (!SteamInitializer.Initialized)
        {
            return true;
        }
        if (!_steamLoggedOnResolved)
        {
            _steamLoggedOnResolved = true;
            try
            {
                Type? steamUserType = AccessTools.TypeByName("Steamworks.SteamUser");
                _steamBLoggedOnMethod = steamUserType?.GetMethod("BLoggedOn", BindingFlags.Public | BindingFlags.Static);
            }
            catch
            {
                _steamBLoggedOnMethod = null;
            }
        }
        if (_steamBLoggedOnMethod == null)
        {
            return false;
        }
        try
        {
            return _steamBLoggedOnMethod.Invoke(null, null) is bool loggedOn && !loggedOn;
        }
        catch
        {
            return false;
        }
    }

    private static ulong ResolveOfflineHostId(PlatformType preferredPlatform, out PlatformType resolvedPlatform)
    {
        if (preferredPlatform == PlatformType.Steam && SteamInitializer.Initialized)
        {
            try
            {
                ulong steamId = PlatformUtil.GetLocalPlayerId(PlatformType.Steam);
                if (steamId != 0UL)
                {
                    resolvedPlatform = PlatformType.Steam;
                    return steamId;
                }
            }
            catch { }
        }
        resolvedPlatform = PlatformType.None;
        try
        {
            ulong localId = PlatformUtil.GetLocalPlayerId(PlatformType.None);
            return localId != 0UL ? localId : 1UL;
        }
        catch
        {
            return 1UL;
        }
    }

    private static void ActivateOfflineLocalHost(NetHostGameService host, PlatformType preferredPlatform, string reason)
    {
        ulong localId = ResolveOfflineHostId(preferredPlatform, out PlatformType resolvedPlatform);
        host._netHost = new OfflineLocalNetHost(host, localId);
        host.Platform = resolvedPlatform;
        GD.Print($"[Sts2AiTeammate] {reason}; activated local offline multiplayer host (netId={localId}, platform={resolvedPlatform}).");
    }

    private static bool StartSteamHostPrefix(NetHostGameService __instance, ref Task<NetErrorInfo?> __result)
    {
        if (!IsSteamOffline())
        {
            return true;
        }
        ActivateOfflineLocalHost(__instance, PlatformType.Steam, "Steam is in offline mode");
        __result = Task.FromResult<NetErrorInfo?>(null);
        return false;
    }

    private static void StartSteamHostPostfix(NetHostGameService __instance, ref Task<NetErrorInfo?> __result)
    {
        if (__instance._netHost is OfflineLocalNetHost || __result == null)
        {
            return;
        }
        __result = FallbackToOfflineHostOnSteamFailureAsync(__instance, __result);
    }

    private static async Task<NetErrorInfo?> FallbackToOfflineHostOnSteamFailureAsync(
        NetHostGameService host,
        Task<NetErrorInfo?> steamTask)
    {
        try
        {
            Task completed = await Task.WhenAny(steamTask, Task.Delay(SteamHostFallbackTimeoutMs));
            if (completed != steamTask)
            {
                _ = steamTask.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                ActivateOfflineLocalHost(host, PlatformType.Steam, $"Steam lobby creation timed out after {SteamHostFallbackTimeoutMs}ms");
                return null;
            }
            NetErrorInfo? error = await steamTask;
            if (!error.HasValue)
            {
                return null;
            }
            ActivateOfflineLocalHost(host, PlatformType.Steam, $"Steam lobby creation failed ({error.Value.GetReason()})");
            return null;
        }
        catch (Exception ex)
        {
            ActivateOfflineLocalHost(host, PlatformType.Steam, $"Steam lobby creation threw {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    private static void StartENetHostPostfix(NetHostGameService __instance, ref NetErrorInfo? __result)
    {
        if (!__result.HasValue)
        {
            return;
        }
        ActivateOfflineLocalHost(__instance, PlatformType.None, $"ENet host bind failed ({__result.Value.GetReason()})");
        __result = null;
    }

    private static bool TryOpenInviteDialogPrefix(INetGameService netService, ref bool __result)
    {
        if (netService is INetHostGameService { NetHost: OfflineLocalNetHost })
        {
            __result = false;
            return false;
        }
        return true;
    }

    private static void InviteButtonUpdateVisibilityPostfix(NInvitePlayersButton __instance)
    {
        if (__instance._startRunLobby?.NetService is INetHostGameService { NetHost: OfflineLocalNetHost }
            && __instance._container != null)
        {
            __instance._container.Visible = false;
        }
    }

    private static bool GetPlayerNameRawPrefix(ulong playerId, ref string __result)
    {
        if (!AiBotIds.IsBotId(playerId))
        {
            return true;
        }
        __result = GetDisplayName(playerId);
        return false;
    }

    /// <summary>
    /// Host just broadcast its SyncPlayerDataMessage at map-point / combat entry.
    /// Every virtual AI bot replies with its own serialized Player on the next Godot frame so
    /// CombatStateSynchronizer.WaitForSync completes cleanly on both Host and any real clients.
    /// </summary>
    private static void CombatStateStartSyncPostfix(CombatStateSynchronizer __instance)
    {
        if (!HasActiveBots || __instance._netService is not NetHostGameService host)
        {
            return;
        }
        RunState? run = __instance._runState;
        if (run == null)
        {
            return;
        }

        var snapshots = new List<(ulong BotId, SerializablePlayer Data)>(3);
        IReadOnlyList<Player> players = run.Players;
        for (int i = 0; i < players.Count; i++)
        {
            Player p = players[i];
            if (AiBotIds.IsBotId(p.NetId))
            {
                snapshots.Add((p.NetId, p.ToSerializable()));
            }
        }
        if (snapshots.Count == 0)
        {
            return;
        }

        Callable.From(() =>
        {
            foreach ((ulong botId, SerializablePlayer data) in snapshots)
            {
                try
                {
                    SendFromBot(host, botId, new SyncPlayerDataMessage { player = data });
                }
                catch (Exception ex)
                {
                    GD.PrintErr($"[Sts2AiTeammate] SyncPlayerData failed for bot {botId}: {ex.Message}");
                }
            }
        }).CallDeferred();
    }

    /// <summary>
    /// Mirrors every virtual client's RewardsSetSynchronizer.BeforeLeavingRoom:
    /// skips any open reward sets top-first inline before the room exits.
    /// </summary>
    private static void RewardsBeforeLeavingRoomPostfix(RewardsSetSynchronizer __instance)
    {
        if (!HasActiveBots || __instance._netService is not NetHostGameService host)
        {
            return;
        }
        RunManager? rm = RunManager.Instance;
        RunState? run = rm?.DebugOnlyGetState();
        if (rm == null || run == null)
        {
            return;
        }

        RunLocation loc = rm.RunLocationTargetedBuffer.CurrentLocation;
        IReadOnlyList<Player> players = run.Players;
        for (int seat = 0; seat < players.Count; seat++)
        {
            Player p = players[seat];
            if (!AiBotIds.IsBotId(p.NetId))
            {
                continue;
            }
            if (seat >= __instance._rewardStates.Count)
            {
                continue;
            }
            var stack = __instance._rewardStates[seat].rewardsStack;
            int guard = stack.Count + 4;
            while (stack.Count > 0 && guard-- > 0)
            {
                RewardsSet top = stack[stack.Count - 1].set;
                SendFromBot(host, p.NetId, new RewardSetSkippedMessage
                {
                    location = loc,
                    setId = top.Id,
                });
            }
        }
    }

    /// <summary>
    /// Mirrors every virtual client's RestSiteSynchronizer.BeforeLocalRestSiteExited so
    /// RestSiteRoom.Exit never blocks waiting on bots that still have options remaining.
    /// </summary>
    private static void RestBeforeLocalExitedPostfix(RestSiteSynchronizer __instance)
    {
        if (!HasActiveBots || __instance._netService is not NetHostGameService host)
        {
            return;
        }
        RunManager? rm = RunManager.Instance;
        RunState? run = rm?.DebugOnlyGetState();
        if (rm == null || run == null)
        {
            return;
        }

        RunLocation loc = rm.RunLocationTargetedBuffer.CurrentLocation;
        IReadOnlyList<Player> players = run.Players;
        for (int i = 0; i < players.Count; i++)
        {
            Player p = players[i];
            if (!AiBotIds.IsBotId(p.NetId))
            {
                continue;
            }
            if (__instance.GetOptionsForPlayer(p).Count > 0)
            {
                SendFromBot(host, p.NetId, new RestSiteSkippedMessage { Location = loc });
            }
        }
    }

    /// <summary>
    /// Mirrors every virtual client's MerchantSynchronizer.BeforeLocalMerchantExited so
    /// MerchantSynchronizer.WaitForAllPlayersLeaving completes cleanly when leaving the shop.
    /// </summary>
    private static void MerchantBeforeLocalExitedPostfix(MerchantSynchronizer __instance)
    {
        if (!HasActiveBots || __instance._netService is not NetHostGameService host)
        {
            return;
        }
        RunManager? rm = RunManager.Instance;
        RunState? run = rm?.DebugOnlyGetState();
        if (rm == null || run == null)
        {
            return;
        }

        RunLocation loc = rm.RunLocationTargetedBuffer.CurrentLocation;
        IReadOnlyList<Player> players = run.Players;
        for (int i = 0; i < players.Count; i++)
        {
            Player p = players[i];
            if (!AiBotIds.IsBotId(p.NetId))
            {
                continue;
            }
            if (i < __instance._playersLeaving.Count && !__instance._playersLeaving[i].Task.IsCompleted)
            {
                SendFromBot(host, p.NetId, new ExitingMerchantRoomMessage { Location = loc });
            }
        }
    }

    /// <summary>
    /// Host enqueues ReadyToBeginEnemyTurnAction only for its local player while CombatManager
    /// waits for all players (alive or dead). Relay one ReadyToBeginEnemyTurnAction per AI bot.
    /// </summary>
    private static void OnActionEnqueued(GameAction action)
    {
        if (action is not ReadyToBeginEnemyTurnAction)
        {
            return;
        }
        if (AiBotIds.IsBotId(action.OwnerId))
        {
            return;
        }
        RunManager? rm = RunManager.Instance;
        RunState? run = rm?.DebugOnlyGetState();
        if (rm == null || run == null || rm.NetService is not NetHostGameService host)
        {
            return;
        }
        // Only relay when the local host player enqueues their ReadyToBeginEnemyTurnAction.
        if (action.OwnerId != host.NetId)
        {
            return;
        }

        var botPlayers = new List<Player>(3);
        for (int i = 0; i < run.Players.Count; i++)
        {
            if (AiBotIds.IsBotId(run.Players[i].NetId))
            {
                botPlayers.Add(run.Players[i]);
            }
        }
        if (botPlayers.Count == 0)
        {
            return;
        }

        Callable.From(() =>
        {
            foreach (Player bot in botPlayers)
            {
                try
                {
                    SendActionFromBot(host, rm, bot.NetId, new ReadyToBeginEnemyTurnAction(bot, null));
                }
                catch (Exception ex)
                {
                    GD.PrintErr($"[Sts2AiTeammate] ReadyToBeginEnemyTurn relay failed for bot {bot.NetId}: {ex.Message}");
                }
            }
        }).CallDeferred();
    }

    /// <summary>
    /// Socketless local NetHost fallback used when Steam is in Offline Mode (or Steam lobby creation
    /// / ENet port binding fails), enabling single-window AI teammate multiplayer runs offline while
    /// preserving the host's native SteamID64 so multiplayer saves remain compatible online &amp; offline.
    /// </summary>
    internal sealed class OfflineLocalNetHost : NetHost
    {
        private readonly ulong _netId;
        private bool _isConnected = true;

        public OfflineLocalNetHost(INetHostHandler handler, ulong netId) : base(handler)
        {
            _netId = netId != 0UL ? netId : 1UL;
        }

        public override IEnumerable<ulong> ConnectedPeerIds => Array.Empty<ulong>();
        public override bool IsConnected => _isConnected;
        public override ulong NetId => _netId;

        public override void Update() { }
        public override void SetHostIsClosed(bool isClosed) { }
        public override void SendMessageToClient(ulong peerId, byte[] bytes, int length, NetTransferMode mode, int channel = 0) { }
        public override void SendMessageToAll(byte[] bytes, int length, NetTransferMode mode, int channel = 0) { }

        public override void DisconnectClient(ulong peerId, NetError reason, bool now = false, string? debugReason = null)
        {
            _handler.OnPeerDisconnected(peerId, new NetErrorInfo(reason, selfInitiated: true));
        }

        public override void StopHost(NetError reason, bool now = false)
        {
            if (!_isConnected)
            {
                return;
            }
            _isConnected = false;
            _handler.OnDisconnected(new NetErrorInfo(reason, selfInitiated: true));
        }

        public override string? GetRawLobbyIdentifier() => null;
    }
}
