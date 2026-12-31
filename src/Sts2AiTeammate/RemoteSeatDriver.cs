using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Game;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Game.Sync;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using SpireAdvisor.Advisor;
using SpireAdvisor.Decisions;
using SpireAdvisor.Game;
using SpireHost.Driver;
using SpireHost.Driver.Combat;
using Sts2Rl.Inference;
using Sts2Rl.Inference.SpireNet;
using Sts2Rl.SpireObs;

namespace Sts2AiTeammate;

public sealed class BotTargetView
{
    public required Creature Creature { get; init; }
    public required string Label { get; init; }
    public bool IsEnemy { get; init; }
}

public sealed class BotHandCardView
{
    public required CardModel Card { get; init; }
    public required int HandIndex { get; init; }
    public required string Title { get; init; }
    public required string CostText { get; init; }
    public bool Playable { get; init; }
    public bool NeedsTarget { get; init; }
    public bool IsRecommended { get; set; }
    public float RecommendProb { get; set; }
    public string RecommendTargetName { get; set; } = "";
    public List<BotTargetView> ValidTargets { get; init; } = new();
}

public sealed class BotPotionView
{
    public required PotionModel Potion { get; init; }
    public required int SlotIndex { get; init; }
    public required string Title { get; init; }
    public bool Usable { get; init; }
    public bool NeedsTarget { get; init; }
    public bool IsRecommended { get; set; }
    public float RecommendProb { get; set; }
    public string RecommendTargetName { get; set; } = "";
    public List<BotTargetView> ValidTargets { get; init; } = new();
}

public sealed class BotStatusSnapshot
{
    public ulong BotId;
    public int Seat;
    public string Name = "";
    public string CharacterId = "";
    public int Hp;
    public int MaxHp;
    public int Block;
    public int Energy;
    public int MaxEnergy;
    public bool InCombat;
    public bool EndedTurn;
    public bool EndTurnRecommended;
    public float EndTurnRecommendProb;
    public string StatusText = "";
    public List<BotHandCardView> HandCards = new();
    public List<BotPotionView> Potions = new();
}

internal sealed class CachedBotRecommendation
{
    public string StateKey = "";
    public Verb Verb;
    public CardModel? Card;
    public int PotionSlot = -1;
    public string TargetName = "";
    public float Probability;
}

internal enum ManualCommandKind
{
    PlayCard,
    UsePotion,
    EndTurn,
}

internal sealed class ManualBotCommand
{
    public required ulong BotId { get; init; }
    public required ManualCommandKind Kind { get; init; }
    public CardModel? Card { get; init; }
    public int PotionSlotIndex { get; init; } = -1;
    public Creature? Target { get; init; }
}

/// <summary>
/// Drives all virtual AI teammate seats in a live multiplayer Host run using SpireNet (COOP.snm):
///   0. Queued manual player commands (play card, use potion, end turn — works even while paused!).
///   1. Pending remote choices (CardReward, CardSelect, Mend target) via RemoteChoiceRouter.
///   2. Combat actions (PlayCard, UsePotion, DiscardPotion, EndTurn) respecting CombatCoopMode &amp; pacing.
///   3. Room decisions (Rewards, Treasure chest + non-stealing relic vote, Rest + Mend, Shop, Event).
///   4. Map voting (FollowHuman default or AiIndependent).
/// </summary>
public sealed class RemoteSeatDriver
{
    private readonly FrameSource _frames;
    private readonly Decision _decision = new();
    private readonly CombatContext _combatCtx = new();
    private readonly MapContext _mapCtx = new();
    private readonly RewardContext _rewardCtx = new();
    private readonly CardRewardContext _cardRewardCtx = new();
    private readonly List<CardRewardAlternative> _exposedAlts = new(4);
    private readonly ShopContext _shopCtx = new();
    private readonly RestContext _restCtx = new();
    private readonly TreasureContext _treasureCtx = new();
    private readonly EventContext _eventCtx = new();
    private readonly EpisodeCounters _counters = new();

    private readonly Dictionary<ulong, string> _botStatus = new();
    private readonly HashSet<ulong> _shopLeftThisRoom = new();
    private readonly HashSet<ulong> _chestOpenedThisRoom = new();
    private readonly HashSet<ulong> _actChangeVotedThisRoom = new();
    private readonly HashSet<ulong> _humanRewardsSeenThisRoom = new();
    private readonly HashSet<Reward> _skippedRewards = new();
    private readonly Queue<ManualBotCommand> _manualQueue = new();
    private readonly Dictionary<ulong, CachedBotRecommendation> _recCache = new();
    private readonly Dictionary<ulong, CoopYieldGuard> _botYieldGuards = new();
    private readonly Dictionary<ulong, SpireNetCycleGuard> _botCycleGuards = new();
    private readonly BotPredictionCache _predCache = new();
    private readonly Dictionary<ulong, CombatIdleDecision> _combatIdleCache = new();

    private readonly record struct CombatIdleDecision(ulong EffectiveFp, string StatusText, bool YieldingToHuman);

    private bool _hasCachedHudCombatFp;
    private ulong _cachedHudCombatKey;
    private List<BotStatusSnapshot>? _cachedHudCombatSnapshots;

    private RunState? _run;
    private RunContext? _runContext;
    private AbstractRoom? _lastRoom;
    private int _episodeId = 1;
    private int _stepId;

    /// <summary>Votes, chest opening and catch-up after the humans left a room are never slowed below this.</summary>
    private const int QuickActionDelayMs = 250;

    /// <summary>Throttle interval (~6.6 Hz, aligned with Sts2AiAutoPlay) for periodic AI state evaluation.</summary>
    private const int EvalIntervalMs = 150;

    // Pacing shared by all teammates.
    private long _lastActivityMs;
    private long _lastCombatEvalMs = long.MinValue;
    private long _lastNonCombatEvalMs = long.MinValue;
    private bool _hudInferencePending;
    private CombatState? _pacedCombat;
    private int _pacedRound;
    private long _turnOpenedMs;
    private bool _botsActedThisTurn;

    public bool HasCompletedHudPrediction => _hudInferencePending && _predCache.HasCompletedInFlight();

    public RemoteSeatDriver(FrameSource frames)
    {
        _frames = frames;
    }

    public void QueueManualPlayCard(ulong botId, CardModel card, Creature? target)
    {
        _manualQueue.Enqueue(new ManualBotCommand
        {
            BotId = botId,
            Kind = ManualCommandKind.PlayCard,
            Card = card,
            Target = target,
        });
    }

    public void QueueManualUsePotion(ulong botId, int slotIndex, Creature? target)
    {
        _manualQueue.Enqueue(new ManualBotCommand
        {
            BotId = botId,
            Kind = ManualCommandKind.UsePotion,
            PotionSlotIndex = slotIndex,
            Target = target,
        });
    }

    public void QueueManualEndTurn(ulong botId)
    {
        _manualQueue.Enqueue(new ManualBotCommand
        {
            BotId = botId,
            Kind = ManualCommandKind.EndTurn,
        });
    }

    public void ResetForNewRun(RunState? run = null)
    {
        _run = run;
        _runContext = run != null ? new RunContext(run, _counters) : null;
        _lastRoom = run?.CurrentRoom;
        _episodeId++;
        _stepId = 0;
        _lastActivityMs = 0;
        _lastCombatEvalMs = long.MinValue;
        _lastNonCombatEvalMs = long.MinValue;
        _hudInferencePending = false;
        _pacedCombat = null;
        _botStatus.Clear();
        _shopLeftThisRoom.Clear();
        _chestOpenedThisRoom.Clear();
        _actChangeVotedThisRoom.Clear();
        _humanRewardsSeenThisRoom.Clear();
        _skippedRewards.Clear();
        _manualQueue.Clear();
        _recCache.Clear();
        _botYieldGuards.Clear();
        _botCycleGuards.Clear();
        _predCache.Clear();
        _combatIdleCache.Clear();
        _hasCachedHudCombatFp = false;
        _cachedHudCombatSnapshots = null;
        RemoteChoiceRouter.ResetForRun();
        SpireAdvisor.SpireObsBridge.RegisterRunContextProvider(AiTeammateMod.ModId, () => _runContext);
    }

    public List<BotStatusSnapshot> BuildStatusSnapshots(
        RunState run,
        SpireNetModel? model = null,
        long nowMs = 0,
        Func<ulong, bool>? isBotExpanded = null)
    {
        CombatManager? cm = CombatManager.Instance;
        bool inCombat = cm != null && cm.IsInProgress;
        CombatState? cs = inCombat ? cm!.DebugOnlyGetState() : null;
        RunManager? rm = RunManager.Instance;

        ulong hudBoardFp = 0;
        bool canCacheHud = inCombat && cs != null && rm != null
            && !_hudInferencePending
            && !_predCache.HasCompletedInFlight()
            && TryComputeCombatFingerprint(cm!, rm, run, cs, out hudBoardFp);
        ulong hudCacheKey = 0;
        if (canCacheHud)
        {
            hudCacheKey = ComputeHudCacheKey(hudBoardFp, run, model, isBotExpanded);
            if (_hasCachedHudCombatFp && hudCacheKey == _cachedHudCombatKey && _cachedHudCombatSnapshots != null)
            {
                return _cachedHudCombatSnapshots;
            }
        }
        else if (!inCombat)
        {
            _hasCachedHudCombatFp = false;
            _cachedHudCombatSnapshots = null;
        }

        _hudInferencePending = false;

        var list = new List<BotStatusSnapshot>(3);
        IReadOnlyList<Player> players = run.Players;
        for (int s = 0; s < players.Count; s++)
        {
            Player p = players[s];
            if (!AiBotIds.IsBotId(p.NetId))
            {
                continue;
            }
            _botStatus.TryGetValue(p.NetId, out string? status);
            bool endedTurn = inCombat && cm!.IsPlayerReadyToEndTurn(p);
            PlayerCombatState? pcs = inCombat ? p.PlayerCombatState : null;

            var snap = new BotStatusSnapshot
            {
                BotId = p.NetId,
                Seat = s,
                Name = VirtualNetBridge.GetDisplayName(p.NetId),
                CharacterId = p.Character?.Id.Entry ?? "",
                Hp = p.Creature.CurrentHp,
                MaxHp = p.Creature.MaxHp,
                Block = inCombat ? p.Creature.Block : 0,
                Energy = pcs?.Energy ?? 0,
                MaxEnergy = p.MaxEnergy,
                InCombat = inCombat,
                EndedTurn = endedTurn,
                StatusText = status ?? TeammateLocalization.Current.StatusReady,
            };

            // Collapsed teammate cards do not display hand, potions, or recommendation stars; skip work for them.
            bool expanded = isBotExpanded == null || isBotExpanded(p.NetId);
            if (!expanded)
            {
                list.Add(snap);
                continue;
            }

            if (inCombat && pcs != null && cs != null && p.Creature.IsAlive)
            {
                IReadOnlyList<CardModel> hand = pcs.Hand.Cards;
                for (int i = 0; i < hand.Count; i++)
                {
                    CardModel card = hand[i];
                    var targets = CollectCardTargets(card, p, cs);
                    bool needsTarget = card.TargetType is TargetType.AnyEnemy or TargetType.AnyAlly;
                    bool playable = !endedTurn
                        && (needsTarget ? targets.Count > 0 : card.CanPlayTargeting(null));
                    string costText = card.EnergyCost.CostsX
                        ? "X"
                        : card.EnergyCost.GetAmountToSpend().ToString();

                    snap.HandCards.Add(new BotHandCardView
                    {
                        Card = card,
                        HandIndex = i,
                        Title = card.Title,
                        CostText = costText,
                        Playable = playable,
                        NeedsTarget = needsTarget,
                        ValidTargets = targets,
                    });
                }
            }

            IReadOnlyList<PotionModel?> slots = p.PotionSlots;
            bool beltOpen = p.Creature.IsAlive && p.CanUseOrRemovePotions && (rm == null || !rm.IsPotionUseLocked);
            for (int i = 0; i < slots.Count; i++)
            {
                PotionModel? pot = slots[i];
                if (pot == null)
                {
                    continue;
                }
                string title;
                try
                {
                    title = pot.Title.GetFormattedText();
                }
                catch
                {
                    title = pot.Id.Entry;
                }
                bool usageOk = inCombat
                    ? (pot.Usage is PotionUsage.CombatOnly or PotionUsage.AnyTime)
                    : pot.Usage == PotionUsage.AnyTime;
                var targets = CollectPotionTargets(pot, p, cs, inCombat);
                bool needsTarget = pot.TargetType == TargetType.AnyEnemy
                    || (pot.TargetType == TargetType.AnyPlayer && pot.CanThrowAtAlly());
                bool usable = beltOpen
                    && !pot.IsQueued
                    && usageOk
                    && pot.PassesCustomUsabilityCheck
                    && (!inCombat || !endedTurn)
                    && (needsTarget ? targets.Count > 0 : pot.IsValidTarget(pot.TargetType is TargetType.Self or TargetType.AnyPlayer ? p.Creature : null));

                snap.Potions.Add(new BotPotionView
                {
                    Potion = pot,
                    SlotIndex = i,
                    Title = title,
                    Usable = usable,
                    NeedsTarget = needsTarget,
                    ValidTargets = targets,
                });
            }

            if (inCombat && !endedTurn && model != null && rm != null && cs != null && p.Creature.IsAlive)
            {
                AnnotateCombatRecommendation(cm!, rm, run, cs, p, s, model, snap, nowMs);
            }

            list.Add(snap);
        }
        if (canCacheHud && !_hudInferencePending)
        {
            _hasCachedHudCombatFp = true;
            _cachedHudCombatKey = hudCacheKey;
            _cachedHudCombatSnapshots = list;
        }
        else if (inCombat)
        {
            _hasCachedHudCombatFp = false;
        }
        return list;
    }

