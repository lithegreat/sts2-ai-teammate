using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Sts2Rl.Inference.SpireNet;

namespace Sts2AiTeammate;

public enum BotPredictionStatus
{
    Ready = 0,
    Pending = 1,
    Failed = 2,
}

/// <summary>
/// Per-bot single-flight async prediction runner and deterministic cache backed by
/// <see cref="SpireNetPredictionCache"/>. Ensures neural-network forward passes never block
/// the Godot main thread and identical unchanged board states are never re-inferred.
/// </summary>
public sealed class BotPredictionCache
{
    public const long DefaultFailedRetryBackoffMs = 2000;

    private sealed class BotSlot
    {
        public readonly SpireNetPredictionCache Cache = new();
        public Task<SpireNetPrediction>? InFlight;
        public object? InFlightModel;
        public ulong InFlightHash;
        public int[] InFlightBans = Array.Empty<int>();

        public object? FailedModel;
        public ulong FailedHash;
        public int[] FailedBans = Array.Empty<int>();
        public long FailedAtMs = long.MinValue;
        public string? FailedError;
    }

    private readonly Dictionary<ulong, BotSlot> _slots = new();
    private readonly long _failedRetryBackoffMs;

    public BotPredictionCache(long failedRetryBackoffMs = DefaultFailedRetryBackoffMs)
    {
        _failedRetryBackoffMs = Math.Max(0, failedRetryBackoffMs);
    }

    public bool HasCompletedInFlight()
    {
        foreach (BotSlot slot in _slots.Values)
        {
            if (slot.InFlight is { IsCompleted: true })
            {
                return true;
            }
        }
        return false;
    }

    public bool HasAnyInFlight()
    {
        foreach (BotSlot slot in _slots.Values)
        {
            if (slot.InFlight != null)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>True while <paramref name="botId"/> has a background prediction still running (not yet completed).</summary>
    public bool IsWaitingForInFlight(ulong botId)
    {
        return _slots.TryGetValue(botId, out BotSlot? slot)
            && slot.InFlight is { IsCompleted: false };
    }

    public BotPredictionStatus TryGetOrStart(
        ulong botId,
        object model,
        ulong frameHash,
        ReadOnlySpan<int> bannedActions,
        Func<Task<SpireNetPrediction>> startPrediction,
        long nowMs,
        out SpireNetPrediction? prediction,
        out string? error)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(startPrediction);

        prediction = null;
        error = null;

        if (!_slots.TryGetValue(botId, out BotSlot? slot))
        {
            slot = new BotSlot();
            _slots[botId] = slot;
        }

        // 1. Harvest completed background prediction first.
        if (slot.InFlight is { IsCompleted: true } completed)
        {
            object? finishedModel = slot.InFlightModel;
            ulong finishedHash = slot.InFlightHash;
            int[] finishedBans = slot.InFlightBans;
            slot.InFlight = null;
            slot.InFlightModel = null;
            slot.InFlightBans = Array.Empty<int>();

            if (completed.IsCompletedSuccessfully && finishedModel != null)
            {
                slot.Cache.Store(finishedModel, finishedHash, finishedBans, completed.Result, inferMs: 0);
                if (MatchesFailed(slot, finishedModel, finishedHash, finishedBans))
                {
                    slot.FailedModel = null;
                    slot.FailedError = null;
                }
            }
            else
            {
                string failMsg = completed.Exception?.GetBaseException().Message
                    ?? (completed.IsCanceled ? "Prediction canceled" : "Prediction failed");
                slot.FailedModel = finishedModel;
                slot.FailedHash = finishedHash;
                slot.FailedBans = finishedBans;
                slot.FailedAtMs = nowMs;
                slot.FailedError = failMsg;
                if (ReferenceEquals(finishedModel, model)
                    && finishedHash == frameHash
                    && bannedActions.SequenceEqual(finishedBans))
                {
                    error = failMsg;
                    return BotPredictionStatus.Failed;
                }
            }
        }

        // 2. Deterministic cache hit -> 0ms, zero allocations.
        if (slot.Cache.TryGet(model, frameHash, bannedActions, out SpireNetPrediction? cached, out _))
        {
            prediction = cached;
            return BotPredictionStatus.Ready;
        }

        // 3. Single-flight guard: never pile up concurrent Task.Run calls for the same bot.
        if (slot.InFlight != null)
        {
            return BotPredictionStatus.Pending;
        }

        // 4. Back off briefly after a fault on the exact same frame so we do not hot-spin failures.
        if (MatchesFailed(slot, model, frameHash, bannedActions)
            && slot.FailedAtMs != long.MinValue
            && nowMs - slot.FailedAtMs < _failedRetryBackoffMs)
        {
            error = slot.FailedError;
            return BotPredictionStatus.Failed;
        }

        // 5. Launch background prediction.
        int[] bansCopy = bannedActions.Length == 0 ? Array.Empty<int>() : bannedActions.ToArray();
        Task<SpireNetPrediction> task = startPrediction();
        if (task.IsCompletedSuccessfully)
        {
            slot.Cache.Store(model, frameHash, bansCopy, task.Result, inferMs: 0);
            prediction = task.Result;
            return BotPredictionStatus.Ready;
        }
        if (task.IsCompleted)
        {
            string failMsg = task.Exception?.GetBaseException().Message
                ?? (task.IsCanceled ? "Prediction canceled" : "Prediction failed");
            slot.FailedModel = model;
            slot.FailedHash = frameHash;
            slot.FailedBans = bansCopy;
            slot.FailedAtMs = nowMs;
            slot.FailedError = failMsg;
            error = failMsg;
            return BotPredictionStatus.Failed;
        }

        slot.InFlight = task;
        slot.InFlightModel = model;
        slot.InFlightHash = frameHash;
        slot.InFlightBans = bansCopy;
        return BotPredictionStatus.Pending;
    }

    public void Clear()
    {
        foreach (BotSlot slot in _slots.Values)
        {
            if (slot.InFlight is { IsCompleted: false } running)
            {
                _ = running.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            }
        }
        _slots.Clear();
    }

    private static bool MatchesFailed(BotSlot slot, object model, ulong frameHash, ReadOnlySpan<int> bannedActions)
    {
        return ReferenceEquals(slot.FailedModel, model)
            && slot.FailedHash == frameHash
            && bannedActions.SequenceEqual(slot.FailedBans);
    }
}
