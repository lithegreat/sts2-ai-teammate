using System;
using System.Collections.Generic;
using System.Text;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using Sts2Rl.Inference;
using Sts2Rl.SpireObs.Ui;

namespace Sts2AiTeammate;

/// <summary>
/// Embedded AI Teammates section mounted directly inside Sts2AiAutoPlay's unified AiModOverlay via
/// <see cref="HudExtensionRegistry"/> — zero duplicate floating window, drag handle, or ribbon header.
/// Shows each AI teammate's HP, Energy, Block, live Hand cards, Potions, and allows direct manual
/// commanding (click card/potion -> inline target picker if needed -> instant execution, plus End Turn).
/// </summary>
public sealed class TeammateHudOverlay : IHostHudExtension
{
    private sealed class PendingManualTarget
    {
        public required ulong BotId { get; init; }
        public required string Label { get; init; }
        public CardModel? Card { get; init; }
        public int PotionSlotIndex { get; init; } = -1;
        public required List<BotTargetView> Targets { get; init; }
    }

    private VBoxContainer? _root;
    private Label? _sectionHeading;
    private PanelContainer? _alertPanel;
    private Label? _alertLabel;
    private VBoxContainer? _botsBox;
    private Button? _pauseBtn;
    private Button? _voteBtn;
    private Button? _speedBtn;
    private Button? _coopBtn;

    private readonly HashSet<ulong> _collapsedBots = new();
    private PendingManualTarget? _pendingTarget;
    private string _lastRenderSignature = string.Empty;

    private HudStyle _hostStyle = HudStyle.Spire;
    private string _hostLang = "eng";
    private bool _visible;
    private bool _registered;

    public string Id => AiTeammateMod.ModId;

    public event Action<ulong, CardModel, Creature?>? ManualPlayCardRequested;
    public event Action<ulong, int, Creature?>? ManualUsePotionRequested;
    public event Action<ulong>? ManualEndTurnRequested;

    public void EnsureAttached()
    {
        if (_registered)
        {
            return;
        }
        _registered = true;
        HudExtensionRegistry.Register(this);
    }

