using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Sts2AiTeammate;
using Sts2Rl.Inference;
using Sts2Rl.Inference.SpireNet;

namespace Sts2AiTeammate.Tests;

internal static class Program
{
    private static int _passed;

    public static int Main()
    {
        TestBotIdIsolation();
        TestPreferencesSerialization();
        TestSelectBestBotActionSeatFilteringAndBans();
        TestCombatCoopModes();
        TestTeamVotingResolution();
        TestPacing();
        TestBotPredictionCache();
        TestCustomBotNamesAndTreasureRelicBans();
        TestAllTenLocalesComplete();
        TestSharedCoreContract();
        Console.WriteLine($"ALL {_passed} Sts2AiTeammate.Tests PASSED.");
        return 0;
    }

    private static void Assert(bool cond, string msg)
    {
        if (!cond)
        {
            throw new InvalidOperationException("ASSERT FAILED: " + msg);
        }
        _passed++;
    }

    private static void TestBotIdIsolation()
    {
        Assert(!AiBotIds.IsBotId(0UL), "0 must not be bot ID");
        Assert(!AiBotIds.IsBotId(1UL), "ENet host ID 1 must not be bot ID");
        Assert(!AiBotIds.IsBotId(1001UL), "ENet client ID 1001 must not be bot ID");
        Assert(!AiBotIds.IsBotId(76561198000000001UL), "SteamID64 must not be bot ID");

        ulong bot1 = AiBotIds.ForSlot(1);
        ulong bot3 = AiBotIds.ForSlot(3);
        Assert(AiBotIds.IsBotId(bot1) && AiBotIds.SlotNumber(bot1) == 1, "Bot 1 slot round-trip");
        Assert(AiBotIds.IsBotId(bot3) && AiBotIds.SlotNumber(bot3) == 3, "Bot 3 slot round-trip");
    }

    private static void TestPreferencesSerialization()
    {
        var prefs = new TeammatePreferences();
        Assert(prefs.VotingMode == TeammateVotingMode.FollowHuman, "Default voting mode must be FollowHuman");
        Assert(prefs.ActionDelayMs == 1500, "Default shared AI action gap must be 1.5s");

        prefs.CycleVotingMode();
        prefs.StepSpeed(1);
        Assert(prefs.ActionDelayMs == 2500, "Left-click step +1 should move 1.50s -> 2.50s");
        prefs.StepSpeed(1);
        Assert(prefs.ActionDelayMs == 5000, "Slowest preset must be 5s");
        prefs.StepSpeed(-2);
        Assert(prefs.ActionDelayMs == 1500, "Right-click step -2 should move 5.00s -> 1.50s");
        prefs.StepSpeed(-1); // 800ms for persistence round-trip
        prefs.CycleCombatCoopMode();

        string json = prefs.ToJson();
        TeammatePreferences loaded = TeammatePreferences.FromJson(json);
        Assert(loaded.VotingMode == TeammateVotingMode.AiIndependent, "Voting mode round-trip");
        Assert(loaded.ActionDelayMs == 800, "Speed cycle round-trip");
        Assert(loaded.CombatCoopMode == TeammateCombatCoopMode.PlayerFirst, "Combat coop mode round-trip");

        // Legacy preferences JSON with removed FreeConcurrent(0) and floating-HUD fields must migrate cleanly.
        TeammatePreferences migrated = TeammatePreferences.FromJson("{\"CombatCoopMode\":0,\"OpacityPresetIndex\":2,\"HudCollapsed\":true,\"HudX\":42,\"HudY\":88}");
        Assert(migrated.CombatCoopMode == TeammateCombatCoopMode.PlayTogether, "Legacy FreeConcurrent(0) must migrate to PlayTogether");
    }

