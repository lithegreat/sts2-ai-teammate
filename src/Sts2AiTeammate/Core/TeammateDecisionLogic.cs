using System;
using System.Collections.Generic;

namespace Sts2AiTeammate;

public readonly record struct SeatActionCandidate(int ActionIndex, int Seat, bool IsEndTurn);

public enum VoteResolutionKind
{
    WaitForHuman = 0,
    UseMirroredIndex = 1,
    UseAiChoice = 2,
    CancelExistingVote = 3,
    KeepExistingVote = 4,
}

public readonly record struct VoteResolution(VoteResolutionKind Kind, int ActionIndex);

/// <summary>
/// Pure, Godot-free decision selection, combat cooperation gating, and team-voting logic.
/// Covered directly by Sts2AiTeammate.Tests without requiring game assemblies.
/// </summary>
public static class TeammateDecisionLogic
{
    /// <summary>
    /// Selects the highest-logit action owned by <paramref name="botSeat"/>, respecting UXGuard/cycle bans
    /// and combat cooperation deferral rules. Returns -1 when the bot should wait rather than act.
    /// </summary>
    public static int SelectBestBotAction(
        ReadOnlySpan<float> logits,
        IReadOnlyList<SeatActionCandidate> actions,
        int botSeat,
        bool isCombat,
        bool humanReadyToEndTurn,
        TeammateCombatCoopMode coopMode,
        IReadOnlyCollection<int>? bannedIndices = null)
    {
        if (actions.Count == 0 || logits.Length == 0)
        {
            return -1;
        }

        if (isCombat && coopMode == TeammateCombatCoopMode.PlayerFirst && !humanReadyToEndTurn)
        {
            return -1;
        }

        int bestIdx = -1;
        float bestLogit = float.NegativeInfinity;
        int fallbackIdx = -1;
        float fallbackLogit = float.NegativeInfinity;
        bool deferredEndTurn = false;

        int limit = Math.Min(actions.Count, logits.Length);
        for (int i = 0; i < limit; i++)
        {
            SeatActionCandidate c = actions[i];
            if (c.Seat != botSeat)
            {
                continue;
            }
            if (isCombat && c.IsEndTurn && !humanReadyToEndTurn)
            {
                deferredEndTurn = true;
                continue;
            }

            float score = logits[i];
            if (float.IsNaN(score) || float.IsNegativeInfinity(score))
            {
                continue;
            }

            if (score > fallbackLogit)
            {
                fallbackLogit = score;
                fallbackIdx = c.ActionIndex;
            }

            if (Contains(bannedIndices, c.ActionIndex))
            {
                continue;
            }

            if (score > bestLogit)
            {
                bestLogit = score;
                bestIdx = c.ActionIndex;
            }
        }

        if (bestIdx >= 0)
        {
            return bestIdx;
        }

        // Never violate bans (e.g. pointless potion discard) just because EndTurn is held for human players.
        if (deferredEndTurn)
        {
            return -1;
        }

        return fallbackIdx;
    }

    /// <summary>
    /// Resolves how an AI bot should vote on a shared Map or Event choice.
    /// In FollowHuman mode: waits while the human has not voted; once the human votes, mirrors their
    /// choice if it is legal for this bot, otherwise falls back cleanly to AI selection.
    /// </summary>
    public static VoteResolution ResolveTeamVote(
        TeammateVotingMode votingMode,
        bool humanHasVoted,
        int mirroredLegalActionIndex)
    {
        if (votingMode == TeammateVotingMode.AiIndependent)
        {
            return new VoteResolution(VoteResolutionKind.UseAiChoice, -1);
        }
        if (!humanHasVoted)
        {
            return new VoteResolution(VoteResolutionKind.WaitForHuman, -1);
        }
        if (mirroredLegalActionIndex >= 0)
        {
            return new VoteResolution(VoteResolutionKind.UseMirroredIndex, mirroredLegalActionIndex);
        }
        return new VoteResolution(VoteResolutionKind.UseAiChoice, -1);
    }

