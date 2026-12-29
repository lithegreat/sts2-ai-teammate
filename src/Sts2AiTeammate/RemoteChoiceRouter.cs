using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Game;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;
using SpireAdvisor.Decisions;
using SpireAdvisor.Game;
using SpireHost.Driver;

namespace Sts2AiTeammate;

/// <summary>
/// Captures and resolves every remote-player choice requested by the Host for virtual AI teammates:
///   - PlayerChoiceSynchronizer.WaitForRemoteChoice -> queues choice for SpireNet resolution and sends PlayerChoiceMessage
///   - GenericHookGameAction.SetChoiceContext -> relays RequestEnqueueHookActionMessage for AI bots
///   - GameActionPlayerChoiceContext / HookPlayerChoiceContext.SignalPlayerChoiceEnded -> relays RequestResumeActionAfterPlayerChoiceMessage
///   - CardRewardAlternative.Generate -> caches live alternatives for AI bot CardReward choices
///   - MendRestSiteOption targeting -> answers with planned teammate NetId
/// </summary>
public static class RemoteChoiceRouter
{
    public sealed class PendingRemoteChoice
    {
        public required Player Player { get; init; }
        public required uint ChoiceId { get; init; }
        public SelectionPrompt? Prompt { get; init; }
        public CardReward? ActiveCardReward { get; init; }
        public IReadOnlyList<CardRewardAlternative>? CardRewardAlternatives { get; init; }
        public Player? PlannedMendTarget { get; init; }

        // Incremental CardSelect progress retained across frames while async SpireNet inference runs.
        internal bool CardSelectInitialized { get; set; }
        internal List<CardModel>? CardSelectRaw { get; set; }
        internal List<CardModel>? CardSelectRemaining { get; set; }
        internal List<CardModel>? CardSelectPicked { get; set; }
        internal int CardSelectMinPick { get; set; }
        internal int CardSelectMaxPick { get; set; }
    }

    private static readonly FieldInfo? SelectionCurrentField =
        typeof(SelectionCapture).GetField("_current", BindingFlags.NonPublic | BindingFlags.Static);

    private static readonly Queue<PendingRemoteChoice> PendingQueue = new();
    private static readonly Dictionary<ulong, CardReward> ActiveBotCardRewards = new();
    private static readonly Dictionary<CardReward, IReadOnlyList<CardRewardAlternative>> CachedAlternatives = new();
    private static readonly Dictionary<ulong, Player> PlannedMendTargets = new();
    private static bool _installed;

    public static bool HasPending => PendingQueue.Count > 0;

    public static void ResetForRun()
    {
        PendingQueue.Clear();
        ResetForRoom();
    }

    public static void ResetForRoom()
    {
        ActiveBotCardRewards.Clear();
        CachedAlternatives.Clear();
        PlannedMendTargets.Clear();
    }

    public static void NoteActiveCardReward(ulong botId, CardReward reward)
    {
        ActiveBotCardRewards[botId] = reward;
    }

    public static void ClearActiveCardReward(ulong botId, CardReward? expected = null)
    {
        if (ActiveBotCardRewards.TryGetValue(botId, out CardReward? current)
            && (expected == null || ReferenceEquals(current, expected)))
        {
            ActiveBotCardRewards.Remove(botId);
            CachedAlternatives.Remove(current);
        }
    }

    public static void NotePlannedMendTarget(ulong botId, Player target)
    {
        PlannedMendTargets[botId] = target;
    }

    public static bool TryPeek(out PendingRemoteChoice choice)
    {
        if (PendingQueue.Count > 0)
        {
            choice = PendingQueue.Peek();
            return true;
        }
        choice = null!;
        return false;
    }

    public static void DequeueExpected(PendingRemoteChoice expected)
    {
        if (PendingQueue.Count > 0 && ReferenceEquals(PendingQueue.Peek(), expected))
        {
            PendingQueue.Dequeue();
        }
    }