    private static void TestSelectBestBotActionSeatFilteringAndBans()
    {
        // Joint multi-seat frame: seat 0 (human) has higher logit (9.0), seat 1 (bot) has actions 1, 2, 3.
        float[] logits = { 9.0f, 5.0f, 3.5f, 1.0f };
        var actions = new List<SeatActionCandidate>
        {
            new(0, Seat: 0, IsEndTurn: false),
            new(1, Seat: 1, IsEndTurn: false),
            new(2, Seat: 1, IsEndTurn: false),
            new(3, Seat: 1, IsEndTurn: true),
        };

        int best = TeammateDecisionLogic.SelectBestBotAction(
            logits, actions, botSeat: 1, isCombat: true, humanReadyToEndTurn: false,
            TeammateCombatCoopMode.PlayTogether);
        Assert(best == 1, $"Bot must pick its own top action (1), not human's (0); got {best}");

        // Ban action 1 -> bot picks action 2.
        int withBan = TeammateDecisionLogic.SelectBestBotAction(
            logits, actions, botSeat: 1, isCombat: true, humanReadyToEndTurn: false,
            TeammateCombatCoopMode.PlayTogether, bannedIndices: new[] { 1 });
        Assert(withBan == 2, $"Bot must respect ban on 1 and pick 2; got {withBan}");
    }

    private static void TestCombatCoopModes()
    {
        float[] logits = { 1.0f, 5.0f };
        var actions = new List<SeatActionCandidate>
        {
            new(0, Seat: 1, IsEndTurn: false),
            new(1, Seat: 1, IsEndTurn: true),
        };

        // PlayerFirst: blocks ALL bot combat actions until human ends turn.
        int waitFirst = TeammateDecisionLogic.SelectBestBotAction(
            logits, actions, botSeat: 1, isCombat: true, humanReadyToEndTurn: false,
            TeammateCombatCoopMode.PlayerFirst);
        Assert(waitFirst == -1, "PlayerFirst must defer all actions while human is still playing");

        // PlayTogether: suppresses EndTurn (1) while human hasn't ended turn, plays remaining card (0) instead.
        int togetherWithCard = TeammateDecisionLogic.SelectBestBotAction(
            logits, actions, botSeat: 1, isCombat: true, humanReadyToEndTurn: false,
            TeammateCombatCoopMode.PlayTogether);
        Assert(togetherWithCard == 0, $"PlayTogether must hold EndTurn and play card 0; got {togetherWithCard}");

        // PlayTogether with ONLY EndTurn left: returns -1 until human ends turn.
        var onlyEnd = new List<SeatActionCandidate> { new(0, Seat: 1, IsEndTurn: true) };
        int deferOnlyEnd = TeammateDecisionLogic.SelectBestBotAction(
            new[] { 5.0f }, onlyEnd, botSeat: 1, isCombat: true, humanReadyToEndTurn: false,
            TeammateCombatCoopMode.PlayTogether);
        Assert(deferOnlyEnd == -1, "PlayTogether must hold EndTurn until human is ready");

        int allowEndAfterHuman = TeammateDecisionLogic.SelectBestBotAction(
            new[] { 5.0f }, onlyEnd, botSeat: 1, isCombat: true, humanReadyToEndTurn: true,
            TeammateCombatCoopMode.PlayTogether);
        Assert(allowEndAfterHuman == 0, "PlayTogether must allow EndTurn once human ended turn");

        // PlayTogether with only a banned action (e.g. DiscardPotion) + held EndTurn must wait (-1), never violate ban.
        int deferBannedInsteadOfFallback = TeammateDecisionLogic.SelectBestBotAction(
            new[] { 2.0f, 5.0f }, actions, botSeat: 1, isCombat: true, humanReadyToEndTurn: false,
            TeammateCombatCoopMode.PlayTogether, bannedIndices: new[] { 0 });
        Assert(deferBannedInsteadOfFallback == -1, $"PlayTogether must not violate ban when EndTurn is held; got {deferBannedInsteadOfFallback}");
    }