    private ulong ComputeHudCacheKey(
        ulong boardFp,
        RunState run,
        SpireNetModel? model,
        Func<ulong, bool>? isBotExpanded)
    {
        ulong h = boardFp;
        h ^= unchecked((uint)(model == null ? 0 : RuntimeHelpers.GetHashCode(model))) * 0x9E3779B97F4A7C15UL;
        h ^= unchecked((uint)StringComparer.Ordinal.GetHashCode(AiTeammateMod.GameLanguage)) * 1099511628211UL;
        IReadOnlyList<Player> players = run.Players;
        for (int i = 0; i < players.Count; i++)
        {
            ulong netId = players[i].NetId;
            if (!AiBotIds.IsBotId(netId))
            {
                continue;
            }
            bool exp = isBotExpanded == null || isBotExpanded(netId);
            h = (h ^ (exp ? 1UL : 0UL)) * 1099511628211UL;
            if (_botStatus.TryGetValue(netId, out string? st) && st != null)
            {
                h = (h ^ unchecked((uint)StringComparer.Ordinal.GetHashCode(st))) * 1099511628211UL;
            }
        }
        return h;
    }

    private static bool TryComputeCombatFingerprint(
        CombatManager cm,
        RunManager rm,
        RunState run,
        CombatState cs,
        out ulong fingerprint)
    {
        if (!CoreApiVersion.Supports(requiredMajor: 1, minMinor: 2))
        {
            fingerprint = 0;
            return false;
        }
        fingerprint = ComputeCombatFingerprintCore(cm, rm, run, cs);
        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong ComputeCombatFingerprintCore(CombatManager cm, RunManager rm, RunState run, CombatState cs)
        => CombatStateFingerprint.ComputeCombatState(cm, rm, run, cs);

    private void AnnotateCombatRecommendation(
        CombatManager cm,
        RunManager rm,
        RunState run,
        CombatState cs,
        Player bot,
        int seat,
        SpireNetModel model,
        BotStatusSnapshot snap,
        long nowMs)
    {
        string key = BuildCombatRecommendKey(cm, run, cs, bot, snap);
        if (!_recCache.TryGetValue(bot.NetId, out CachedBotRecommendation? rec) || !string.Equals(rec.StateKey, key, StringComparison.Ordinal))
        {
            rec = TryComputeCombatRecommendationAsync(cm, rm, run, bot, seat, model, key, nowMs);
            if (rec != null)
            {
                _recCache[bot.NetId] = rec;
            }
        }
        if (rec == null || rec.Verb == Verb.Invalid)
        {
            return;
        }
        if (rec.Verb == Verb.PlayCard && rec.Card != null)
        {
            for (int i = 0; i < snap.HandCards.Count; i++)
            {
                if (ReferenceEquals(snap.HandCards[i].Card, rec.Card))
                {
                    snap.HandCards[i].IsRecommended = true;
                    snap.HandCards[i].RecommendProb = rec.Probability;
                    snap.HandCards[i].RecommendTargetName = rec.TargetName;
                    break;
                }
            }
        }
        else if (rec.Verb == Verb.UsePotion && rec.PotionSlot >= 0)
        {
            for (int i = 0; i < snap.Potions.Count; i++)
            {
                if (snap.Potions[i].SlotIndex == rec.PotionSlot)
                {
                    snap.Potions[i].IsRecommended = true;
                    snap.Potions[i].RecommendProb = rec.Probability;
                    snap.Potions[i].RecommendTargetName = rec.TargetName;
                    break;
                }
            }
        }
        else if (rec.Verb == Verb.EndTurn)
        {
            snap.EndTurnRecommended = true;
            snap.EndTurnRecommendProb = rec.Probability;
        }
    }

    private static string BuildCombatRecommendKey(CombatManager cm, RunState run, CombatState cs, Player bot, BotStatusSnapshot snap)
    {
        var sb = new System.Text.StringBuilder(256);
        sb.Append(bot.PlayerCombatState?.TurnNumber ?? cs.RoundNumber).Append('|').Append(bot.NetId).Append('|')
          .Append(snap.Hp).Append('/').Append(snap.Block).Append('|')
          .Append(snap.Energy).Append('|');
        AppendCreaturePowers(sb, bot.Creature);
        sb.Append('|');
        for (int i = 0; i < snap.HandCards.Count; i++)
        {
            sb.Append(snap.HandCards[i].Card.Id.Entry).Append(snap.HandCards[i].CostText).Append(snap.HandCards[i].Playable ? '1' : '0').Append(',');
        }
        sb.Append('|');
        for (int i = 0; i < snap.Potions.Count; i++)
        {
            sb.Append(snap.Potions[i].SlotIndex).Append(snap.Potions[i].Potion.Id.Entry).Append(snap.Potions[i].Usable ? '1' : '0').Append(',');
        }
        sb.Append('|');
        IReadOnlyList<Player> players = run.Players;
        for (int i = 0; i < players.Count; i++)
        {
            Player ally = players[i];
            if (ally.NetId == bot.NetId)
            {
                continue;
            }
            PlayerCombatState? apcs = ally.PlayerCombatState;
            sb.Append(ally.Creature.CurrentHp).Append('/').Append(ally.Creature.Block).Append(':')
              .Append(apcs?.Energy ?? 0).Append(':').Append(apcs?.Hand.Cards.Count ?? 0).Append(':')
              .Append(cm.IsPlayerReadyToEndTurn(ally) ? '1' : '0').Append(':');
            AppendCreaturePowers(sb, ally.Creature);
            sb.Append(',');
        }
        sb.Append('|');
        foreach (Creature e in cs._enemies)
        {
            sb.Append(e.CurrentHp).Append('/').Append(e.Block).Append(':');
            AppendCreaturePowers(sb, e);
            sb.Append(',');
        }
        return sb.ToString();
    }

    private static void AppendCreaturePowers(System.Text.StringBuilder sb, Creature creature)
    {
        IReadOnlyList<PowerModel> powers = creature.Powers;
        for (int i = 0; i < powers.Count; i++)
        {
            PowerModel pw = powers[i];
            sb.Append(pw.Id.Entry).Append('=').Append(pw.Amount).Append(';');
        }
    }

    private CachedBotRecommendation? TryComputeCombatRecommendationAsync(
        CombatManager cm,
        RunManager rm,
        RunState run,
        Player bot,
        int seat,
        SpireNetModel model,
        string stateKey,
        long nowMs)
    {
        try
        {
            if (_predCache.IsWaitingForInFlight(bot.NetId))
            {
                _hudInferencePending = true;
                return null;
            }
            if (CombatReadiness.Engine(cm, rm, out _) != NotReady.Ready)
            {
                return null;
            }
            if (_runContext == null)
            {
                _runContext = new RunContext(run, _counters);
            }
            NotReady status = CombatDecision.EnumerateForSeat(cm, rm, run, seat, _combatCtx, _decision, includeOtherSeatsReadOnly: true);
            if (status != NotReady.Ready || _decision.Actions.Count == 0)
            {
                return null;
            }
            SpireAdvisor.SpireObsBridge.SealDecision(_decision, _runContext);
            _frames.SetResetFlags(model.ResetFlags);
            byte[] frame = _frames.Encode(_decision, _episodeId, ++_stepId, autoSteps: 0);
            ulong frameHash = FrameSource.ContentHash(frame);
            int[] filteredBans = SpireNetCycleGuard.FilterExtraBans(BuildBotBans(_decision, run, bot, seat), _decision.Actions.Count);

            BotPredictionStatus predStatus = _predCache.TryGetOrStart(
                bot.NetId,
                model,
                frameHash,
                filteredBans,
                () => StartModelPrediction(model, frame, filteredBans),
                nowMs,
                out SpireNetPrediction? pred,
                out _);
            if (predStatus == BotPredictionStatus.Pending)
            {
                _hudInferencePending = true;
                return null;
            }
            if (predStatus != BotPredictionStatus.Ready || pred == null)
            {
                return null;
            }

            var candidates = new List<SeatActionCandidate>(_decision.Actions.Count);
            for (int i = 0; i < _decision.Actions.Count; i++)
            {
                LegalAction a = _decision.Actions[i];
                candidates.Add(new SeatActionCandidate(i, a.Seat, a.Verb == Verb.EndTurn));
            }
            int bestIdx = TeammateDecisionLogic.SelectBestBotAction(
                pred.Logits, candidates, seat, isCombat: true, humanReadyToEndTurn: true,
                TeammateCombatCoopMode.PlayTogether, filteredBans);
            if (bestIdx < 0 || bestIdx >= _decision.Actions.Count)
            {
                return null;
            }
            LegalAction chosen = _decision.Actions[bestIdx];
            float prob = bestIdx < pred.Probabilities.Length ? pred.Probabilities[bestIdx] : 0f;
            string targetName = chosen.Target.Kind == RefKind.Creature ? (chosen.Target.Creature?.Name ?? "") : "";
            return new CachedBotRecommendation
            {
                StateKey = stateKey,
                Verb = chosen.Verb,
                Card = chosen.Verb == Verb.PlayCard ? chosen.Source.Card : null,
                PotionSlot = chosen.Verb == Verb.UsePotion ? chosen.Source.Index : -1,
                TargetName = targetName,
                Probability = prob,
            };
        }
        catch
        {
            return null;
        }
    }

    private static Task<SpireNetPrediction> StartModelPrediction(SpireNetModel model, byte[] frameBytes, int[] filteredBans)
    {
        int[] bansCopy = filteredBans.Length == 0 ? Array.Empty<int>() : (int[])filteredBans.Clone();
        return Task.Run(() => model.Predict(SpireNetFrame.Parse(frameBytes), bansCopy));
    }

    private static Task<SpireNetPrediction> StartModelPrediction(SpireNetModel model, SpireNetFrame parsedFrame, int[] filteredBans)
    {
        int[] bansCopy = filteredBans.Length == 0 ? Array.Empty<int>() : (int[])filteredBans.Clone();
        return Task.Run(() => model.Predict(parsedFrame, bansCopy));
    }

    private static List<BotTargetView> CollectCardTargets(CardModel card, Player owner, CombatState cs)
    {
        var list = new List<BotTargetView>(4);
        if (card.TargetType == TargetType.AnyEnemy)
        {
            foreach (Creature e in cs._enemies)
            {
                if (e.IsAlive && e.IsHittable && card.CanPlayTargeting(e))
                {
                    list.Add(new BotTargetView
                    {
                        Creature = e,
                        Label = $"{e.Name} ({e.CurrentHp}/{e.MaxHp})",
                        IsEnemy = true,
                    });
                }
            }
        }
        else if (card.TargetType == TargetType.AnyAlly)
        {
            foreach (Creature a in cs._allies)
            {
                if (a.IsPlayer && !ReferenceEquals(a, owner.Creature) && a.IsAlive && card.CanPlayTargeting(a))
                {
                    list.Add(new BotTargetView
                    {
                        Creature = a,
                        Label = $"{a.Name} ({a.CurrentHp}/{a.MaxHp})",
                        IsEnemy = false,
                    });
                }
            }
        }
        return list;
    }

    private static List<BotTargetView> CollectPotionTargets(PotionModel potion, Player owner, CombatState? cs, bool inCombat)
    {
        var list = new List<BotTargetView>(4);
        if (potion.TargetType == TargetType.AnyEnemy && inCombat && cs != null)
        {
            foreach (Creature e in cs._enemies)
            {
                if (e.IsAlive && e.IsHittable && potion.IsValidTarget(e))
                {
                    list.Add(new BotTargetView
                    {
                        Creature = e,
                        Label = $"{e.Name} ({e.CurrentHp}/{e.MaxHp})",
                        IsEnemy = true,
                    });
                }
            }
        }
        else if (potion.TargetType == TargetType.AnyPlayer && potion.CanThrowAtAlly())
        {
            IEnumerable<Creature> allies = inCombat && cs != null
                ? cs._allies.Where(a => a.IsPlayer)
                : owner.RunState.Players.Select(p => p.Creature);
            foreach (Creature a in allies)
            {
                if (a.IsAlive && potion.IsValidTarget(a))
                {
                    list.Add(new BotTargetView
                    {
                        Creature = a,
                        Label = $"{a.Name} ({a.CurrentHp}/{a.MaxHp})",
                        IsEnemy = false,
                    });
                }
            }
        }
        return list;
    }

    public void Step(RunManager rm, RunState run, NetHostGameService host, SpireNetModel model, TeammatePreferences prefs, long nowMs)
    {
        if (!ReferenceEquals(_run, run))
        {
            ResetForNewRun(run);
        }
        if (!ReferenceEquals(_lastRoom, run.CurrentRoom))
        {
            _lastRoom = run.CurrentRoom;
            _lastNonCombatEvalMs = long.MinValue;
            _shopLeftThisRoom.Clear();
            _chestOpenedThisRoom.Clear();
            _actChangeVotedThisRoom.Clear();
            _humanRewardsSeenThisRoom.Clear();
            _skippedRewards.Clear();
            RemoteChoiceRouter.ResetForRoom();
        }
        if (_runContext == null)
        {
            _runContext = new RunContext(run, _counters);
            SpireAdvisor.SpireObsBridge.RegisterRunContextProvider(AiTeammateMod.ModId, () => _runContext);
        }

        VirtualNetBridge.EnsureQueueRelayHooked(rm);

        // Priority 0: Always execute manual player commands immediately (even while AI is paused!).
        if (_manualQueue.Count > 0 && TryExecuteNextManualCommand(rm, run, host, nowMs))
        {
            return;
        }

        // Priority 1: Always resolve pending remote player choices first so the lockstep queue never stalls.
        if (RemoteChoiceRouter.TryPeek(out RemoteChoiceRouter.PendingRemoteChoice pending))
        {
            if (ResolvePendingRemoteChoice(rm, run, host, model, pending, nowMs))
            {
                _lastActivityMs = nowMs;
            }
            return;
        }

        if (prefs.Paused)
        {
            MarkAllBotsStatus(run, TeammateLocalization.Current.StatusPaused);
            return;
        }

        // Priority 2: Combat
        CombatManager cm = CombatManager.Instance;
        if (cm != null && cm.IsInProgress)
        {
            StepCombat(cm, rm, run, host, model, prefs, nowMs);
            return;
        }

        // Priority 3: Non-combat rooms & map voting
        StepNonCombat(rm, run, host, model, prefs, nowMs);
    }

    private bool TryExecuteNextManualCommand(RunManager rm, RunState run, NetHostGameService host, long nowMs)
    {
        ManualBotCommand cmd = _manualQueue.Dequeue();
        Player? bot = null;
        for (int i = 0; i < run.Players.Count; i++)
        {
            if (run.Players[i].NetId == cmd.BotId)
            {
                bot = run.Players[i];
                break;
            }
        }
        if (bot == null || bot.Creature.IsDead)
        {
            return false;
        }

        CombatManager? cm = CombatManager.Instance;
        bool inCombat = cm != null && cm.IsInProgress;
        TeammateStrings loc = TeammateLocalization.Current;

        try
        {
            switch (cmd.Kind)
            {
                case ManualCommandKind.PlayCard:
                {
                    if (!inCombat || cmd.Card == null || cm!.IsPlayerReadyToEndTurn(bot))
                    {
                        return false;
                    }
                    if (!cmd.Card.CanPlayTargeting(cmd.Target))
                    {
                        return false;
                    }
                    VirtualNetBridge.SendActionFromBot(host, rm, bot.NetId, new PlayCardAction(cmd.Card, cmd.Target));
                    _lastActivityMs = nowMs;
                    _botStatus[bot.NetId] = loc.StatusCmdCard(cmd.Card.Title);
                    return true;
                }
                case ManualCommandKind.UsePotion:
                {
                    if (!bot.CanUseOrRemovePotions || rm.IsPotionUseLocked || (inCombat && cm!.IsPlayerReadyToEndTurn(bot)))
                    {
                        return false;
                    }
                    PotionModel? pot = bot.GetPotionAtSlotIndex(cmd.PotionSlotIndex);
                    if (pot == null || pot.IsQueued || !pot.PassesCustomUsabilityCheck)
                    {
                        return false;
                    }
                    bool usageOk = inCombat
                        ? (pot.Usage is PotionUsage.CombatOnly or PotionUsage.AnyTime)
                        : pot.Usage == PotionUsage.AnyTime;
                    if (!usageOk)
                    {
                        return false;
                    }
                    Creature? target = cmd.Target;
                    if (target == null && pot.TargetType is TargetType.Self or TargetType.AnyPlayer && pot.IsValidTarget(bot.Creature))
                    {
                        target = bot.Creature;
                    }
                    if (!pot.IsValidTarget(target))
                    {
                        return false;
                    }
                    VirtualNetBridge.SendActionFromBot(host, rm, bot.NetId, new UsePotionAction(pot, target, inCombat));
                    _lastActivityMs = nowMs;
                    _botStatus[bot.NetId] = loc.StatusCmdPotion;
                    return true;
                }
                case ManualCommandKind.EndTurn:
                {
                    if (!inCombat || cm!.IsPlayerReadyToEndTurn(bot))
                    {
                        return false;
                    }
                    int turn = bot.PlayerCombatState?.TurnNumber ?? cm.DebugOnlyGetState()?.RoundNumber ?? 1;
                    VirtualNetBridge.SendActionFromBot(host, rm, bot.NetId, new EndPlayerTurnAction(bot, turn));
                    _lastActivityMs = nowMs;
                    _botStatus[bot.NetId] = loc.StatusCmdEndTurn;
                    return true;
                }
            }
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[Sts2AiTeammate] Manual command {cmd.Kind} failed for bot {bot.NetId}: {ex.Message}");
        }
        return false;
    }

    private void MarkAllBotsStatus(RunState run, string text)
    {
        for (int i = 0; i < run.Players.Count; i++)
        {
            if (AiBotIds.IsBotId(run.Players[i].NetId))
            {
                _botStatus[run.Players[i].NetId] = text;
            }
        }
    }

    private void StepCombat(CombatManager cm, RunManager rm, RunState run, NetHostGameService host, SpireNetModel model, TeammatePreferences prefs, long nowMs)
    {
        TeammateStrings loc = TeammateLocalization.Current;
        IReadOnlyList<Player> players = run.Players;
        bool humanReadyToEndTurn = true;
        for (int s = 0; s < players.Count; s++)
        {
            Player p = players[s];
            if (!AiBotIds.IsBotId(p.NetId) && p.Creature.IsAlive && !cm.IsPlayerReadyToEndTurn(p))
            {
                humanReadyToEndTurn = false;
                break;
            }
        }
        CombatState? cs = cm.DebugOnlyGetState();
        int roundNum = cs?.RoundNumber ?? 1;
        ulong turnKey = ((ulong)(uint)_episodeId << 32) | (uint)roundNum;

        // Cards still resolving (human or AI), draws and enemy turns restart the shared gap.
        if (CombatReadiness.Engine(cm, rm, out _) != NotReady.Ready)
        {
            _lastActivityMs = nowMs;
            return;
        }
        if (!ReferenceEquals(_pacedCombat, cs) || _pacedRound != roundNum)
        {
            _pacedCombat = cs;
            _pacedRound = roundNum;
            _turnOpenedMs = nowMs;
            _botsActedThisTurn = false;
        }
        bool pacingReady = TeammateDecisionLogic.IsCombatPacingReady(
            nowMs, _lastActivityMs, _turnOpenedMs, _botsActedThisTurn, prefs.ActionDelayMs);
        if (!pacingReady)
        {
            return;
        }

        // Throttle periodic combat evaluation (~6.6 Hz), except wake immediately when an in-flight
        // background prediction finishes so AI responsiveness stays crisp without blocking every frame.
        if (!_predCache.HasCompletedInFlight()
            && _lastCombatEvalMs != long.MinValue
            && nowMs - _lastCombatEvalMs < EvalIntervalMs)
        {
            return;
        }
        _lastCombatEvalMs = nowMs;

        int choosingHumanSeat = -1;
        for (int s = 0; s < players.Count; s++)
        {
            Player p = players[s];
            if (!AiBotIds.IsBotId(p.NetId) && p.Creature.IsAlive && IsSeatGatheringChoice(rm, p.NetId))
            {
                choosingHumanSeat = s;
                break;
            }
        }

        // Anti-deadlock fallback if two AI bots yield to each other in a cycle (never used when yielding to human).
        Player? aiCycleFallbackBot = null;
        LegalAction aiCycleFallbackAction = default;
        float aiCycleFallbackProb = -1f;
        bool anyHumanYield = false;
        bool anyBotPendingInference = false;

        ulong rawBoardFp = 0;
        bool hasBoardFp = cs != null && TryComputeCombatFingerprint(cm, rm, run, cs, out rawBoardFp);
        ulong effectiveFp = 0;
        if (hasBoardFp)
        {
            effectiveFp = rawBoardFp;
            effectiveFp ^= unchecked((uint)_episodeId) * 0x9E3779B97F4A7C15UL;
            effectiveFp ^= unchecked((uint)RuntimeHelpers.GetHashCode(model)) * 1099511628211UL;
            effectiveFp ^= ((ulong)(int)prefs.CombatCoopMode << 32) ^ (humanReadyToEndTurn ? 1UL : 0UL) ^ ((ulong)(uint)(choosingHumanSeat + 2) << 40);
        }

        for (int seat = 0; seat < players.Count; seat++)
        {
            Player bot = players[seat];
            if (!AiBotIds.IsBotId(bot.NetId))
            {
                continue;
            }
            if (bot.Creature.IsDead)
            {
                _botStatus[bot.NetId] = loc.StatusDown;
                continue;
            }
            if (cm.IsPlayerReadyToEndTurn(bot))
            {
                _botStatus[bot.NetId] = loc.StatusEndedTurn;
                continue;
            }

            // PlayerFirst mode: defer completely before enumerating/encoding until human ends turn.
            if (prefs.CombatCoopMode == TeammateCombatCoopMode.PlayerFirst && !humanReadyToEndTurn)
            {
                _botStatus[bot.NetId] = loc.StatusWaitingYou;
                continue;
            }

            // Fast zero-Hook skip when this bot already evaluated this exact combat state and is waiting on human.
            if (hasBoardFp
                && _combatIdleCache.TryGetValue(bot.NetId, out CombatIdleDecision cachedIdle)
                && cachedIdle.EffectiveFp == effectiveFp)
            {
                _botStatus[bot.NetId] = cachedIdle.StatusText;
                if (cachedIdle.YieldingToHuman)
                {
                    anyHumanYield = true;
                }
                continue;
            }

            if (_predCache.IsWaitingForInFlight(bot.NetId))
            {
                anyBotPendingInference = true;
                continue;
            }

            NotReady status = CombatDecision.EnumerateForSeat(cm, rm, run, seat, _combatCtx, _decision, includeOtherSeatsReadOnly: true);
            if (status != NotReady.Ready || _decision.Actions.Count == 0)
            {
                continue;
            }

            SpireAdvisor.SpireObsBridge.SealDecision(_decision, _runContext!);

            _frames.SetResetFlags(model.ResetFlags);
            byte[] frame = _frames.Encode(_decision, _episodeId, ++_stepId, autoSteps: 0);
            ulong stateHash = FrameSource.ContentHash(frame);
            int[] filteredBans = SpireNetCycleGuard.FilterExtraBans(BuildBotBans(_decision, run, bot, seat), _decision.Actions.Count);

            BotPredictionStatus predStatus = _predCache.TryGetOrStart(
                bot.NetId,
                model,
                stateHash,
                filteredBans,
                () => StartModelPrediction(model, frame, filteredBans),
                nowMs,
                out SpireNetPrediction? pred,
                out string? predErr);
            if (predStatus == BotPredictionStatus.Pending)
            {
                anyBotPendingInference = true;
                continue;
            }
            if (predStatus != BotPredictionStatus.Ready || pred == null)
            {
                if (!string.IsNullOrEmpty(predErr))
                {
                    GD.PrintErr($"[Sts2AiTeammate] Combat inference failed for seat {seat}: {predErr}");
                }
                continue;
            }

            // Evaluate shared CoopYieldGuard (unlimited wait for human players; joint turn-order priority across AI bots).
            int n = _decision.Actions.Count;
            int[] actionSeats = new int[n];
            bool[] actionIsEndTurn = new bool[n];
            bool[] actionIsYieldable = new bool[n];
            var candidates = new List<SeatActionCandidate>(n);
            for (int i = 0; i < n; i++)
            {
                LegalAction a = _decision.Actions[i];
                actionSeats[i] = a.Seat;
                actionIsEndTurn[i] = a.Verb == Verb.EndTurn;
                actionIsYieldable[i] = a.Seat != seat && a.Verb is Verb.PlayCard or Verb.UsePotion;
                candidates.Add(new SeatActionCandidate(i, a.Seat, a.Verb == Verb.EndTurn));
            }

            int chosenIdx = TeammateDecisionLogic.SelectBestBotAction(
                pred.Logits,
                candidates,
                seat,
                isCombat: true,
                humanReadyToEndTurn,
                prefs.CombatCoopMode,
                filteredBans);

            if (chosenIdx < 0 || chosenIdx >= n)
            {
                _botStatus[bot.NetId] = loc.StatusWaitingYou;
                if (hasBoardFp)
                {
                    _combatIdleCache[bot.NetId] = new CombatIdleDecision(effectiveFp, loc.StatusWaitingYou, YieldingToHuman: false);
                }
                continue;
            }

            if (!_botYieldGuards.TryGetValue(bot.NetId, out CoopYieldGuard? yieldGuard))
            {
                // Unlimited wait (long.MaxValue) so AI teammates wait indefinitely for human players (no 10s cap).
                yieldGuard = new CoopYieldGuard(timeoutMs: long.MaxValue);
                _botYieldGuards[bot.NetId] = yieldGuard;
            }

            CoopYieldDecision yieldDec = yieldGuard.Evaluate(
                seat,
                actionSeats,
                actionIsEndTurn,
                actionIsYieldable,
                pred.Probabilities,
                stateHash,
                turnKey,
                nowMs,
                yieldEnabled: true,
                choosingTeammateSeat: choosingHumanSeat);

            if (yieldDec.ShouldYield)
            {
                int yieldTargetSeat = yieldDec.TeammateSeat >= 0 ? yieldDec.TeammateSeat : choosingHumanSeat;
                bool yieldingToHuman = yieldTargetSeat >= 0
                    && yieldTargetSeat < players.Count
                    && !AiBotIds.IsBotId(players[yieldTargetSeat].NetId);

                string yieldLabel = FormatYieldActionLabel(_decision, yieldDec.TeammateActionIndex, loc);
                string yieldStatus = string.IsNullOrEmpty(yieldLabel)
                    ? loc.StatusWaitingYou
                    : loc.StatusYieldTo(yieldLabel);
                _botStatus[bot.NetId] = yieldStatus;

                if (yieldingToHuman)
                {
                    anyHumanYield = true;
                    if (hasBoardFp)
                    {
                        _combatIdleCache[bot.NetId] = new CombatIdleDecision(effectiveFp, yieldStatus, YieldingToHuman: true);
                    }
                }
                else
                {
                    float selfProb = chosenIdx < pred.Probabilities.Length ? pred.Probabilities[chosenIdx] : 0f;
                    if (selfProb > aiCycleFallbackProb)
                    {
                        aiCycleFallbackProb = selfProb;
                        aiCycleFallbackBot = bot;
                        aiCycleFallbackAction = _decision.Actions[chosenIdx];
                    }
                }
                continue;
            }

            LegalAction action = _decision.Actions[chosenIdx];
            if (action.Seat != seat)
            {
                continue;
            }

            if (DispatchCombatAction(host, rm, bot, action))
            {
                _combatIdleCache.Clear();
                _lastActivityMs = nowMs;
                _botsActedThisTurn = true;
                _botStatus[bot.NetId] = FormatCombatStatus(action, loc);
                // Dispatch at most one bot action per tick for smooth readability & lockstep cleanliness.
                return;
            }
        }

        // Anti-deadlock breaker: if AI bots only yielded to each other (never to a human), let the highest-prob bot go.
        if (!anyHumanYield && !anyBotPendingInference && aiCycleFallbackBot != null)
        {
            if (DispatchCombatAction(host, rm, aiCycleFallbackBot, aiCycleFallbackAction))
            {
                _combatIdleCache.Clear();
                _lastActivityMs = nowMs;
                _botsActedThisTurn = true;
                _botStatus[aiCycleFallbackBot.NetId] = FormatCombatStatus(aiCycleFallbackAction, loc);
            }
        }
    }

    private static bool IsSeatGatheringChoice(RunManager rm, ulong ownerId)
    {
        var queueSet = rm.ActionQueueSet;
        if (queueSet == null || !queueSet._isInCombat)
        {
            return false;
        }
        var queues = queueSet._actionQueues;
        for (int i = 0; i < queues.Count; i++)
        {
            var q = queues[i];
            if (q.ownerId != ownerId)
            {
                continue;
            }
            for (int j = 0; j < q.actions.Count; j++)
            {
                if (q.actions[j].State == MegaCrit.Sts2.Core.Entities.Actions.GameActionState.GatheringPlayerChoice)
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static string FormatYieldActionLabel(Decision decision, int actionIndex, TeammateStrings loc)
    {
        if (actionIndex < 0 || actionIndex >= decision.Actions.Count)
        {
            return string.Empty;
        }
        LegalAction a = decision.Actions[actionIndex];
        return a.Verb switch
        {
            Verb.PlayCard => a.Source.Card?.Title ?? string.Empty,
            Verb.UsePotion => loc.StatusUsedPotion,
            _ => string.Empty,
        };
    }

    private bool DispatchCombatAction(NetHostGameService host, RunManager rm, Player bot, LegalAction action)
    {
        try
        {
            switch (action.Verb)
            {
                case Verb.PlayCard:
                {
                    CardModel card = action.Source.Card;
                    Creature? target = action.Target.Kind == RefKind.Creature ? action.Target.Creature : null;
                    if (!card.CanPlayTargeting(target))
                    {
                        return false;
                    }
                    VirtualNetBridge.SendActionFromBot(host, rm, bot.NetId, new PlayCardAction(card, target));
                    return true;
                }
                case Verb.UsePotion:
                {
                    PotionModel? potion = bot.GetPotionAtSlotIndex(action.Source.Index);
                    if (potion == null)
                    {
                        return false;
                    }
                    Creature? target = action.Target.Kind == RefKind.Creature ? action.Target.Creature : null;
                    if (target == null && potion.IsValidTarget(bot.Creature))
                    {
                        target = bot.Creature;
                    }
                    VirtualNetBridge.SendActionFromBot(host, rm, bot.NetId, new UsePotionAction(potion, target, isCombatInProgress: true));
                    return true;
                }
                case Verb.DiscardPotion:
                {
                    VirtualNetBridge.SendActionFromBot(host, rm, bot.NetId, new DiscardPotionGameAction(bot, (uint)action.Source.Index, isCombatInProgress: true));
                    return true;
                }
                case Verb.EndTurn:
                {
                    CombatState? cs = CombatManager.Instance.DebugOnlyGetState();
                    int turn = bot.PlayerCombatState?.TurnNumber ?? cs?.RoundNumber ?? 1;
                    VirtualNetBridge.SendActionFromBot(host, rm, bot.NetId, new EndPlayerTurnAction(bot, turn));
                    return true;
                }
                default:
                    return false;
            }
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[Sts2AiTeammate] DispatchCombatAction({action.Verb}) failed for seat {action.Seat}: {ex.Message}");
            return false;
        }
    }

    private void StepNonCombat(RunManager rm, RunState run, NetHostGameService host, SpireNetModel model, TeammatePreferences prefs, long nowMs)
    {
        TeammateStrings loc = TeammateLocalization.Current;
        AbstractRoom? room = run.CurrentRoom;
        IReadOnlyList<Player> players = run.Players;

        bool lastBoss = IsLastBossOfAct(run);
        bool humansLeft = true;
        for (int s = 0; s < players.Count; s++)
        {
            Player p = players[s];
            if (AiBotIds.IsBotId(p.NetId) || !p.Creature.IsAlive)
            {
                continue;
            }
            if (HasRewardsOpen(rm, s))
            {
                _humanRewardsSeenThisRoom.Add(p.NetId);
            }
            humansLeft &= HasLeftRoom(rm, run, s, lastBoss);
        }

        if (!TeammateDecisionLogic.IsPacingReady(nowMs, _lastActivityMs, Math.Min(prefs.ActionDelayMs, QuickActionDelayMs)))
        {
            return;
        }
        if (!_predCache.HasCompletedInFlight()
            && _lastNonCombatEvalMs != long.MinValue
            && nowMs - _lastNonCombatEvalMs < EvalIntervalMs)
        {
            return;
        }
        _lastNonCombatEvalMs = nowMs;

        // Votes and chests only need the quick delay. Other room actions use the shared gap while a human is
        // still in the room, and catch up quickly once they have all left so nobody waits for the party.
        bool gapElapsed = humansLeft || TeammateDecisionLogic.IsPacingReady(nowMs, _lastActivityMs, prefs.ActionDelayMs);

        for (int seat = 0; seat < players.Count; seat++)
        {
            Player bot = players[seat];
            if (!AiBotIds.IsBotId(bot.NetId))
            {
                continue;
            }

            // 1. Check open reward stack for this bot first.
            if (HasRewardsOpen(rm, seat))
            {
                var stack = rm.RewardsSetSynchronizer!._rewardStates[seat].rewardsStack;
                // Combat rewards can open for bots before the human's screen exists, so an empty human stack
                // only counts after it has been seen open.
                bool terminal = stack[stack.Count - 1].set.Room is CombatRoom;
                bool humansDone = AllHumans(run, s => HasLeftRoom(rm, run, s, lastBoss)
                    || (!HasRewardsOpen(rm, s) && (!terminal || _humanRewardsSeenThisRoom.Contains(players[s].NetId))));
                if (HoldBot(bot, humansDone, gapElapsed, loc))
                {
                    continue;
                }
                if (TryStepBotRewards(rm, run, host, model, bot, seat, nowMs, loc, out bool rewardsPending))
                {
                    _lastActivityMs = nowMs;
                    return;
                }
                if (rewardsPending)
                {
                    continue;
                }
            }

            // 2. Room-specific actions. Each returns true while the bot is not done with the room.
            bool acted = false;
            bool roomPending = room switch
            {
                TreasureRoom tr => TryStepBotTreasure(rm, run, host, model, tr, bot, seat, nowMs, loc, out acted),
                RestSiteRoom => TryStepBotRest(rm, run, host, model, bot, seat, lastBoss, gapElapsed, nowMs, loc, out acted),
                MerchantRoom => TryStepBotShop(rm, run, host, model, bot, seat, humansLeft, gapElapsed, nowMs, loc, out acted),
                EventRoom => TryStepBotEvent(rm, run, host, model, prefs, bot, seat, lastBoss, gapElapsed, nowMs, loc, out acted),
                _ => false,
            };

            if (acted)
            {
                _lastActivityMs = nowMs;
                return;
            }
            if (roomPending)
            {
                continue;
            }

            // 3. Act-change vote after defeating the final boss of the current act (Act 1 -> 2, Act 2 -> 3, Victory).
            if (lastBoss)
            {
                if (HoldBot(bot, humansLeft, gapElapsed: true, loc))
                {
                    continue;
                }
                if (TryStepBotActChange(rm, run, host, bot, seat, loc))
                {
                    _lastActivityMs = nowMs;
                    return;
                }
                continue;
            }

            // 4. Map voting when room is finished and travel is allowed.
            if (TryStepBotMapVote(rm, run, host, model, prefs, bot, seat, nowMs, loc))
            {
                _lastActivityMs = nowMs;
                return;
            }
        }
    }

    private static bool HasRewardsOpen(RunManager rm, int seat)
    {
        RewardsSetSynchronizer? rss = rm.RewardsSetSynchronizer;
        return rss != null && seat < rss._rewardStates.Count && rss._rewardStates[seat].rewardsStack.Count > 0;
    }

    /// <summary>A player has left the room once they voted for the next map point (or next act).</summary>
    private static bool HasLeftRoom(RunManager rm, RunState run, int seat, bool lastBoss)
    {
        if (rm.MapSelectionSynchronizer?.GetVote(run.Players[seat]) != null)
        {
            return true;
        }
        ActChangeSynchronizer? actSync = rm.ActChangeSynchronizer;
        return lastBoss && actSync != null && seat < actSync._readyPlayers.Count && actSync._readyPlayers[seat];
    }

    private static bool AllHumans(RunState run, Func<int, bool> isDone)
    {
        for (int s = 0; s < run.Players.Count; s++)
        {
            Player p = run.Players[s];
            if (!AiBotIds.IsBotId(p.NetId) && p.Creature.IsAlive && !isDone(s))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>True while the bot must wait for the human players or the shared action gap.</summary>
    private bool HoldBot(Player bot, bool humansDone, bool gapElapsed, TeammateStrings loc)
    {
        if (!humansDone)
        {
            _botStatus[bot.NetId] = loc.StatusWaitingYou;
            return true;
        }
        return !gapElapsed;
    }

    private static bool IsLastBossOfAct(RunState run)
    {
        AbstractRoom? room = run.CurrentRoom;
        if (room == null)
        {
            return false;
        }
        if (room.RoomType != RoomType.Boss && !room.IsVictoryRoom)
        {
            return false;
        }
        ActMap? map = run.Map;
        MapPoint? current = run.CurrentMapPoint;
        if (map == null || current == null)
        {
            return false;
        }
        // Double-boss acts must first vote on the map to enter SecondBossMapPoint before advancing acts.
        return current == (map.SecondBossMapPoint ?? map.BossMapPoint);
    }

    private bool TryStepBotActChange(RunManager rm, RunState run, NetHostGameService host, Player bot, int seat, TeammateStrings loc)
    {
        ActChangeSynchronizer? actSync = rm.ActChangeSynchronizer;
        if (actSync == null)
        {
            return false;
        }
        if (seat < actSync._readyPlayers.Count && actSync._readyPlayers[seat])
        {
            _botStatus[bot.NetId] = loc.StatusNextActReady;
            return false;
        }
        if (!_actChangeVotedThisRoom.Add(bot.NetId))
        {
            _botStatus[bot.NetId] = loc.StatusNextActReady;
            return false;
        }

        VirtualNetBridge.SendActionFromBot(host, rm, bot.NetId, new VoteToMoveToNextActAction(bot, run.CurrentActIndex));
        _botStatus[bot.NetId] = loc.StatusNextActReady;
        return true;
    }

    private bool TryStepBotRewards(RunManager rm, RunState run, NetHostGameService host, SpireNetModel model, Player bot, int seat, long nowMs, TeammateStrings loc, out bool pending)
    {
        pending = false;
        RewardsSetSynchronizer? rss = rm.RewardsSetSynchronizer;
        if (rss == null || seat >= rss._rewardStates.Count)
        {
            return false;
        }
        var stack = rss._rewardStates[seat].rewardsStack;
        if (stack.Count == 0)
        {
            return false;
        }

        RewardsSet topSet = stack[stack.Count - 1].set;
        bool terminal = topSet.Room is CombatRoom;

        _rewardCtx.Set = topSet;
        _rewardCtx.Terminal = terminal;
        RoomDecisions.Reward(run, topSet, _rewardCtx, _decision, seat);
        if (_decision.Actions.Count == 0)
        {
            return false;
        }

        // Check if only Proceed remains (all rewards taken or skipped).
        bool anyRewardLeft = false;
        for (int i = 0; i < _decision.Actions.Count; i++)
        {
            LegalAction a = _decision.Actions[i];
            if (a.Verb == Verb.ChooseOption && a.Source.Kind == RefKind.Reward)
            {
                if (_skippedRewards.Contains(a.Source.Reward))
                {
                    continue;
                }
                anyRewardLeft = true;
                break;
            }
        }

        if (!anyRewardLeft)
        {
            if (!terminal)
            {
                VirtualNetBridge.SendFromBot(host, bot.NetId, new RewardSetSkippedMessage
                {
                    location = rm.RunLocationTargetedBuffer.CurrentLocation,
                    setId = topSet.Id,
                });
                _botStatus[bot.NetId] = loc.StatusRewardsDone;
                return true;
            }
            // Terminal combat reward set stays open until room exit; bot is ready for map vote!
            return false;
        }

        SpireAdvisor.SpireObsBridge.SealDecision(_decision, _runContext!);

        // Auto-claim Gold only when UXGuard does not defer it for a gold-modifying relic (e.g. Bowler Hat).
        List<int> rewardBans = BuildBotBans(_decision, run, bot, seat);
        int chosenIdx = -1;
        for (int i = 0; i < _decision.Actions.Count; i++)
        {
            if (_decision.Actions[i].Verb == Verb.ChooseOption
                && _decision.Actions[i].Source.Reward is GoldReward gr
                && !_skippedRewards.Contains(gr)
                && !rewardBans.Contains(i))
            {
                chosenIdx = i;
                break;
            }
        }

        if (chosenIdx < 0)
        {
            BotPredictionStatus predStatus = TryInferBestActionForSeat(
                model, _decision, run, bot, seat, isCombat: false, humanReadyToEndTurn: true,
                TeammateCombatCoopMode.PlayTogether, nowMs, out chosenIdx);
            if (predStatus == BotPredictionStatus.Pending)
            {
                pending = true;
                return false;
            }
        }

        if (chosenIdx < 0 || chosenIdx >= _decision.Actions.Count)
        {
            return false;
        }

        LegalAction chosen = _decision.Actions[chosenIdx];
        if (chosen.Verb == Verb.Proceed)
        {
            if (!terminal)
            {
                VirtualNetBridge.SendFromBot(host, bot.NetId, new RewardSetSkippedMessage
                {
                    location = rm.RunLocationTargetedBuffer.CurrentLocation,
                    setId = topSet.Id,
                });
                return true;
            }
            // Mark all remaining unchosen terminal rewards (cards, unclaimable potions, etc.) as skipped
            // so the bot stops re-inferring on every frame and proceeds cleanly to map voting.
            for (int i = 0; i < topSet.Rewards.Count; i++)
            {
                _skippedRewards.Add(topSet.Rewards[i]);
            }
            _botStatus[bot.NetId] = loc.StatusReadyForMap;
            return false;
        }

        if (chosen.Verb == Verb.ChooseOption && chosen.Source.Kind == RefKind.Reward)
        {
            if (chosen.Source.Reward is CardReward cr)
            {
                RemoteChoiceRouter.NoteActiveCardReward(bot.NetId, cr);
            }
            VirtualNetBridge.SendFromBot(host, bot.NetId, new RewardSelectedMessage
            {
                location = rm.RunLocationTargetedBuffer.CurrentLocation,
                setId = topSet.Id,
                rewardIndex = chosen.Source.Index,
            });
            _botStatus[bot.NetId] = loc.StatusClaimingReward;
            return true;
        }

        return false;
    }

    private bool TryStepBotTreasure(RunManager rm, RunState run, NetHostGameService host, SpireNetModel model, TreasureRoom room, Player bot, int seat, long nowMs, TeammateStrings loc, out bool acted)
    {
        acted = false;
        if (!_chestOpenedThisRoom.Contains(bot.NetId))
        {
            _chestOpenedThisRoom.Add(bot.NetId);
            VirtualNetBridge.SendFromBot(host, bot.NetId, new TreasureChestOpenedMessage
            {
                Location = rm.RunLocationTargetedBuffer.CurrentLocation,
            });
            _botStatus[bot.NetId] = loc.StatusOpeningChest;
            acted = true;
            return true;
        }

        TreasureRoomRelicSynchronizer? sync = rm.TreasureRoomRelicSynchronizer;
        if (sync == null || sync.CurrentRelics == null || sync.CurrentRelics.Count == 0)
        {
            return false; // done -> ready for map
        }

        var vote = sync.GetPlayerVote(bot);
        if (vote != null && vote.voteReceived)
        {
            _botStatus[bot.NetId] = loc.StatusVotedChestRelic;
            return true; // waiting for awards to finish
        }

        // Wait until every alive human player (Host and any remote human friends) casts their relic vote first
        // so AI teammates never contest a human player's chosen relic.
        var humanVotes = new List<int>(4);
        var otherBotVotes = new List<int>(3);
        for (int s = 0; s < run.Players.Count; s++)
        {
            Player p = run.Players[s];
            if (p.NetId == bot.NetId)
            {
                continue;
            }
            var pv = sync.GetPlayerVote(p);
            if (!AiBotIds.IsBotId(p.NetId))
            {
                if (p.Creature.IsAlive && (pv == null || !pv.voteReceived))
                {
                    _botStatus[bot.NetId] = loc.StatusWaitingRelic;
                    return true;
                }
                if (pv != null && pv.voteReceived && pv.index.HasValue)
                {
                    humanVotes.Add(pv.index.Value);
                }
            }
            else if (pv != null && pv.voteReceived && pv.index.HasValue)
            {
                otherBotVotes.Add(pv.index.Value);
            }
        }

        RoomDecisions.Treasure(room, TreasurePhase.Relic, sync.CurrentRelics, finished: false, _treasureCtx, _decision, seat);
        SpireAdvisor.SpireObsBridge.SealDecision(_decision, _runContext!);

        List<int> bannedRelics = TeammateDecisionLogic.BuildTreasureRelicBans(sync.CurrentRelics.Count, humanVotes, otherBotVotes);
        List<int>? extraActionBans = null;
        if (bannedRelics.Count > 0)
        {
            extraActionBans = new List<int>(bannedRelics.Count);
            for (int i = 0; i < _decision.Actions.Count; i++)
            {
                LegalAction a = _decision.Actions[i];
                if (a.Verb == Verb.ChooseOption && a.Source.Kind == RefKind.TreasureRelic && bannedRelics.Contains(a.Source.Index))
                {
                    extraActionBans.Add(i);
                }
            }
        }

        BotPredictionStatus predStatus = TryInferBestActionForSeat(
            model, _decision, run, bot, seat, isCombat: false, humanReadyToEndTurn: true,
            TeammateCombatCoopMode.PlayTogether, nowMs, out int chosenIdx, extraActionBans);
        if (predStatus == BotPredictionStatus.Pending)
        {
            return true;
        }
        if (chosenIdx >= 0 && chosenIdx < _decision.Actions.Count && _decision.Actions[chosenIdx].Verb == Verb.ChooseOption)
        {
            int relicIdx = _decision.Actions[chosenIdx].Source.Index;
            int roundIdx = sync._currentRound;
            VirtualNetBridge.SendActionFromBot(host, rm, bot.NetId, new PickRelicAction(bot, relicIdx, roundIdx));
            _botStatus[bot.NetId] = loc.StatusVotedRelic;
            acted = true;
            return true;
        }

        return false;
    }

    private bool TryStepBotRest(RunManager rm, RunState run, NetHostGameService host, SpireNetModel model, Player bot, int seat, bool lastBoss, bool gapElapsed, long nowMs, TeammateStrings loc, out bool acted)
    {
        acted = false;
        RestSiteSynchronizer? sync = rm.RestSiteSynchronizer;
        if (sync == null)
        {
            return false;
        }
        IReadOnlyList<RestSiteOption> options = sync.GetOptionsForPlayer(bot);
        if (options.Count == 0)
        {
            return false; // done -> map vote
        }

        bool humansDone = AllHumans(run, s => HasLeftRoom(rm, run, s, lastBoss) || sync.GetOptionsForPlayer(run.Players[s]).Count == 0);
        if (HoldBot(bot, humansDone, gapElapsed, loc))
        {
            return true;
        }

        if (!RoomDecisions.Rest(run, bot, _restCtx, _decision, seat))
        {
            return false;
        }
        SpireAdvisor.SpireObsBridge.SealDecision(_decision, _runContext!);

        BotPredictionStatus predStatus = TryInferBestActionForSeat(
            model, _decision, run, bot, seat, isCombat: false, humanReadyToEndTurn: true,
            TeammateCombatCoopMode.PlayTogether, nowMs, out int chosenIdx);
        if (predStatus == BotPredictionStatus.Pending)
        {
            return true;
        }
        if (chosenIdx < 0 || chosenIdx >= _decision.Actions.Count)
        {
            return false;
        }

        LegalAction chosen = _decision.Actions[chosenIdx];
        if (chosen.Verb == Verb.Proceed)
        {
            return false; // done -> map vote
        }

        if (chosen.Source.Kind == RefKind.RestOption)
        {
            if (chosen.Source.RestOption is MendRestSiteOption && chosen.Aux >= 0 && chosen.Aux < run.Players.Count)
            {
                RemoteChoiceRouter.NotePlannedMendTarget(bot.NetId, run.Players[chosen.Aux]);
            }
            VirtualNetBridge.SendFromBot(host, bot.NetId, new OptionIndexChosenMessage
            {
                type = OptionIndexType.RestSite,
                optionIndex = (uint)chosen.Source.Index,
                location = rm.RunLocationTargetedBuffer.CurrentLocation,
            });
            _botStatus[bot.NetId] = chosen.Source.RestOption is MendRestSiteOption
                ? loc.StatusMendingAlly
                : loc.StatusRest(chosen.Source.RestOption.OptionId);
            acted = true;
            return true;
        }

        return false;
    }

    private bool TryStepBotShop(RunManager rm, RunState run, NetHostGameService host, SpireNetModel model, Player bot, int seat, bool humansLeft, bool gapElapsed, long nowMs, TeammateStrings loc, out bool acted)
    {
        acted = false;
        if (_shopLeftThisRoom.Contains(bot.NetId))
        {
            return false; // already done -> map vote
        }

        MerchantSynchronizer? sync = rm.MerchantSynchronizer;
        if (sync == null)
        {
            return false;
        }

        // Humans have no "done shopping" signal other than leaving for the next room.
        if (HoldBot(bot, humansLeft, gapElapsed, loc))
        {
            return true;
        }

        MerchantInventory inv = sync.GetInventoryFor(bot);
        string? busy = RoomDecisions.Shop(bot, run, inv, _shopCtx, _decision, seat);
        if (busy != null)
        {
            return true; // wait while purchase/LordsParasol completes
        }

        SpireAdvisor.SpireObsBridge.SealDecision(_decision, _runContext!);

        BotPredictionStatus predStatus = TryInferBestActionForSeat(
            model, _decision, run, bot, seat, isCombat: false, humanReadyToEndTurn: true,
            TeammateCombatCoopMode.PlayTogether, nowMs, out int chosenIdx);
        if (predStatus == BotPredictionStatus.Pending)
        {
            return true;
        }
        if (chosenIdx < 0 || chosenIdx >= _decision.Actions.Count)
        {
            _shopLeftThisRoom.Add(bot.NetId);
            return false;
        }

        LegalAction chosen = _decision.Actions[chosenIdx];
        if (chosen.Verb == Verb.Proceed)
        {
            _shopLeftThisRoom.Add(bot.NetId);
            _botStatus[bot.NetId] = loc.StatusLeftShop;
            return false;
        }

        if (chosen.Verb == Verb.ChooseOption && chosen.Source.Kind == RefKind.ShopEntry && chosen.Source.ShopEntry.Id.HasValue)
        {
            VirtualNetBridge.SendFromBot(host, bot.NetId, new MerchantEntryPurchasedMessage
            {
                Location = rm.RunLocationTargetedBuffer.CurrentLocation,
                id = chosen.Source.ShopEntry.Id.Value,
            });
            _botStatus[bot.NetId] = loc.StatusBuyingShop;
            acted = true;
            return true;
        }

        _shopLeftThisRoom.Add(bot.NetId);
        return false;
    }

    private bool TryStepBotEvent(RunManager rm, RunState run, NetHostGameService host, SpireNetModel model, TeammatePreferences prefs, Player bot, int seat, bool lastBoss, bool gapElapsed, long nowMs, TeammateStrings loc, out bool acted)
    {
        acted = false;
        EventSynchronizer? sync = rm.EventSynchronizer;
        if (sync == null)
        {
            return false;
        }
        EventModel ev = sync.GetEventForPlayer(bot);
        if (ev == null || ev.IsFinished)
        {
            return false; // done -> map vote
        }

        if (ev.IsShared && sync.GetPlayerVote(bot).HasValue)
        {
            _botStatus[bot.NetId] = loc.StatusEventVoted;
            return true; // waiting for other players' votes
        }

        bool humansDone = AllHumans(run, s =>
        {
            Player human = run.Players[s];
            return HasLeftRoom(rm, run, s, lastBoss)
                || (ev.IsShared && sync.GetPlayerVote(human).HasValue)
                || sync.GetEventForPlayer(human) is not { IsFinished: false };
        });
        if (HoldBot(bot, humansDone, gapElapsed, loc))
        {
            return true;
        }

        if (!RoomDecisions.Event(ev, bot, _eventCtx, _decision, seat))
        {
            return false;
        }

        // Multiplayer UI blocks WillKillPlayer options; filter them out to stay compliant.
        for (int i = _decision.Actions.Count - 1; i >= 0; i--)
        {
            if (_decision.Actions[i].Verb == Verb.ChooseOption
                && _decision.Actions[i].Source.Kind == RefKind.EventOption
                && (_decision.Actions[i].Source.EventOption.WillKillPlayer?.Invoke(bot) ?? false))
            {
                _decision.Actions.RemoveAt(i);
            }
        }
        if (_decision.Actions.Count == 0)
        {
            return false;
        }

        SpireAdvisor.SpireObsBridge.SealDecision(_decision, _runContext!);

        int chosenIdx = -1;
        if (ev.IsShared)
        {
            Player? localHuman = LocalContext.GetMe(run);
            uint? humanVote = localHuman != null ? sync.GetPlayerVote(localHuman) : null;
            int mirroredIdx = -1;
            if (humanVote.HasValue)
            {
                for (int i = 0; i < _decision.Actions.Count; i++)
                {
                    if (_decision.Actions[i].Verb == Verb.ChooseOption && _decision.Actions[i].Source.Index == (int)humanVote.Value)
                    {
                        mirroredIdx = i;
                        break;
                    }
                }
            }

            VoteResolution resolution = TeammateDecisionLogic.ResolveTeamVote(prefs.VotingMode, humanVote.HasValue, mirroredIdx);
            if (resolution.Kind == VoteResolutionKind.WaitForHuman)
            {
                _botStatus[bot.NetId] = loc.StatusWaitEventVote;
                return true;
            }
            if (resolution.Kind == VoteResolutionKind.UseMirroredIndex)
            {
                chosenIdx = resolution.ActionIndex;
            }
        }

        if (chosenIdx < 0)
        {
            BotPredictionStatus predStatus = TryInferBestActionForSeat(
                model, _decision, run, bot, seat, isCombat: false, humanReadyToEndTurn: true,
                TeammateCombatCoopMode.PlayTogether, nowMs, out chosenIdx);
            if (predStatus == BotPredictionStatus.Pending)
            {
                return true;
            }
        }
        if (chosenIdx < 0 || chosenIdx >= _decision.Actions.Count)
        {
            return false;
        }

        LegalAction chosen = _decision.Actions[chosenIdx];
        if (chosen.Verb == Verb.Proceed)
        {
            return false;
        }

        if (chosen.Source.Kind == RefKind.EventOption)
        {
            if (ev.IsShared)
            {
                VirtualNetBridge.SendFromBot(host, bot.NetId, new VotedForSharedEventOptionMessage
                {
                    optionIndex = (uint)chosen.Source.Index,
                    pageIndex = sync._pageIndex,
                    location = rm.RunLocationTargetedBuffer.CurrentLocation,
                });
                _botStatus[bot.NetId] = prefs.VotingMode == TeammateVotingMode.FollowHuman
                    ? loc.StatusMirroredEvent
                    : loc.StatusAiEventVote;
            }
            else
            {
                VirtualNetBridge.SendFromBot(host, bot.NetId, new OptionIndexChosenMessage
                {
                    type = OptionIndexType.Event,
                    optionIndex = (uint)chosen.Source.Index,
                    location = rm.RunLocationTargetedBuffer.CurrentLocation,
                });
                _botStatus[bot.NetId] = loc.StatusEventChoice;
            }
            acted = true;
            return true;
        }

        return false;
    }

    private bool TryStepBotMapVote(RunManager rm, RunState run, NetHostGameService host, SpireNetModel model, TeammatePreferences prefs, Player bot, int seat, long nowMs, TeammateStrings loc)
    {
        MapSelectionSynchronizer? mapSync = rm.MapSelectionSynchronizer;
        if (mapSync == null || !Hook.ShouldProceedToNextMapPoint(run))
        {
            return false;
        }

        MapVote? botVote = mapSync.GetVote(bot);
        Player? localHuman = LocalContext.GetMe(run);
        MapVote? humanVote = localHuman != null ? mapSync.GetVote(localHuman) : null;

        // Fast-path skip before building Map decision & SealDecision when no vote update is needed.
        if (prefs.VotingMode == TeammateVotingMode.AiIndependent && botVote.HasValue)
        {
            _botStatus[bot.NetId] = loc.StatusMapVoted;
            return false;
        }
        if (prefs.VotingMode == TeammateVotingMode.FollowHuman)
        {
            if (!humanVote.HasValue && !botVote.HasValue)
            {
                _botStatus[bot.NetId] = loc.StatusWaitMapVote;
                return false;
            }
            if (botVote.HasValue && humanVote.HasValue && botVote.Value.coord.Equals(humanVote.Value.coord))
            {
                _botStatus[bot.NetId] = loc.StatusMapVoted;
                return false;
            }
        }

        if (!RoomDecisions.Map(run, _mapCtx, _decision, seat) || _decision.Actions.Count == 0)
        {
            return false;
        }

        SpireAdvisor.SpireObsBridge.SealDecision(_decision, _runContext!);

        int mirroredIdx = -1;
        if (humanVote.HasValue)
        {
            for (int i = 0; i < _decision.Actions.Count; i++)
            {
                if (_decision.Actions[i].Verb == Verb.Travel && _decision.Actions[i].Source.MapPoint.coord.Equals(humanVote.Value.coord))
                {
                    mirroredIdx = i;
                    break;
                }
            }
        }

        bool botMatchesHuman = botVote.HasValue && humanVote.HasValue && botVote.Value.coord.Equals(humanVote.Value.coord);
        VoteResolution resolution = TeammateDecisionLogic.ResolveMapVoteUpdate(
            prefs.VotingMode,
            botVote.HasValue,
            botMatchesHuman,
            humanVote.HasValue,
            mirroredIdx);

        if (resolution.Kind == VoteResolutionKind.KeepExistingVote)
        {
            _botStatus[bot.NetId] = loc.StatusMapVoted;
            return false;
        }
        if (resolution.Kind == VoteResolutionKind.WaitForHuman)
        {
            _botStatus[bot.NetId] = loc.StatusWaitMapVote;
            return false;
        }

        MapLocation source = new MapLocation(run.CurrentMapCoord, run.CurrentActIndex);
        if (resolution.Kind == VoteResolutionKind.CancelExistingVote)
        {
            VirtualNetBridge.SendActionFromBot(host, rm, bot.NetId, new VoteForMapCoordAction(bot, source, destination: null));
            _botStatus[bot.NetId] = loc.StatusWaitMapVote;
            return true;
        }

        int chosenIdx;
        if (resolution.Kind == VoteResolutionKind.UseMirroredIndex)
        {
            chosenIdx = resolution.ActionIndex;
        }
        else
        {
            BotPredictionStatus predStatus = TryInferBestActionForSeat(
                model, _decision, run, bot, seat, isCombat: false, humanReadyToEndTurn: true,
                TeammateCombatCoopMode.PlayTogether, nowMs, out chosenIdx);
            if (predStatus == BotPredictionStatus.Pending)
            {
                return false;
            }
        }

        if (chosenIdx < 0 || chosenIdx >= _decision.Actions.Count)
        {
            return false;
        }

        MapCoord destCoord = _decision.Actions[chosenIdx].Source.MapPoint.coord;
        MapVote vote = new MapVote
        {
            coord = destCoord,
            mapGenerationCount = mapSync.MapGenerationCount,
        };
        VirtualNetBridge.SendActionFromBot(host, rm, bot.NetId, new VoteForMapCoordAction(bot, source, vote));
        _botStatus[bot.NetId] = resolution.Kind == VoteResolutionKind.UseMirroredIndex
            ? loc.StatusFollowedMap
            : loc.StatusAiMapVote;
        return true;
    }

    private bool ResolvePendingRemoteChoice(
        RunManager rm,
        RunState run,
        NetHostGameService host,
        SpireNetModel model,
        RemoteChoiceRouter.PendingRemoteChoice pending,
        long nowMs)
    {
        Player bot = pending.Player;
        if (pending.PlannedMendTarget == null && _predCache.IsWaitingForInFlight(bot.NetId))
        {
            return false;
        }
        int seat = SeatOf(run, bot);
        TeammateStrings loc = TeammateLocalization.Current;

        try
        {
            // 1. MendRestSiteOption teammate targeting
            if (pending.PlannedMendTarget != null)
            {
                PlayerChoiceResult mendRes = PlayerChoiceResult.FromPlayerId(pending.PlannedMendTarget.NetId);
                VirtualNetBridge.SendFromBot(host, bot.NetId, new PlayerChoiceMessage
                {
                    choiceId = pending.ChoiceId,
                    result = mendRes.ToNetData(),
                });
                RemoteChoiceRouter.DequeueExpected(pending);
                _botStatus[bot.NetId] = loc.StatusMendedAlly;
                return true;
            }

            // 2. CardReward screen
            if (pending.ActiveCardReward != null)
            {
                CardReward cr = pending.ActiveCardReward;
                IReadOnlyList<CardCreationResult> options = cr._cards;
                IReadOnlyList<CardRewardAlternative> alts = pending.CardRewardAlternatives ?? Array.Empty<CardRewardAlternative>();

                RoomDecisions.CardReward(cr, options, alts, _cardRewardCtx, _exposedAlts, _decision, seat);
                SpireAdvisor.SpireObsBridge.SealDecision(_decision, _runContext!);

                BotPredictionStatus predStatus = TryInferBestActionForSeat(
                    model, _decision, run, bot, seat, isCombat: false, humanReadyToEndTurn: true,
                    TeammateCombatCoopMode.PlayTogether, nowMs, out int chosenIdx);
                if (predStatus == BotPredictionStatus.Pending)
                {
                    return false;
                }

                int wireIndex = options.Count; // default skip
                if (chosenIdx >= 0 && chosenIdx < _decision.Actions.Count)
                {
                    LegalAction chosen = _decision.Actions[chosenIdx];
                    if (chosen.Verb == Verb.PickOfferCard)
                    {
                        wireIndex = chosen.Source.Index;
                    }
                    else if (chosen.Verb == Verb.ChooseOption && chosen.Source.Kind == RefKind.CardRewardAlt)
                    {
                        int altPos = chosen.Source.Index;
                        CardRewardAlternative alt = _exposedAlts[altPos];
                        int realAltIdx = IndexOfAlt(alts, alt);
                        wireIndex = options.Count + Math.Max(0, realAltIdx);
                        if (string.Equals(alt.OptionId, "SKIP", StringComparison.OrdinalIgnoreCase))
                        {
                            _skippedRewards.Add(cr);
                        }
                    }
                }

                RemoteChoiceRouter.ClearActiveCardReward(bot.NetId, cr);
                VirtualNetBridge.SendFromBot(host, bot.NetId, new PlayerChoiceMessage
                {
                    choiceId = pending.ChoiceId,
                    result = PlayerChoiceResult.FromIndex(wireIndex).ToNetData(),
                });
                RemoteChoiceRouter.DequeueExpected(pending);
                _botStatus[bot.NetId] = loc.StatusCardPicked;
                return true;
            }

            // 3. CardSelectCmd.From* prompt
            if (pending.Prompt != null)
            {
                if (!TryStepCardSelectPrompt(pending, run, bot, seat, model, nowMs, out List<CardModel>? raw, out List<CardModel>? picked))
                {
                    return false;
                }
                PlayerChoiceResult encoded = raw != null && picked != null
                    ? RemoteChoiceRouter.EncodeSelection(pending.Prompt, raw, picked)
                    : PlayerChoiceResult.FromIndex(-1);

                VirtualNetBridge.SendFromBot(host, bot.NetId, new PlayerChoiceMessage
                {
                    choiceId = pending.ChoiceId,
                    result = encoded.ToNetData(),
                });
                RemoteChoiceRouter.DequeueExpected(pending);
                _botStatus[bot.NetId] = loc.StatusSelectedCards;
                return true;
            }

            // 4. Safe fallback if an unrecognized modded prompt occurred
            GD.Print($"[Sts2AiTeammate] Fallback answer for unrecognized remote choiceId={pending.ChoiceId} (bot {bot.NetId}).");
            VirtualNetBridge.SendFromBot(host, bot.NetId, new PlayerChoiceMessage
            {
                choiceId = pending.ChoiceId,
                result = PlayerChoiceResult.FromIndex(0).ToNetData(),
            });
            RemoteChoiceRouter.DequeueExpected(pending);
            return true;
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[Sts2AiTeammate] ResolvePendingRemoteChoice failed for bot {bot.NetId} (choice={pending.ChoiceId}): {ex.Message}");
            try
            {
                VirtualNetBridge.SendFromBot(host, bot.NetId, new PlayerChoiceMessage
                {
                    choiceId = pending.ChoiceId,
                    result = PlayerChoiceResult.FromIndex(-1).ToNetData(),
                });
            }
            catch { }
            RemoteChoiceRouter.DequeueExpected(pending);
            return true;
        }
    }

    private bool TryStepCardSelectPrompt(
        RemoteChoiceRouter.PendingRemoteChoice pending,
        RunState run,
        Player bot,
        int seat,
        SpireNetModel model,
        long nowMs,
        out List<CardModel>? raw,
        out List<CardModel>? picked)
    {
        SelectionPrompt prompt = pending.Prompt!;
        if (!pending.CardSelectInitialized)
        {
            pending.CardSelectInitialized = true;
            pending.CardSelectRaw = RemoteChoiceRouter.RebuildCandidates(prompt);
            pending.CardSelectPicked = new List<CardModel>();
            if (pending.CardSelectRaw != null && pending.CardSelectRaw.Count > 0)
            {
                int minPick = Math.Max(0, prompt.HasPrefs ? prompt.Prefs.MinSelect : prompt.ExpectMin);
                int maxPick = Math.Max(minPick, prompt.HasPrefs ? prompt.Prefs.MaxSelect : Math.Max(1, prompt.ExpectMax));
                maxPick = Math.Min(maxPick, pending.CardSelectRaw.Count);
                minPick = Math.Min(minPick, maxPick);
                pending.CardSelectMinPick = minPick;
                pending.CardSelectMaxPick = maxPick;
                pending.CardSelectRemaining = new List<CardModel>(pending.CardSelectRaw);
            }
            else
            {
                pending.CardSelectRemaining = new List<CardModel>();
            }
        }

        raw = pending.CardSelectRaw;
        picked = pending.CardSelectPicked!;
        List<CardModel> remaining = pending.CardSelectRemaining!;
        int min = pending.CardSelectMinPick;
        int max = pending.CardSelectMaxPick;

        if (raw == null || raw.Count == 0)
        {
            return true;
        }

        while (picked.Count < max && remaining.Count > 0)
        {
            var selCtx = new CardSelectContext
            {
                Kind = prompt.Kind,
                Player = bot,
                Options = remaining,
                OptionPicked = new int[remaining.Count],
                PromptKey = prompt.HasPrefs ? (prompt.Prefs.Prompt?.LocEntryKey ?? "") : "",
                PromptTable = prompt.HasPrefs ? (prompt.Prefs.Prompt?.LocTable ?? "") : "",
                SourceModel = prompt.SourceModel,
                Entry = prompt.Entry,
                ContextKind = prompt.ContextKind,
                InCombat = CombatManager.Instance?.IsInProgress == true,
                MinSelect = min,
                MaxSelect = max,
                RawMin = min,
                RawMax = max,
                InstanceCount = remaining.Count,
                Cancelable = prompt.HasPrefs && prompt.Prefs.Cancelable,
                CanSkip = prompt.CanSkip,
            };
            selCtx.Picked.AddRange(picked);

            _decision.Reset(DecisionKind.CardSelect, null, actingSeat: seat, context: selCtx);
            for (int i = 0; i < remaining.Count; i++)
            {
                _decision.Add(Verb.SelectCard, seat, GameRef.OfCard(remaining[i], i));
            }
            if (picked.Count >= min)
            {
                _decision.Add(Verb.ConfirmSelection, seat);
            }
            if (picked.Count == 0 && (selCtx.Cancelable || selCtx.CanSkip) && min == 0)
            {
                _decision.Add(Verb.Cancel, seat);
            }

            SpireAdvisor.SpireObsBridge.SealDecision(_decision, _runContext!);

            BotPredictionStatus predStatus = TryInferBestActionForSeat(
                model, _decision, run, bot, seat, isCombat: false, humanReadyToEndTurn: true,
                TeammateCombatCoopMode.PlayTogether, nowMs, out int chosenIdx);
            if (predStatus == BotPredictionStatus.Pending)
            {
                return false;
            }
            if (chosenIdx < 0 || chosenIdx >= _decision.Actions.Count)
            {
                if (picked.Count >= min)
                {
                    break;
                }
                picked.Add(remaining[0]);
                remaining.RemoveAt(0);
                continue;
            }

            LegalAction a = _decision.Actions[chosenIdx];
            if (a.Verb is Verb.ConfirmSelection or Verb.Cancel or Verb.Skip)
            {
                if (picked.Count >= min || a.Verb == Verb.Cancel)
                {
                    break;
                }
                picked.Add(remaining[0]);
                remaining.RemoveAt(0);
                continue;
            }

            if (a.Verb == Verb.SelectCard && a.Source.Object is CardModel chosenCard)
            {
                picked.Add(chosenCard);
                remaining.Remove(chosenCard);
            }
            else
            {
                break;
            }
        }

        // Enforce minPick invariant so the game never receives an under-filled selection.
        while (picked.Count < min && remaining.Count > 0)
        {
            picked.Add(remaining[0]);
            remaining.RemoveAt(0);
        }

        return true;
    }

    private BotPredictionStatus TryInferBestActionForSeat(
        SpireNetModel model,
        Decision decision,
        RunState run,
        Player bot,
        int botSeat,
        bool isCombat,
        bool humanReadyToEndTurn,
        TeammateCombatCoopMode coopMode,
        long nowMs,
        out int chosenIdx,
        IReadOnlyCollection<int>? extraBans = null)
    {
        chosenIdx = -1;
        if (decision.Actions.Count == 0)
        {
            return BotPredictionStatus.Ready;
        }

        _frames.SetResetFlags(model.ResetFlags);
        byte[] frame = _frames.Encode(decision, _episodeId, ++_stepId, autoSteps: 0);

        // Prioritize caller-supplied extraBans (e.g. non-stealing Treasure votes) over soft blacklist bans;
        // if combining both would leave zero legal actions, drop blacklist bans so the bot picks the least-bad
        // non-stolen option instead of arbitrarily forcing the last index or stealing from a human ally.
        var bans = new List<int>(8);
        if (extraBans != null)
        {
            foreach (int b in extraBans)
            {
                if (b >= 0 && b < decision.Actions.Count && !bans.Contains(b))
                {
                    bans.Add(b);
                }
            }
        }
        List<int> botBans = BuildBotBans(decision, run, bot, botSeat);
        int combinedCount = bans.Count;
        for (int i = 0; i < botBans.Count; i++)
        {
            int b = botBans[i];
            if (b >= 0 && b < decision.Actions.Count && !bans.Contains(b))
            {
                combinedCount++;
            }
        }
        if (combinedCount < decision.Actions.Count)
        {
            for (int i = 0; i < botBans.Count; i++)
            {
                int b = botBans[i];
                if (b >= 0 && b < decision.Actions.Count && !bans.Contains(b))
                {
                    bans.Add(b);
                }
            }
        }

        SpireNetFrame parsed = SpireNetFrame.Parse(frame);
        ulong frameHash = FrameSource.ContentHash(frame);
        int kind = parsed.Kind;
        int[] effectiveBans;
        SpireNetCycleGuard? cycleGuard = null;
        if (!isCombat)
        {
            if (!_botCycleGuards.TryGetValue(bot.NetId, out cycleGuard))
            {
                cycleGuard = new SpireNetCycleGuard();
                _botCycleGuards[bot.NetId] = cycleGuard;
            }
            SpireNetRoomKey roomKey = SpireNetCycleGuard.ExtractRoomKey(parsed, _episodeId);
            effectiveBans = cycleGuard.Observe(frameHash, roomKey, inCombat: false, kind, decision.Actions.Count, bans);
        }
        else
        {
            effectiveBans = SpireNetCycleGuard.FilterExtraBans(bans, decision.Actions.Count);
        }

        BotPredictionStatus predStatus = _predCache.TryGetOrStart(
            bot.NetId,
            model,
            frameHash,
            effectiveBans,
            () => StartModelPrediction(model, parsed, effectiveBans),
            nowMs,
            out SpireNetPrediction? pred,
            out string? predErr);
        if (predStatus == BotPredictionStatus.Pending)
        {
            return BotPredictionStatus.Pending;
        }
        if (predStatus != BotPredictionStatus.Ready || pred == null)
        {
            if (!string.IsNullOrEmpty(predErr))
            {
                GD.PrintErr($"[Sts2AiTeammate] Inference failed for seat {botSeat}: {predErr}");
            }
            return BotPredictionStatus.Failed;
        }

        var candidates = new List<SeatActionCandidate>(decision.Actions.Count);
        for (int i = 0; i < decision.Actions.Count; i++)
        {
            LegalAction a = decision.Actions[i];
            candidates.Add(new SeatActionCandidate(i, a.Seat, a.Verb == Verb.EndTurn));
        }

        chosenIdx = TeammateDecisionLogic.SelectBestBotAction(
            pred.Logits,
            candidates,
            botSeat,
            isCombat,
            humanReadyToEndTurn,
            coopMode,
            effectiveBans);

        if (cycleGuard != null && chosenIdx >= 0)
        {
            cycleGuard.RecordDispatched(frameHash, chosenIdx, inCombat: false, kind);
        }

        return BotPredictionStatus.Ready;
    }

    private List<int> BuildBotBans(Decision decision, RunState run, Player bot, int seat)
    {
        var bans = new List<int>(4);
        int n = decision.Actions.Count;
        if (n <= 1)
        {
            return bans;
        }

        if (decision.Kind == DecisionKind.Reward && _skippedRewards.Count > 0)
        {
            for (int i = 0; i < n; i++)
            {
                LegalAction a = decision.Actions[i];
                if (a.Seat == seat && a.Source.Kind == RefKind.Reward && _skippedRewards.Contains(a.Source.Reward))
                {
                    bans.Add(i);
                }
            }
        }

        SpireUxBanHelper.AppendCommonBans(decision, bot, seat, bans);
        return bans;
    }

    private static string FormatCombatStatus(LegalAction action, TeammateStrings loc)
    {
        return action.Verb switch
        {
            Verb.PlayCard => loc.StatusPlayCard(action.Source.Card.Title),
            Verb.UsePotion => loc.StatusUsedPotion,
            Verb.DiscardPotion => loc.StatusDiscardedPotion,
            Verb.EndTurn => loc.StatusEndedTurn,
            _ => action.Verb.ToString(),
        };
    }

    private static int SeatOf(RunState run, Player player)
    {
        for (int i = 0; i < run.Players.Count; i++)
        {
            if (ReferenceEquals(run.Players[i], player))
            {
                return i;
            }
        }
        return 0;
    }

    private static int IndexOfAlt(IReadOnlyList<CardRewardAlternative> list, CardRewardAlternative item)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (ReferenceEquals(list[i], item) || string.Equals(list[i].OptionId, item.OptionId, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }
        return -1;
    }
}