    public Control BuildControl()
    {
        _root = new VBoxContainer
        {
            Name = "Sts2AiTeammateEmbeddedSection",
            Visible = _visible,
        };
        _root.AddThemeConstantOverride("separation", 6);

        _root.AddChild(new HSeparator());

        _sectionHeading = new Label();
        _sectionHeading.AddThemeFontSizeOverride("font_size", 11);
        _root.AddChild(_sectionHeading);

        // Controls row 1: Pause/Resume (F6) + Voting Mode toggle
        var row1 = new HBoxContainer();
        row1.AddThemeConstantOverride("separation", 6);
        _root.AddChild(row1);

        _pauseBtn = new Button { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _pauseBtn.Pressed += () =>
        {
            AiTeammateMod.Preferences.Paused = !AiTeammateMod.Preferences.Paused;
            AiTeammateMod.SavePreferences();
            _lastRenderSignature = string.Empty;
            ApplyTheme();
        };
        row1.AddChild(_pauseBtn);

        _voteBtn = new Button { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _voteBtn.Pressed += () =>
        {
            AiTeammateMod.Preferences.CycleVotingMode();
            AiTeammateMod.SavePreferences();
            _lastRenderSignature = string.Empty;
            ApplyTheme();
        };
        row1.AddChild(_voteBtn);

        // Controls row 2: Speed + Combat Cooperation Mode
        var row2 = new HBoxContainer();
        row2.AddThemeConstantOverride("separation", 6);
        _root.AddChild(row2);

        _speedBtn = new Button { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _speedBtn.Pressed += () =>
        {
            AiTeammateMod.Preferences.CycleSpeed();
            AiTeammateMod.SavePreferences();
            _lastRenderSignature = string.Empty;
        };
        row2.AddChild(_speedBtn);

        _coopBtn = new Button { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _coopBtn.Pressed += () =>
        {
            AiTeammateMod.Preferences.CycleCombatCoopMode();
            AiTeammateMod.SavePreferences();
            _lastRenderSignature = string.Empty;
        };
        row2.AddChild(_coopBtn);

        _alertPanel = new PanelContainer { Visible = false };
        _alertLabel = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _alertLabel.AddThemeFontSizeOverride("font_size", 11);
        _alertPanel.AddChild(_alertLabel);
        _root.AddChild(_alertPanel);

        _botsBox = new VBoxContainer();
        _botsBox.AddThemeConstantOverride("separation", 5);
        _root.AddChild(_botsBox);

        _lastRenderSignature = string.Empty;
        ApplyTheme();
        return _root;
    }

    public void OnHostThemeChanged(HudStyle style, string language)
    {
        _hostStyle = style;
        _hostLang = string.IsNullOrWhiteSpace(language) ? AiTeammateMod.GameLanguage : language;
        _lastRenderSignature = string.Empty;
        ApplyTheme();
    }

    public void SetVisible(bool visible)
    {
        _visible = visible;
        if (!visible)
        {
            _pendingTarget = null;
        }
        if (_root != null && GodotObject.IsInstanceValid(_root))
        {
            _root.Visible = visible;
        }
    }

    public void Refresh(IReadOnlyList<BotStatusSnapshot> bots, string? warningBanner)
    {
        if (_root == null || !GodotObject.IsInstanceValid(_root) || _botsBox == null)
        {
            return;
        }

        bool zh = AiTeammateMod.IsChineseLocale;
        string lang = string.IsNullOrWhiteSpace(_hostLang) ? AiTeammateMod.GameLanguage : _hostLang;
        TeammatePreferences prefs = AiTeammateMod.Preferences;

        // Drop stale target picker if combat ended or target bot no longer exists.
        if (_pendingTarget != null)
        {
            bool stillValid = false;
            for (int i = 0; i < bots.Count; i++)
            {
                if (bots[i].BotId == _pendingTarget.BotId && (bots[i].InCombat || _pendingTarget.PotionSlotIndex >= 0))
                {
                    stillValid = true;
                    break;
                }
            }
            if (!stillValid)
            {
                _pendingTarget = null;
            }
        }

        if (_sectionHeading != null)
        {
            string modelTag = AiTeammateMod.ActiveModelName.Replace(".snm", "", StringComparison.OrdinalIgnoreCase);
            _sectionHeading.Text = zh
                ? $"AI 队友 ({bots.Count}) · {modelTag} · 点牌/药水可指挥"
                : $"AI TEAMMATES ({bots.Count}) · {modelTag} · Click to command";
        }

        if (_pauseBtn != null)
        {
            _pauseBtn.Text = prefs.Paused
                ? (zh ? "▶ 继续 (F6)" : "▶ Resume (F6)")
                : (zh ? "⏸ 暂停 (F6)" : "⏸ Pause (F6)");
        }
        if (_voteBtn != null)
        {
            bool follow = prefs.VotingMode == TeammateVotingMode.FollowHuman;
            _voteBtn.Text = zh
                ? (follow ? "投票: 跟票" : "投票: AI 自主")
                : (follow ? "Vote: Follow" : "Vote: AI Auto");
        }
        if (_speedBtn != null)
        {
            _speedBtn.Text = zh ? $"出牌: {prefs.ActionDelayMs}ms" : $"Pace: {prefs.ActionDelayMs}ms";
        }
        if (_coopBtn != null)
        {
            _coopBtn.Text = prefs.CombatCoopMode switch
            {
                TeammateCombatCoopMode.FreeConcurrent => zh ? "战斗: 并发" : "Play: Free",
                TeammateCombatCoopMode.WaitHumanEndTurn => zh ? "战斗: 等结束" : "Play: Wait End",
                TeammateCombatCoopMode.WaitHumanFirst => zh ? "战斗: 等我打完" : "Play: You 1st",
                _ => "Play",
            };
        }

        if (_alertPanel != null && _alertLabel != null)
        {
            bool hasWarn = !string.IsNullOrWhiteSpace(warningBanner);
            _alertPanel.Visible = hasWarn;
            if (hasWarn)
            {
                _alertLabel.Text = warningBanner;
            }
        }

        string sig = ComputeRenderSignature(bots, warningBanner, prefs);
        if (string.Equals(sig, _lastRenderSignature, StringComparison.Ordinal))
        {
            return;
        }
        _lastRenderSignature = sig;

        foreach (Node child in _botsBox.GetChildren())
        {
            child.QueueFree();
        }

        for (int i = 0; i < bots.Count; i++)
        {
            BuildBotCard(bots[i], zh, lang);
        }
    }

    private void BuildBotCard(BotStatusSnapshot b, bool zh, string lang)
    {
        if (_botsBox == null)
        {
            return;
        }

        bool expanded = !_collapsedBots.Contains(b.BotId);
        var container = new VBoxContainer();
        container.AddThemeConstantOverride("separation", 4);

        // 1. Uniform teal gloss header row for this bot
        var rowPanel = new PanelContainer();
        HudTheme.ApplyActionRowStyle(rowPanel, isTop: false, isHovered: false, _hostStyle);

        var rowBox = new HBoxContainer();
        rowBox.AddThemeConstantOverride("separation", 5);
        rowPanel.AddChild(rowBox);

        var toggleBtn = new Button
        {
            Text = expanded ? "▾" : "▸",
            CustomMinimumSize = new Vector2(20, 20),
        };
        HudTheme.ApplyHeaderButtonStyle(toggleBtn, _hostStyle, fontSize: 10, padX: 2, padY: 0);
        ulong botId = b.BotId;
        toggleBtn.Pressed += () =>
        {
            if (!_collapsedBots.Add(botId))
            {
                _collapsedBots.Remove(botId);
            }
            _lastRenderSignature = string.Empty;
        };
        rowBox.AddChild(toggleBtn);

        var nameLbl = new Label
        {
            Text = b.Name,
            VerticalAlignment = VerticalAlignment.Center,
        };
        nameLbl.AddThemeFontSizeOverride("font_size", 12);
        nameLbl.AddThemeColorOverride("font_color", HudTheme.GetActionNameColor(_hostStyle, isTop: false));
        HudTheme.ApplyLabelEmphasis(nameLbl, _hostStyle, lang, bold: true, outlineSize: 2);
        rowBox.AddChild(nameLbl);

        float hpRatio = b.MaxHp > 0 ? (float)b.Hp / b.MaxHp : 0f;
        var hpLbl = new Label
        {
            Text = b.InCombat && b.Block > 0 ? $"{b.Hp}/{b.MaxHp} +{b.Block}" : $"{b.Hp}/{b.MaxHp}",
            VerticalAlignment = VerticalAlignment.Center,
        };
        hpLbl.AddThemeFontSizeOverride("font_size", 11);
        hpLbl.AddThemeColorOverride("font_color", HudTheme.GetWinRateColor(hpRatio, lang, _hostStyle));
        HudTheme.ApplyLabelEmphasis(hpLbl, _hostStyle, lang, bold: true, outlineSize: 1);
        rowBox.AddChild(hpLbl);

        if (b.InCombat)
        {
            var energyLbl = new Label
            {
                Text = $"⚡{b.Energy}/{b.MaxEnergy}",
                VerticalAlignment = VerticalAlignment.Center,
            };
            energyLbl.AddThemeFontSizeOverride("font_size", 11);
            energyLbl.AddThemeColorOverride("font_color", HudTheme.GetGoldAccent(_hostStyle));
            HudTheme.ApplyLabelEmphasis(energyLbl, _hostStyle, lang, bold: true, outlineSize: 1);
            rowBox.AddChild(energyLbl);
        }

        var statusLbl = new Label
        {
            Text = b.StatusText,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            ClipText = true,
        };
        statusLbl.AddThemeFontSizeOverride("font_size", 11);
        statusLbl.AddThemeColorOverride("font_color", HudTheme.GetActionProbColor(_hostStyle, isTop: false));
        HudTheme.ApplyLabelEmphasis(statusLbl, _hostStyle, lang, bold: false, outlineSize: 1);
        rowBox.AddChild(statusLbl);

        container.AddChild(rowPanel);

        // 2. Expanded drawer: Potions + Hand Cards + End Turn + inline Target Picker
        bool hasContent = b.Potions.Count > 0 || (b.InCombat && b.Hp > 0);
        if (expanded && hasContent)
        {
            var drawerPanel = new PanelContainer();
            drawerPanel.AddThemeStyleboxOverride("panel", HudTheme.CreateInfoStyle(_hostStyle, radius: 6, padX: 6, padY: 5));

            var drawer = new VBoxContainer();
            drawer.AddThemeConstantOverride("separation", 4);
            drawerPanel.AddChild(drawer);

            // Potions bar
            if (b.Potions.Count > 0)
            {
                var potFlow = new HFlowContainer();
                potFlow.AddThemeConstantOverride("h_separation", 4);
                potFlow.AddThemeConstantOverride("v_separation", 4);
                for (int p = 0; p < b.Potions.Count; p++)
                {
                    BotPotionView pot = b.Potions[p];
                    var potBtn = new Button
                    {
                        Text = $"🧪 {pot.Title}",
                        Disabled = !pot.Usable,
                    };
                    HudTheme.ApplyToggleStyle(potBtn, pot.Usable, _hostStyle);
                    potBtn.AddThemeFontSizeOverride("font_size", 10);
                    potBtn.Pressed += () => OnPotionClicked(botId, pot);
                    potFlow.AddChild(potBtn);
                }
                drawer.AddChild(potFlow);
            }

            // Combat Hand cards + End Turn
            if (b.InCombat && b.Hp > 0)
            {
                var handFlow = new HFlowContainer();
                handFlow.AddThemeConstantOverride("h_separation", 4);
                handFlow.AddThemeConstantOverride("v_separation", 4);

                for (int c = 0; c < b.HandCards.Count; c++)
                {
                    BotHandCardView card = b.HandCards[c];
                    var cardBtn = new Button
                    {
                        Text = $"[{card.CostText}] {card.Title}",
                        Disabled = !card.Playable,
                    };
                    HudTheme.ApplyToggleStyle(cardBtn, card.Playable, _hostStyle);
                    cardBtn.AddThemeFontSizeOverride("font_size", 10);
                    cardBtn.Pressed += () => OnCardClicked(botId, card);
                    handFlow.AddChild(cardBtn);
                }

                if (!b.EndedTurn)
                {
                    var endBtn = new Button
                    {
                        Text = zh ? "结束回合" : "End Turn",
                    };
                    HudTheme.ApplyStepButtonStyle(endBtn, _hostStyle);
                    endBtn.AddThemeFontSizeOverride("font_size", 10);
                    endBtn.Pressed += () =>
                    {
                        _pendingTarget = null;
                        _lastRenderSignature = string.Empty;
                        ManualEndTurnRequested?.Invoke(botId);
                    };
                    handFlow.AddChild(endBtn);
                }

                drawer.AddChild(handFlow);
            }

            // Inline target picker bar (shown right under hand when user clicks a targeted card/potion)
            if (_pendingTarget != null && _pendingTarget.BotId == botId)
            {
                PendingManualTarget pt = _pendingTarget;
                var targetBox = new HFlowContainer();
                targetBox.AddThemeConstantOverride("h_separation", 4);
                targetBox.AddThemeConstantOverride("v_separation", 4);

                var promptLbl = new Label
                {
                    Text = zh ? $"🎯 目标({pt.Label}):" : $"🎯 Target({pt.Label}):",
                    VerticalAlignment = VerticalAlignment.Center,
                };
                promptLbl.AddThemeFontSizeOverride("font_size", 10);
                promptLbl.AddThemeColorOverride("font_color", HudTheme.GetGoldAccent(_hostStyle));
                targetBox.AddChild(promptLbl);

                for (int t = 0; t < pt.Targets.Count; t++)
                {
                    BotTargetView tv = pt.Targets[t];
                    var tBtn = new Button { Text = tv.Label };
                    HudTheme.ApplyStepButtonStyle(tBtn, _hostStyle);
                    tBtn.AddThemeFontSizeOverride("font_size", 10);
                    tBtn.Pressed += () =>
                    {
                        _pendingTarget = null;
                        _lastRenderSignature = string.Empty;
                        if (pt.Card != null)
                        {
                            ManualPlayCardRequested?.Invoke(botId, pt.Card, tv.Creature);
                        }
                        else if (pt.PotionSlotIndex >= 0)
                        {
                            ManualUsePotionRequested?.Invoke(botId, pt.PotionSlotIndex, tv.Creature);
                        }
                    };
                    targetBox.AddChild(tBtn);
                }

                var cancelBtn = new Button { Text = zh ? "取消" : "Cancel" };
                HudTheme.ApplyHeaderButtonStyle(cancelBtn, _hostStyle, fontSize: 10);
                cancelBtn.Pressed += () =>
                {
                    _pendingTarget = null;
                    _lastRenderSignature = string.Empty;
                };
                targetBox.AddChild(cancelBtn);

                drawer.AddChild(targetBox);
            }

            container.AddChild(drawerPanel);
        }

        _botsBox.AddChild(container);
    }

    private void OnCardClicked(ulong botId, BotHandCardView card)
    {
        if (!card.Playable)
        {
            return;
        }
        if (!card.NeedsTarget)
        {
            _pendingTarget = null;
            _lastRenderSignature = string.Empty;
            ManualPlayCardRequested?.Invoke(botId, card.Card, null);
            return;
        }
        if (card.ValidTargets.Count == 1)
        {
            _pendingTarget = null;
            _lastRenderSignature = string.Empty;
            ManualPlayCardRequested?.Invoke(botId, card.Card, card.ValidTargets[0].Creature);
            return;
        }
        if (card.ValidTargets.Count > 1)
        {
            _pendingTarget = new PendingManualTarget
            {
                BotId = botId,
                Label = card.Title,
                Card = card.Card,
                Targets = card.ValidTargets,
            };
            _lastRenderSignature = string.Empty;
        }
    }

    private void OnPotionClicked(ulong botId, BotPotionView pot)
    {
        if (!pot.Usable)
        {
            return;
        }
        if (!pot.NeedsTarget)
        {
            _pendingTarget = null;
            _lastRenderSignature = string.Empty;
            ManualUsePotionRequested?.Invoke(botId, pot.SlotIndex, null);
            return;
        }
        if (pot.ValidTargets.Count == 1)
        {
            _pendingTarget = null;
            _lastRenderSignature = string.Empty;
            ManualUsePotionRequested?.Invoke(botId, pot.SlotIndex, pot.ValidTargets[0].Creature);
            return;
        }
        if (pot.ValidTargets.Count > 1)
        {
            _pendingTarget = new PendingManualTarget
            {
                BotId = botId,
                Label = pot.Title,
                PotionSlotIndex = pot.SlotIndex,
                Targets = pot.ValidTargets,
            };
            _lastRenderSignature = string.Empty;
        }
    }

    private string ComputeRenderSignature(IReadOnlyList<BotStatusSnapshot> bots, string? warningBanner, TeammatePreferences prefs)
    {
        var sb = new StringBuilder(256);
        sb.Append((int)_hostStyle).Append('|').Append(_hostLang).Append('|')
          .Append(prefs.Paused).Append('|').Append((int)prefs.VotingMode).Append('|')
          .Append(prefs.SpeedPresetIndex).Append('|').Append((int)prefs.CombatCoopMode).Append('|')
          .Append(warningBanner ?? "").Append('|');
        if (_pendingTarget != null)
        {
            sb.Append("T:").Append(_pendingTarget.BotId).Append(':').Append(_pendingTarget.Label).Append(':')
              .Append(_pendingTarget.Targets.Count).Append('|');
        }
        for (int i = 0; i < bots.Count; i++)
        {
            BotStatusSnapshot b = bots[i];
            sb.Append(b.BotId).Append(':').Append(_collapsedBots.Contains(b.BotId)).Append(':')
              .Append(b.Name).Append(':').Append(b.Hp).Append('/').Append(b.MaxHp).Append('+')
              .Append(b.Block).Append('E').Append(b.Energy).Append('/').Append(b.MaxEnergy).Append(':')
              .Append(b.InCombat).Append(':').Append(b.EndedTurn).Append(':').Append(b.StatusText).Append('#');
            for (int c = 0; c < b.HandCards.Count; c++)
            {
                BotHandCardView card = b.HandCards[c];
                sb.Append(card.Title).Append(card.CostText).Append(card.Playable ? '1' : '0').Append(',');
            }
            sb.Append('P');
            for (int p = 0; p < b.Potions.Count; p++)
            {
                BotPotionView pot = b.Potions[p];
                sb.Append(pot.SlotIndex).Append(pot.Title).Append(pot.Usable ? '1' : '0').Append(',');
            }
            sb.Append(';');
        }
        return sb.ToString();
    }

    private void ApplyTheme()
    {
        if (_root == null || !GodotObject.IsInstanceValid(_root))
        {
            return;
        }
        TeammatePreferences prefs = AiTeammateMod.Preferences;
        string lang = string.IsNullOrWhiteSpace(_hostLang) ? AiTeammateMod.GameLanguage : _hostLang;

        if (_sectionHeading != null)
        {
            _sectionHeading.AddThemeColorOverride("font_color", HudTheme.GetRecHeadingColor(_hostStyle));
            HudTheme.ApplyLabelEmphasis(_sectionHeading, _hostStyle, lang, bold: true, outlineSize: 2);
        }
        if (_pauseBtn != null)
        {
            if (prefs.Paused)
            {
                HudTheme.ApplyStepButtonStyle(_pauseBtn, _hostStyle);
            }
            else
            {
                HudTheme.ApplyToolbarButtonStyle(_pauseBtn, _hostStyle);
            }
        }
        if (_voteBtn != null)
        {
            HudTheme.ApplyToggleStyle(_voteBtn, prefs.VotingMode == TeammateVotingMode.FollowHuman, _hostStyle);
        }
        if (_speedBtn != null)
        {
            HudTheme.ApplyToolbarButtonStyle(_speedBtn, _hostStyle);
        }
        if (_coopBtn != null)
        {
            HudTheme.ApplyToolbarButtonStyle(_coopBtn, _hostStyle);
        }
        if (_alertPanel != null && _alertLabel != null)
        {
            _alertPanel.AddThemeStyleboxOverride("panel", HudTheme.CreateBannerStyle(_hostStyle, isError: false));
            _alertLabel.AddThemeColorOverride("font_color", HudTheme.GetBannerTextColor(_hostStyle, isError: false));
        }
    }
}