    private static void TestTeamVotingResolution()
    {
        VoteResolution wait = TeammateDecisionLogic.ResolveTeamVote(TeammateVotingMode.FollowHuman, humanHasVoted: false, mirroredLegalActionIndex: -1);
        Assert(wait.Kind == VoteResolutionKind.WaitForHuman, "FollowHuman must wait before human votes");

        VoteResolution mirror = TeammateDecisionLogic.ResolveTeamVote(TeammateVotingMode.FollowHuman, humanHasVoted: true, mirroredLegalActionIndex: 2);
        Assert(mirror.Kind == VoteResolutionKind.UseMirroredIndex && mirror.ActionIndex == 2, "FollowHuman must mirror legal human vote");

        VoteResolution fallback = TeammateDecisionLogic.ResolveTeamVote(TeammateVotingMode.FollowHuman, humanHasVoted: true, mirroredLegalActionIndex: -1);
        Assert(fallback.Kind == VoteResolutionKind.UseAiChoice, "FollowHuman must fall back to AI when mirrored option is locked for bot");

        VoteResolution auto = TeammateDecisionLogic.ResolveTeamVote(TeammateVotingMode.AiIndependent, humanHasVoted: false, mirroredLegalActionIndex: -1);
        Assert(auto.Kind == VoteResolutionKind.UseAiChoice, "AiIndependent votes immediately via model");

        // Switching from AiIndependent back to FollowHuman cancels an already-cast bot vote if human hasn't voted yet.
        VoteResolution cancelOld = TeammateDecisionLogic.ResolveMapVoteUpdate(
            TeammateVotingMode.FollowHuman, botHasVoted: true, botVoteMatchesHuman: false, humanHasVoted: false, mirroredLegalActionIndex: -1);
        Assert(cancelOld.Kind == VoteResolutionKind.CancelExistingVote, "FollowHuman must cancel stale independent bot vote");

        // Switching to FollowHuman after human voted a different node revotes to mirror human.
        VoteResolution revote = TeammateDecisionLogic.ResolveMapVoteUpdate(
            TeammateVotingMode.FollowHuman, botHasVoted: true, botVoteMatchesHuman: false, humanHasVoted: true, mirroredLegalActionIndex: 1);
        Assert(revote.Kind == VoteResolutionKind.UseMirroredIndex && revote.ActionIndex == 1, "FollowHuman must revote to match human");

        // Unlimited CoopYieldGuard for human teammate never times out after 10s+.
        var guard = new Sts2Rl.Inference.CoopYieldGuard(timeoutMs: long.MaxValue);
        int[] seats = { 0, 1, 1 };
        bool[] isEnd = { false, false, true };
        bool[] yieldable = { true, false, false };
        float[] probs = { 0.70f, 0.25f, 0.05f };
        var d1 = guard.Evaluate(localSeat: 1, seats, isEnd, yieldable, probs, stateHash: 123UL, turnKey: 1UL, nowMs: 1000);
        var d2 = guard.Evaluate(localSeat: 1, seats, isEnd, yieldable, probs, stateHash: 123UL, turnKey: 1UL, nowMs: 120_000);
        Assert(d1.ShouldYield && d2.ShouldYield && !d2.TimedOut, "AI teammate CoopYieldGuard must wait indefinitely for human (>120s)");
    }

    private static void TestPacing()
    {
        Assert(TeammateDecisionLogic.IsPacingReady(nowMs: 100, lastActionMs: 0, delayMs: 400), "First action fires immediately");
        Assert(!TeammateDecisionLogic.IsPacingReady(nowMs: 300, lastActionMs: 100, delayMs: 400), "Wait until delay elapses");
        Assert(TeammateDecisionLogic.IsPacingReady(nowMs: 500, lastActionMs: 100, delayMs: 400), "Ready once delay elapses");

        // Turn opening: pause at least 2s before the first AI card, then keep the shared gap.
        Assert(!TeammateDecisionLogic.IsCombatPacingReady(nowMs: 11_900, lastActivityMs: 9_000, turnOpenedMs: 10_000, botsActedThisTurn: false, gapMs: 800),
            "First AI action must wait for the turn-opening pause");
        Assert(TeammateDecisionLogic.IsCombatPacingReady(nowMs: 12_000, lastActivityMs: 9_000, turnOpenedMs: 10_000, botsActedThisTurn: false, gapMs: 800),
            "First AI action fires after the turn-opening pause");
        Assert(!TeammateDecisionLogic.IsCombatPacingReady(nowMs: 14_000, lastActivityMs: 9_000, turnOpenedMs: 10_000, botsActedThisTurn: false, gapMs: 5000),
            "A longer gap also lengthens the turn-opening pause");
        Assert(!TeammateDecisionLogic.IsCombatPacingReady(nowMs: 13_000, lastActivityMs: 12_500, turnOpenedMs: 10_000, botsActedThisTurn: true, gapMs: 800),
            "Later actions wait for the gap after the last activity");
        Assert(TeammateDecisionLogic.IsCombatPacingReady(nowMs: 10_500, lastActivityMs: 9_500, turnOpenedMs: 10_000, botsActedThisTurn: true, gapMs: 800),
            "The opening pause applies only to the first AI action of a turn");
    }

