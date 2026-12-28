using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Sts2AiTeammate;

/// <summary>
/// Pure, Godot-free localization table for Sts2AiTeammate with automatic English fallback.
/// Mirrors Sts2Rl.Inference.HudStrings conventions and is validated across all 10 shipped locales
/// by Sts2AiTeammate.Tests.
/// </summary>
public sealed class TeammateStrings
{
    public const string FallbackLanguage = "eng";

    private readonly Dictionary<string, string> _entries;
    private readonly TeammateStrings? _fallback;

    public TeammateStrings(string? json, TeammateStrings? fallback = null)
    {
        _fallback = fallback;
        _entries = Parse(json);
    }

    public IReadOnlyDictionary<string, string> Entries => _entries;

    private static Dictionary<string, string> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json)
                ?? new Dictionary<string, string>(StringComparer.Ordinal);
        }
        catch
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    public string Get(string key, string hardFallback = "")
    {
        if (_entries.TryGetValue(key, out string? val) && !string.IsNullOrEmpty(val))
        {
            return val;
        }
        if (_fallback != null)
        {
            return _fallback.Get(key, hardFallback);
        }
        return string.IsNullOrEmpty(hardFallback) ? key : hardFallback;
    }

    public string Format(string key, params object[] args)
    {
        string template = Get(key);
        try
        {
            return string.Format(template, args);
        }
        catch
        {
            return template;
        }
    }

    // --- Bot names ---
    public string BotDefaultName(int slot) => Format("bot_default_name", slot);
    public string BotDefaultNameWithChar(int slot, string charName) => Format("bot_default_name_char", slot, charName);

    // --- Lobby UI ---
    public string LobbyTitle => Get("lobby_title", "AI Teammates");
    public string LobbyAddBtn => Get("lobby_add_btn", "+ Add AI Teammate");
    public string LobbyAddTip => Get("lobby_add_tip");
    public string LobbyModelReady(string model) => Format("lobby_model_ready", model);
    public string LobbyModelLoading => Get("lobby_model_loading");
    public string LobbyPartyStatus(int total, int max, int bots, string modelNote) => Format("lobby_party_status", total, max, bots, modelNote);
    public string LobbyVoteFollow => Get("lobby_vote_follow");
    public string LobbyVoteAi => Get("lobby_vote_ai");
    public string LobbyVoteTip => Get("lobby_vote_tip");
    public string LobbySpeed(float sec) => Format("lobby_speed", sec.ToString("0.00"));
    public string LobbySpeedTip => Get("lobby_speed_tip");
    public string LobbyNameTip => Get("lobby_name_tip");
    public string LobbyCharTip => Get("lobby_char_tip");
    public string LobbyRemoveTip => Get("lobby_remove_tip");

    // --- Unified HUD toolbar & cards ---
    public string HudHeading(int count, string model) => Format("hud_heading", count, model);
    public string BtnResume => Get("btn_resume");
    public string BtnPause => Get("btn_pause");
    public string TipPause => Get("tip_pause");
    public string BtnVoteFollow => Get("btn_vote_follow");
    public string BtnVoteAi => Get("btn_vote_ai");
    public string TipVoteFollow => Get("tip_vote_follow");
    public string TipVoteAi => Get("tip_vote_ai");
    public string TipSpeed => Get("tip_speed");
    public string BtnCoopFree => Get("btn_coop_free");
    public string BtnCoopWaitEnd => Get("btn_coop_wait_end");
    public string BtnCoopYouFirst => Get("btn_coop_you_first");
    public string TipCoopFree => Get("tip_coop_free");
    public string TipCoopWaitEnd => Get("tip_coop_wait_end");
    public string TipCoopYouFirst => Get("tip_coop_you_first");
    public string TipToggleExpand => Get("tip_toggle_expand");
    public string TipToggleCompact => Get("tip_toggle_compact");
    public string BtnEndTurn => Get("btn_end_turn");
    public string TipEndTurn => Get("tip_end_turn");
    public string TipEndTurnRec(int pct) => Format("tip_end_turn_rec", pct);
    public string TargetPrompt(string label) => Format("target_prompt", label);
    public string BtnCancel => Get("btn_cancel");
    public string TipCardUnplayable(string cost, string title) => Format("tip_card_unplayable", cost, title);
    public string TipCardRec(int pct, string targetSuffix) => Format("tip_card_rec", pct, targetSuffix);
    public string TipCardPlay(string title) => Format("tip_card_play", title);
    public string TipCardPlayTarget(string title) => Format("tip_card_play_target", title);
    public string TipPotionUnusable(string title) => Format("tip_potion_unusable", title);
    public string TipPotionRec(int pct, string targetSuffix) => Format("tip_potion_rec", pct, targetSuffix);
    public string TipPotionUse(string title) => Format("tip_potion_use", title);
    public string TipPotionUseTarget(string title) => Format("tip_potion_use_target", title);

    // --- Bot status labels ---
    public string StatusReady => Get("status_ready");
    public string StatusPaused => Get("status_paused");
    public string StatusDown => Get("status_down");
    public string StatusEndedTurn => Get("status_ended_turn");
    public string StatusWaitingYou => Get("status_waiting_you");
    public string StatusYieldTo(string actionLabel) => Format("status_yield_to", actionLabel);
    public string StatusPlayCard(string title) => Format("status_play_card", title);
    public string StatusUsedPotion => Get("status_used_potion");
    public string StatusDiscardedPotion => Get("status_discarded_potion");
    public string StatusCmdCard(string title) => Format("status_cmd_card", title);
    public string StatusCmdPotion => Get("status_cmd_potion");
    public string StatusCmdEndTurn => Get("status_cmd_end_turn");
    public string StatusRewardsDone => Get("status_rewards_done");
    public string StatusClaimingReward => Get("status_claiming_reward");
    public string StatusReadyForMap => Get("status_ready_for_map");
    public string StatusOpeningChest => Get("status_opening_chest");
    public string StatusWaitingRelic => Get("status_waiting_relic");
    public string StatusVotedChestRelic => Get("status_voted_chest_relic");
    public string StatusVotedRelic => Get("status_voted_relic");
    public string StatusMendingAlly => Get("status_mending_ally");
    public string StatusMendedAlly => Get("status_mended_ally");
    public string StatusRest(string opt) => Format("status_rest", opt);
    public string StatusLeftShop => Get("status_left_shop");
    public string StatusBuyingShop => Get("status_buying_shop");
    public string StatusEventVoted => Get("status_event_voted");
    public string StatusWaitEventVote => Get("status_wait_event_vote");
    public string StatusMirroredEvent => Get("status_mirrored_event");
    public string StatusAiEventVote => Get("status_ai_event_vote");
    public string StatusEventChoice => Get("status_event_choice");
    public string StatusMapVoted => Get("status_map_voted");
    public string StatusWaitMapVote => Get("status_wait_map_vote");
    public string StatusFollowedMap => Get("status_followed_map");
    public string StatusAiMapVote => Get("status_ai_map_vote");
    public string StatusCardPicked => Get("status_card_picked");
    public string StatusSelectedCards => Get("status_selected_cards");
}