    public static bool TryDequeue(out PendingRemoteChoice choice)
    {
        if (PendingQueue.Count > 0)
        {
            choice = PendingQueue.Dequeue();
            return true;
        }
        choice = null!;
        return false;
    }

    public static void Install(Harmony harmony)
    {
        if (_installed)
        {
            return;
        }
        _installed = true;

        var waitRemote = AccessTools.Method(typeof(PlayerChoiceSynchronizer), nameof(PlayerChoiceSynchronizer.WaitForRemoteChoice),
            new[] { typeof(Player), typeof(uint) });
        if (waitRemote != null)
        {
            harmony.Patch(waitRemote, prefix: new HarmonyMethod(typeof(RemoteChoiceRouter), nameof(WaitForRemoteChoicePrefix)));
        }

        var hookSetCtx = AccessTools.Method(typeof(GenericHookGameAction), nameof(GenericHookGameAction.SetChoiceContext));
        if (hookSetCtx != null)
        {
            harmony.Patch(hookSetCtx, postfix: new HarmonyMethod(typeof(RemoteChoiceRouter), nameof(HookSetChoiceContextPostfix)));
        }

        var gameChoiceEnded = AccessTools.Method(typeof(GameActionPlayerChoiceContext), nameof(GameActionPlayerChoiceContext.SignalPlayerChoiceEnded));
        if (gameChoiceEnded != null)
        {
            harmony.Patch(gameChoiceEnded, prefix: new HarmonyMethod(typeof(RemoteChoiceRouter), nameof(GameActionChoiceEndedPrefix)));
        }

        var hookChoiceEnded = AccessTools.Method(typeof(HookPlayerChoiceContext), nameof(HookPlayerChoiceContext.SignalPlayerChoiceEnded));
        if (hookChoiceEnded != null)
        {
            harmony.Patch(hookChoiceEnded, prefix: new HarmonyMethod(typeof(RemoteChoiceRouter), nameof(HookChoiceEndedPrefix)));
        }

        var altsGen = AccessTools.Method(typeof(CardRewardAlternative), nameof(CardRewardAlternative.Generate));
        if (altsGen != null)
        {
            harmony.Patch(altsGen, postfix: new HarmonyMethod(typeof(RemoteChoiceRouter), nameof(AlternativesGeneratedPostfix)));
        }

        GD.Print("[Sts2AiTeammate] RemoteChoiceRouter Harmony patches installed.");
    }

    private static SelectionPrompt? GetCurrentSelectionPrompt(Player player)
    {
        if (SelectionCurrentField?.GetValue(null) is AsyncLocal<SelectionPrompt?> al)
        {
            SelectionPrompt? cur = al.Value;
            if (cur != null && ReferenceEquals(cur.Player, player))
            {
                return cur;
            }
        }
        SelectionPrompt? top = SelectionCapture.Top();
        return top != null && ReferenceEquals(top.Player, player) ? top : null;
    }

    private static bool IsLocalHostRun() => RunManager.Instance?.NetService is NetHostGameService;

    private static void WaitForRemoteChoicePrefix(Player player, uint choiceId)
    {
        if (!AiBotIds.IsBotId(player.NetId) || !IsLocalHostRun())
        {
            return;
        }

        Player? mendTarget = null;
        if (PlannedMendTargets.Remove(player.NetId, out Player? planned))
        {
            mendTarget = planned;
        }

        SelectionPrompt? prompt = mendTarget == null ? GetCurrentSelectionPrompt(player) : null;
        CardReward? cardReward = null;
        IReadOnlyList<CardRewardAlternative>? alts = null;
        if (mendTarget == null && prompt == null && ActiveBotCardRewards.TryGetValue(player.NetId, out CardReward? activeCr))
        {
            cardReward = activeCr;
            CachedAlternatives.TryGetValue(activeCr, out alts);
        }

        PendingQueue.Enqueue(new PendingRemoteChoice
        {
            Player = player,
            ChoiceId = choiceId,
            Prompt = prompt,
            ActiveCardReward = cardReward,
            CardRewardAlternatives = alts,
            PlannedMendTarget = mendTarget,
        });
    }