    private static void TestCustomBotNamesAndTreasureRelicBans()
    {
        var prefs = new TeammatePreferences();
        prefs.SetCustomBotName(1, "  铁哥们  ");
        prefs.SetCustomBotName(2, "   ");
        Assert(prefs.GetCustomBotName(1) == "铁哥们", "Custom name should trim whitespace");
        Assert(prefs.GetCustomBotName(2) == null, "Blank custom name should clear back to default");

        TeammatePreferences reloaded = TeammatePreferences.FromJson(prefs.ToJson());
        Assert(reloaded.GetCustomBotName(1) == "铁哥们", "Custom bot names must round-trip through JSON");

        // 3 relics: human picked #1, earlier bot picked #0 -> second bot must ban both #1 and #0 (picks #2).
        List<int> bans3 = TeammateDecisionLogic.BuildTreasureRelicBans(3, humanVotedRelicIndex: 1, otherBotVotedIndices: new[] { 0 });
        Assert(bans3.Count == 2 && bans3.Contains(1) && bans3.Contains(0), "Bot must avoid human relic and earlier bot relic");

        // Edge case: 2 relics, human picked #0, other bots voted #1 -> never ban all choices (keep #1 unbanned).
        List<int> bans2 = TeammateDecisionLogic.BuildTreasureRelicBans(2, humanVotedRelicIndex: 0, otherBotVotedIndices: new[] { 1 });
        Assert(bans2.Count == 1 && bans2[0] == 0, "Must never ban every relic; human relic #0 always stays banned");

        // Edge case: 1 relic -> cannot ban the only relic.
        List<int> bans1 = TeammateDecisionLogic.BuildTreasureRelicBans(1, humanVotedRelicIndex: 0);
        Assert(bans1.Count == 0, "Single-relic chest should produce zero bans");

        // Hybrid lobby (2 humans + 2 AI): prioritize avoiding BOTH human relics before avoiding earlier AI bot votes.
        List<int> bansHybrid = TeammateDecisionLogic.BuildTreasureRelicBans(
            relicCount: 4,
            humanVotedRelicIndices: new[] { 0, 2 },
            otherBotVotedIndices: new[] { 1 });
        Assert(bansHybrid.Count == 3 && bansHybrid.Contains(0) && bansHybrid.Contains(2) && bansHybrid.Contains(1),
            "Hybrid lobby bot must avoid both human relics and earlier bot relic");

        // Hybrid lobby edge case: 3 relics, 2 humans picked #0 & #1, earlier bot picked #2 -> keep #2 unbanned.
        List<int> bansHybridTight = TeammateDecisionLogic.BuildTreasureRelicBans(
            relicCount: 3,
            humanVotedRelicIndices: new[] { 0, 1 },
            otherBotVotedIndices: new[] { 2 });
        Assert(bansHybridTight.Count == 2 && bansHybridTight.Contains(0) && bansHybridTight.Contains(1) && !bansHybridTight.Contains(2),
            "Hybrid lobby must prioritize all human picks while keeping at least one relic unbanned");
    }

    private static void TestAllTenLocalesComplete()
    {
        string i18nDir = Path.Combine(AppContext.BaseDirectory, "i18n");
        string[] expectedLocales = { "deu", "eng", "esp", "fra", "jpn", "kor", "ptb", "rus", "zhs", "zht" };
        string engPath = Path.Combine(i18nDir, "eng.json");
        Assert(File.Exists(engPath), "Missing eng.json in test output");
        var eng = new TeammateStrings(File.ReadAllText(engPath));
        Assert(eng.Entries.Count >= 65, $"Expected >= 65 keys in eng.json, got {eng.Entries.Count}");

        var placeholderRegex = new Regex(@"\{\d+\}", RegexOptions.Compiled);
        foreach (string lang in expectedLocales)
        {
            string path = Path.Combine(i18nDir, $"{lang}.json");
            Assert(File.Exists(path), $"Missing locale file {lang}.json");
            var loc = new TeammateStrings(File.ReadAllText(path), eng);
            foreach (KeyValuePair<string, string> kv in eng.Entries)
            {
                Assert(loc.Entries.TryGetValue(kv.Key, out string? translated) && !string.IsNullOrWhiteSpace(translated),
                    $"Locale '{lang}' missing or empty key '{kv.Key}'");
                var engPh = new HashSet<string>();
                foreach (Match m in placeholderRegex.Matches(kv.Value)) engPh.Add(m.Value);
                var locPh = new HashSet<string>();
                foreach (Match m in placeholderRegex.Matches(translated!)) locPh.Add(m.Value);
                Assert(engPh.SetEquals(locPh), $"Locale '{lang}' key '{kv.Key}' placeholder mismatch");
            }
        }
        // Spot-check Japanese rendering & fallback
        var jpn = new TeammateStrings(File.ReadAllText(Path.Combine(i18nDir, "jpn.json")), eng);
        Assert(jpn.LobbyTitle == "AI仲間ロビー", $"Unexpected jpn LobbyTitle: {jpn.LobbyTitle}");
        Assert(jpn.BotDefaultName(1) == "AI仲間 1", $"Unexpected jpn BotDefaultName: {jpn.BotDefaultName(1)}");
    }