    /// <summary>
    /// Resolves map-vote updates taking into account whether the bot has already cast a vote
    /// (for example when the player toggles VotingMode from AiIndependent back to FollowHuman mid-map).
    /// </summary>
    public static VoteResolution ResolveMapVoteUpdate(
        TeammateVotingMode votingMode,
        bool botHasVoted,
        bool botVoteMatchesHuman,
        bool humanHasVoted,
        int mirroredLegalActionIndex)
    {
        if (votingMode == TeammateVotingMode.AiIndependent)
        {
            return botHasVoted
                ? new VoteResolution(VoteResolutionKind.KeepExistingVote, -1)
                : new VoteResolution(VoteResolutionKind.UseAiChoice, -1);
        }

        // FollowHuman mode
        if (!humanHasVoted)
        {
            return botHasVoted
                ? new VoteResolution(VoteResolutionKind.CancelExistingVote, -1)
                : new VoteResolution(VoteResolutionKind.WaitForHuman, -1);
        }

        if (botHasVoted && botVoteMatchesHuman)
        {
            return new VoteResolution(VoteResolutionKind.KeepExistingVote, -1);
        }

        return mirroredLegalActionIndex >= 0
            ? new VoteResolution(VoteResolutionKind.UseMirroredIndex, mirroredLegalActionIndex)
            : new VoteResolution(VoteResolutionKind.UseAiChoice, -1);
    }

    public static bool IsPacingReady(long nowMs, long lastActionMs, int delayMs)
    {
        if (lastActionMs <= 0 || delayMs <= 0)
        {
            return true;
        }
        return nowMs - lastActionMs >= delayMs;
    }

    /// <summary>Minimum pause after a turn opens before the first AI action.</summary>
    public const int TurnOpeningDelayMs = 2000;

    /// <summary>
    /// Combat pacing shared by all teammates: <paramref name="gapMs"/> since the last activity (including the
    /// human's resolving cards), plus a longer pause before the first AI action of a turn.
    /// </summary>
    public static bool IsCombatPacingReady(
        long nowMs,
        long lastActivityMs,
        long turnOpenedMs,
        bool botsActedThisTurn,
        int gapMs)
    {
        if (!botsActedThisTurn && nowMs - turnOpenedMs < Math.Max(TurnOpeningDelayMs, gapMs))
        {
            return false;
        }
        return IsPacingReady(nowMs, lastActivityMs, gapMs);
    }

    /// <summary>
    /// Computes treasure-relic indices an AI bot should avoid so it never contests human players'
    /// chosen relics (and avoids colliding with earlier AI bots' votes whenever uncontested relics exist).
    /// Always leaves at least one unbanned relic index when <paramref name="relicCount"/> &gt; 0.
    /// </summary>
    public static List<int> BuildTreasureRelicBans(
        int relicCount,
        int humanVotedRelicIndex,
        IReadOnlyCollection<int>? otherBotVotedIndices = null)
    {
        return BuildTreasureRelicBans(
            relicCount,
            humanVotedRelicIndex >= 0 ? new[] { humanVotedRelicIndex } : null,
            otherBotVotedIndices);
    }

    public static List<int> BuildTreasureRelicBans(
        int relicCount,
        IReadOnlyCollection<int>? humanVotedRelicIndices,
        IReadOnlyCollection<int>? otherBotVotedIndices = null)
    {
        var bans = new List<int>(4);
        if (relicCount <= 1)
        {
            return bans;
        }

        if (humanVotedRelicIndices != null)
        {
            foreach (int idx in humanVotedRelicIndices)
            {
                if (bans.Count >= relicCount - 1)
                {
                    break;
                }
                if (idx >= 0 && idx < relicCount && !bans.Contains(idx))
                {
                    bans.Add(idx);
                }
            }
        }

        if (otherBotVotedIndices != null)
        {
            foreach (int idx in otherBotVotedIndices)
            {
                if (bans.Count >= relicCount - 1)
                {
                    break;
                }
                if (idx >= 0 && idx < relicCount && !bans.Contains(idx))
                {
                    bans.Add(idx);
                }
            }
        }

        return bans;
    }

    private static bool Contains(IReadOnlyCollection<int>? set, int value)
    {
        if (set == null || set.Count == 0)
        {
            return false;
        }
        if (set is ISet<int> hashSet)
        {
            return hashSet.Contains(value);
        }
        foreach (int item in set)
        {
            if (item == value)
            {
                return true;
            }
        }
        return false;
    }
}