    private static void HookSetChoiceContextPostfix(GenericHookGameAction __instance)
    {
        ulong ownerId = __instance.OwnerId;
        if (!AiBotIds.IsBotId(ownerId))
        {
            return;
        }
        RunManager? rm = RunManager.Instance;
        if (rm == null || rm.NetService is not NetHostGameService host)
        {
            return;
        }

        uint hookId = __instance.HookId;
        GameActionType actionType = __instance.ActionType;
        Callable.From(() =>
        {
            try
            {
                VirtualNetBridge.SendFromBot(host, ownerId, new RequestEnqueueHookActionMessage
                {
                    hookActionId = hookId,
                    gameActionType = actionType,
                    location = rm.RunLocationTargetedBuffer.CurrentLocation,
                });
            }
            catch (Exception ex)
            {
                GD.PrintErr($"[Sts2AiTeammate] SendHookEnqueue failed for bot {ownerId}: {ex.Message}");
            }
        }).CallDeferred();
    }

    private static void GameActionChoiceEndedPrefix(GameActionPlayerChoiceContext __instance)
    {
        ScheduleResume(__instance.Action);
    }

    private static void HookChoiceEndedPrefix(HookPlayerChoiceContext __instance)
    {
        ScheduleResume(__instance._gameAction);
    }

    private static void ScheduleResume(GameAction? action)
    {
        if (action == null || !AiBotIds.IsBotId(action.OwnerId) || !action.Id.HasValue)
        {
            return;
        }
        RunManager? rm = RunManager.Instance;
        if (rm == null || rm.NetService is not NetHostGameService host)
        {
            return;
        }

        ulong ownerId = action.OwnerId;
        uint actionId = action.Id.Value;
        Callable.From(() =>
        {
            try
            {
                VirtualNetBridge.SendFromBot(host, ownerId, new RequestResumeActionAfterPlayerChoiceMessage
                {
                    actionId = actionId,
                    location = rm.RunLocationTargetedBuffer.CurrentLocation,
                });
            }
            catch (Exception ex)
            {
                GD.PrintErr($"[Sts2AiTeammate] SendResume failed for bot {ownerId}: {ex.Message}");
            }
        }).CallDeferred();
    }

    private static void AlternativesGeneratedPostfix(CardReward cardReward, IReadOnlyList<CardRewardAlternative> __result)
    {
        if (cardReward?.Player != null && AiBotIds.IsBotId(cardReward.Player.NetId) && IsLocalHostRun())
        {
            CachedAlternatives[cardReward] = __result;
            ActiveBotCardRewards[cardReward.Player.NetId] = cardReward;
        }
    }