    private static void TestSharedCoreContract()
    {
        Assert(CoreApiVersion.Supports(requiredMajor: 1, minMinor: 1), $"Core ABI must support v1.1+, got {CoreApiVersion.Display}");
        Assert(SharedModContract.AutoPlayModId == "Sts2AiAutoPlay", "AutoPlayModId mismatch");
        Assert(SharedModContract.TeammateModId == "Sts2AiTeammate", "TeammateModId mismatch");
        string sharedKey = SharedSnmModelCache.MakeKey(SharedModContract.AutoPlayModId, fromUserData: false, "models/COOP.snm");
        Assert(sharedKey == "Sts2AiAutoPlay:mod:models/COOP.snm", $"Unexpected shared model cache key: {sharedKey}");
    }

    private static SpireNetPrediction MakeDummyPrediction(int bestAction) => new()
    {
        Logits = new[] { 1.0f, 2.0f },
        Probabilities = new[] { 0.3f, 0.7f },
        BestAction = bestAction,
        Value = 0.5f,
        WinProbability = 0.6f,
        PredictedRemainingFloors = 10f,
        PredictedPostHpRatio = 0.8f,
    };

    private static void TestBotPredictionCache()
    {
        var cache = new BotPredictionCache(failedRetryBackoffMs: 1000);
        object model = new();
        ulong bot1 = AiBotIds.ForSlot(1);
        ulong bot2 = AiBotIds.ForSlot(2);
        int[] bans = { 1 };

        // 1. Single-flight async launch: repeated calls while in-flight must not invoke factory again.
        int startCount = 0;
        var tcs1 = new TaskCompletionSource<SpireNetPrediction>();
        var s1 = cache.TryGetOrStart(bot1, model, 0x1111UL, bans, () => { startCount++; return tcs1.Task; }, nowMs: 100, out var p1, out _);
        Assert(s1 == BotPredictionStatus.Pending && p1 == null && startCount == 1, "Initial async call must start once and return Pending");
        Assert(cache.IsWaitingForInFlight(bot1) && !cache.HasCompletedInFlight(), "Bot1 must report waiting in-flight");

        var s1Dup = cache.TryGetOrStart(bot1, model, 0x1111UL, bans, () => { startCount++; return tcs1.Task; }, nowMs: 116, out _, out _);
        Assert(s1Dup == BotPredictionStatus.Pending && startCount == 1, "In-flight single-flight must not launch duplicate Task");

        // 2. Completion harvesting + deterministic cache hit on unchanged state.
        SpireNetPrediction expected1 = MakeDummyPrediction(bestAction: 0);
        tcs1.SetResult(expected1);
        Assert(!cache.IsWaitingForInFlight(bot1) && cache.HasCompletedInFlight(), "Completed in-flight must wake caller");

        var s1Done = cache.TryGetOrStart(bot1, model, 0x1111UL, bans, () => { startCount++; return Task.FromResult(MakeDummyPrediction(9)); }, nowMs: 132, out var p1Done, out _);
        Assert(s1Done == BotPredictionStatus.Ready && ReferenceEquals(p1Done, expected1) && startCount == 1, "Completed task must be harvested into cache");
        Assert(!cache.HasCompletedInFlight(), "Harvested task must clear HasCompletedInFlight");

        var s1Cached = cache.TryGetOrStart(bot1, model, 0x1111UL, bans, () => { startCount++; return Task.FromResult(MakeDummyPrediction(9)); }, nowMs: 500, out var p1Cached, out _);
        Assert(s1Cached == BotPredictionStatus.Ready && ReferenceEquals(p1Cached, expected1) && startCount == 1, "Repeated identical state must hit cache without re-inferring");

        // 3. Per-bot isolation: Bot2 predicting must not evict Bot1's cached prediction.
        SpireNetPrediction expected2 = MakeDummyPrediction(bestAction: 1);
        var s2 = cache.TryGetOrStart(bot2, model, 0x2222UL, ReadOnlySpan<int>.Empty, () => Task.FromResult(expected2), nowMs: 510, out var p2, out _);
        Assert(s2 == BotPredictionStatus.Ready && ReferenceEquals(p2, expected2), "Bot2 should cache independently");
        var s1StillCached = cache.TryGetOrStart(bot1, model, 0x1111UL, bans, () => { startCount++; return Task.FromResult(MakeDummyPrediction(9)); }, nowMs: 520, out var p1Still, out _);
        Assert(s1StillCached == BotPredictionStatus.Ready && ReferenceEquals(p1Still, expected1) && startCount == 1, "Bot2 must not evict Bot1 cache");

        // 4. Changing bans must miss cache and trigger a fresh prediction.
        SpireNetPrediction expected1NewBans = MakeDummyPrediction(bestAction: 1);
        var s1DiffBan = cache.TryGetOrStart(bot1, model, 0x1111UL, ReadOnlySpan<int>.Empty, () => { startCount++; return Task.FromResult(expected1NewBans); }, nowMs: 530, out var p1DiffBan, out _);
        Assert(s1DiffBan == BotPredictionStatus.Ready && ReferenceEquals(p1DiffBan, expected1NewBans) && startCount == 2, "Different bans must miss cache");

        // 5. Fault backoff avoids hot-spinning failed frames, then retries after backoff expires.
        int failStarts = 0;
        var failTcs = new TaskCompletionSource<SpireNetPrediction>();
        var sf0 = cache.TryGetOrStart(bot2, model, 0xDEADUL, ReadOnlySpan<int>.Empty, () => { failStarts++; return failTcs.Task; }, nowMs: 1000, out _, out _);
        Assert(sf0 == BotPredictionStatus.Pending && failStarts == 1, "Fault test starts once");
        failTcs.SetException(new InvalidOperationException("boom"));
        var sf1 = cache.TryGetOrStart(bot2, model, 0xDEADUL, ReadOnlySpan<int>.Empty, () => { failStarts++; return Task.FromResult(expected2); }, nowMs: 1100, out _, out string? err1);
        Assert(sf1 == BotPredictionStatus.Failed && err1 == "boom" && failStarts == 1, "Completed faulted task must report Failed");
        var sf2 = cache.TryGetOrStart(bot2, model, 0xDEADUL, ReadOnlySpan<int>.Empty, () => { failStarts++; return Task.FromResult(expected2); }, nowMs: 1500, out _, out _);
        Assert(sf2 == BotPredictionStatus.Failed && failStarts == 1, "Retry inside backoff window must stay Failed without re-invoking factory");
        var sf3 = cache.TryGetOrStart(bot2, model, 0xDEADUL, ReadOnlySpan<int>.Empty, () => { failStarts++; return Task.FromResult(expected2); }, nowMs: 2200, out var pRecovered, out _);
        Assert(sf3 == BotPredictionStatus.Ready && ReferenceEquals(pRecovered, expected2) && failStarts == 2, "Retry after backoff must succeed");

        // 6. Clear drops all cached and running slots cleanly.
        var runningTcs = new TaskCompletionSource<SpireNetPrediction>();
        cache.TryGetOrStart(bot1, model, 0x9999UL, ReadOnlySpan<int>.Empty, () => runningTcs.Task, nowMs: 3000, out _, out _);
        cache.Clear();
        Assert(!cache.HasAnyInFlight() && !cache.IsWaitingForInFlight(bot1), "Clear must discard in-flight tracking");
        int afterClearStarts = 0;
        cache.TryGetOrStart(bot1, model, 0x1111UL, ReadOnlySpan<int>.Empty, () => { afterClearStarts++; return Task.FromResult(expected1); }, nowMs: 3100, out _, out _);
        Assert(afterClearStarts == 1, "Clear must evict cached entries");
    }
}