    /// <summary>
    /// Rebuilds the exact candidate list of a remote CardSelectCmd.From* prompt using the same
    /// filtering &amp; ordering rules as the game's local branch (SpireHost.Driver.Combat/RemoteSelection.cs).
    /// </summary>
    public static List<CardModel>? RebuildCandidates(SelectionPrompt p)
    {
        Player player = p.Player;
        switch (p.InnerEntry)
        {
            case CardSelectEntry.ChooseACardScreen:
                return p.GivenCards == null ? null : new List<CardModel>(p.GivenCards);
            case CardSelectEntry.SimpleGridForRewards:
                return p.GivenResults == null ? null : p.GivenResults.Select(c => c.Card).ToList();
            case CardSelectEntry.SimpleGrid:
                return p.GivenCards == null ? null : p.GivenCards.ToList();
            case CardSelectEntry.CombatPileFiltered:
            {
                CardPile? pile = p.Pile;
                if (pile == null)
                {
                    return null;
                }
                Func<CardModel, bool>? filter = p.Filter;
                IEnumerable<CardModel> seq = filter == null ? pile.Cards : pile.Cards.Where(filter).ToList();
                if (pile.Type == PileType.Draw)
                {
                    seq = seq.OrderBy(x => x.Rarity).ThenBy(x => x);
                }
                return seq.ToList();
            }
            case CardSelectEntry.DeckForUpgrade:
                return PileType.Deck.GetPile(player).Cards.Where(c => c.IsUpgradable).ToList();
            case CardSelectEntry.DeckForTransformation:
                return PileType.Deck.GetPile(player).Cards.Where(c => c.Type != CardType.Quest && c.IsTransformable).ToList();
            case CardSelectEntry.DeckForEnchantmentCards:
            {
                IReadOnlyList<CardModel>? cards = p.GivenCards;
                if (cards == null)
                {
                    return null;
                }
                if (cards.Count == 0)
                {
                    return new List<CardModel>();
                }
                Player owner = cards[0].Owner;
                var deckCards = PileType.Deck.GetPile(owner).Cards;
                var indexMap = new Dictionary<CardModel, int>(deckCards.Count);
                for (int i = 0; i < deckCards.Count; i++)
                {
                    indexMap[deckCards[i]] = i;
                }
                return cards.OrderBy(c => indexMap.TryGetValue(c, out int idx) ? idx : int.MaxValue).ToList();
            }
            case CardSelectEntry.DeckGeneric:
            {
                List<CardModel> source = PileType.Deck.GetPile(player).Cards.ToList();
                List<CardModel> list = p.Filter == null ? source : source.Where(p.Filter).ToList();
                if (p.SortingOrder != null)
                {
                    list = list.OrderBy(p.SortingOrder).ToList();
                }
                return list;
            }
            case CardSelectEntry.Hand:
                return PileType.Hand.GetPile(player).Cards.Where(p.Filter ?? (_ => true)).ToList();
            case CardSelectEntry.HandForUpgrade:
                return PileType.Hand.GetPile(player).Cards.Where(c => c.IsUpgradable).ToList();
            default:
                return null;
        }
    }

    public static PlayerChoiceResult EncodeSelection(SelectionPrompt p, IReadOnlyList<CardModel> raw, IReadOnlyList<CardModel> picked)
    {
        switch (p.InnerEntry)
        {
            case CardSelectEntry.ChooseACardScreen:
                return PlayerChoiceResult.FromIndex(picked.Count == 0 ? -1 : IndexOfRef(raw, picked[0]));
            case CardSelectEntry.SimpleGridForRewards:
            case CardSelectEntry.SimpleGrid:
            {
                var indexes = new List<int>(picked.Count);
                for (int i = 0; i < picked.Count; i++)
                {
                    int idx = IndexOfRef(raw, picked[i]);
                    if (idx >= 0)
                    {
                        indexes.Add(idx);
                    }
                }
                return PlayerChoiceResult.FromIndexes(indexes);
            }
            case CardSelectEntry.CombatPileFiltered:
            case CardSelectEntry.Hand:
                return PlayerChoiceResult.FromMutableCombatCards(picked);
            case CardSelectEntry.HandForUpgrade:
                return PlayerChoiceResult.FromMutableCombatCard(picked.Count == 0 ? null : picked[0]);
            case CardSelectEntry.DeckForUpgrade:
            case CardSelectEntry.DeckForTransformation:
            case CardSelectEntry.DeckForEnchantmentCards:
            case CardSelectEntry.DeckGeneric:
                return PlayerChoiceResult.FromMutableDeckCards(picked);
            default:
                return PlayerChoiceResult.FromIndex(-1);
        }
    }

    private static int IndexOfRef(IReadOnlyList<CardModel> list, CardModel item)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (ReferenceEquals(list[i], item))
            {
                return i;
            }
        }
        return -1;
    }
}
