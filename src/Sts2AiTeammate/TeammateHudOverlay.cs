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
    private HSeparator? _separator;
    private Label? _sectionHeading;
    private HBoxContainer? _toolbarRow;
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
    private bool _hostCompact;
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

        _separator = new HSeparator();
        _root.AddChild(_separator);

        _sectionHeading = new Label();
        _sectionHeading.AddThemeFontSizeOverride("font_size", 11);
        _root.AddChild(_sectionHeading);

        // Single compact toolbar row: Pause/Resume | Vote | Speed (L/R click) | Combat Co-op Mode
        _toolbarRow = new HBoxContainer();
        _toolbarRow.AddThemeConstantOverride("separation", 4);
        _root.AddChild(_toolbarRow);

        _pauseBtn = new Button { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _pauseBtn.Pressed += () =>
        {
            AiTeammateMod.Preferences.Paused = !AiTeammateMod.Preferences.Paused;
            AiTeammateMod.SavePreferences();
            _lastRenderSignature = string.Empty;
            ApplyTheme();
        };
        _toolbarRow.AddChild(_pauseBtn);

        _voteBtn = new Button { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _voteBtn.Pressed += () =>
        {
            AiTeammateMod.Preferences.CycleVotingMode();
            AiTeammateMod.SavePreferences();
            _lastRenderSignature = string.Empty;
            ApplyTheme();
        };
        _toolbarRow.AddChild(_voteBtn);

        _speedBtn = new Button { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _speedBtn.Pressed += () =>
        {
            AiTeammateMod.Preferences.StepSpeed(1);
            AiTeammateMod.SavePreferences();
            _lastRenderSignature = string.Empty;
        };
        _speedBtn.GuiInput += ev =>
        {
            if (ev is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Right)
            {
                AiTeammateMod.Preferences.StepSpeed(-1);
                AiTeammateMod.SavePreferences();
                _lastRenderSignature = string.Empty;
            }
        };
        _toolbarRow.AddChild(_speedBtn);

        _coopBtn = new Button { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _coopBtn.Pressed += () =>
        {
            AiTeammateMod.Preferences.CycleCombatCoopMode();
            AiTeammateMod.SavePreferences();
            _lastRenderSignature = string.Empty;
        };
        _toolbarRow.AddChild(_coopBtn);

        _alertPanel = new PanelContainer { Visible = false };
        _alertLabel = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _alertLabel.AddThemeFontSizeOverride("font_size", 11);
        _alertPanel.AddChild(_alertLabel);
        _root.AddChild(_alertPanel);

        _botsBox = new VBoxContainer();
        _botsBox.AddThemeConstantOverride("separation", 5);
        _root.AddChild(_botsBox);

        _lastRenderSignature = string.Empty;
        ApplyCompactLayout();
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

    public void OnHostCompactChanged(bool compact)
    {
        if (_hostCompact == compact)
        {
            return;
        }
        _hostCompact = compact;
        _lastRenderSignature = string.Empty;
        ApplyCompactLayout();
    }

    private void ApplyCompactLayout()
    {
        bool full = !_hostCompact;
        if (_sectionHeading != null && GodotObject.IsInstanceValid(_sectionHeading))
        {
            _sectionHeading.Visible = full;
        }
        if (_toolbarRow != null && GodotObject.IsInstanceValid(_toolbarRow))
        {
            _toolbarRow.Visible = full;
        }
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
                ? $"AI 队友 ({bots.Count}) · {modelTag}"
                : $"AI TEAMMATES ({bots.Count}) · {modelTag}";
        }

        if (_pauseBtn != null)
        {
            _pauseBtn.Text = prefs.Paused
                ? (zh ? "▶ 继续" : "▶ Play")
                : (zh ? "⏸ 暂停" : "⏸ Pause");
            _pauseBtn.TooltipText = zh
                ? "暂停或继续 AI 队友自动行动（快捷键 F6；暂停时仍可点击手牌/药水手动指挥）"
                : "Pause or resume AI teammates (F6; manual card/potion commands still work while paused)";
        }
        if (_voteBtn != null)
        {
            bool follow = prefs.VotingMode == TeammateVotingMode.FollowHuman;
            _voteBtn.Text = zh
                ? (follow ? "跟票" : "自主")
                : (follow ? "Follow" : "AI Vote");
            _voteBtn.TooltipText = zh
                ? (follow ? "投票策略：跟票（地图与共享事件跟随你的选择，点击切换为 AI 自主投票）"
                          : "投票策略：AI 自主（由模型独立投票，点击切换为跟随你的选择）")
                : (follow ? "Voting: Follow your map & shared event votes (click to switch to AI Vote)"
                          : "Voting: AI votes independently (click to switch to Follow)");
        }
        if (_speedBtn != null)
        {
            float sec = prefs.ActionDelaySeconds;
            _speedBtn.Text = $"{sec:0.00}s";
            _speedBtn.TooltipText = zh
                ? "AI 队友自动操作间隔（0.10s–2.50s）：左键变慢，右键变快"
                : "AI teammate action delay (0.10s–2.50s): Left-click slower, Right-click faster";
        }
        if (_coopBtn != null)
        {
            _coopBtn.Text = prefs.CombatCoopMode switch
            {
                TeammateCombatCoopMode.FreeConcurrent => zh ? "并发" : "Free",
                TeammateCombatCoopMode.WaitHumanEndTurn => zh ? "等结束" : "WaitEnd",
                TeammateCombatCoopMode.WaitHumanFirst => zh ? "等打完" : "You 1st",
                _ => "Free",
            };
            _coopBtn.TooltipText = prefs.CombatCoopMode switch
            {
                TeammateCombatCoopMode.FreeConcurrent => zh
                    ? "战斗配合：并发出牌（AI 与你同时出牌，打完自动结束回合；点击切换）"
                    : "Combat pacing: Free concurrent play (AI plays alongside you; click to cycle)",
                TeammateCombatCoopMode.WaitHumanEndTurn => zh
                    ? "战斗配合：等你结束回合（AI 自由出牌，但等你点结束回合后再结束自己的回合；点击切换）"
                    : "Combat pacing: Wait End Turn (AI plays cards freely, holds End Turn until you end turn; click to cycle)",
                _ => zh
                    ? "战斗配合：等你先打完（AI 等你结束回合后再开始出牌；点击切换）"
                    : "Combat pacing: You 1st (AI waits until you end turn before playing; click to cycle)",
            };
        }

        if (_alertPanel != null && _alertLabel != null)
        {
            bool hasWarn = !_hostCompact && !string.IsNullOrWhiteSpace(warningBanner);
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

        bool expanded = !_hostCompact && !_collapsedBots.Contains(b.BotId);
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
            TooltipText = zh
                ? (_hostCompact ? "精简模式下仅显示折叠栏（退出精简模式可展开手牌与药水）" : "展开或折叠该 AI 队友的手牌与药水")
                : (_hostCompact ? "Compact mode shows collapsed bars only (exit Compact to expand hand & potions)" : "Expand or collapse this AI teammate's hand & potions"),
            Disabled = _hostCompact,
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
                    string recPrefix = pot.IsRecommended ? "★ " : "";
                    string recSuffix = pot.IsRecommended && pot.RecommendProb > 0f ? $" {MathF.Round(pot.RecommendProb * 100f):0}%" : "";
                    var potBtn = new Button
                    {
                        Text = $"{recPrefix}🧪 {pot.Title}{recSuffix}",
                        Disabled = !pot.Usable,
                        TooltipText = BuildPotionTooltip(pot, zh),
                    };
                    if (pot.IsRecommended && pot.Usable)
                    {
                        HudTheme.ApplyStepButtonStyle(potBtn, _hostStyle);
                    }
                    else
                    {
                        HudTheme.ApplyToggleStyle(potBtn, pot.Usable, _hostStyle);
                    }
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
                    string recPrefix = card.IsRecommended ? "★ " : "";
                    string recSuffix = card.IsRecommended && card.RecommendProb > 0f ? $" {MathF.Round(card.RecommendProb * 100f):0}%" : "";
                    var cardBtn = new Button
                    {
                        Text = $"{recPrefix}[{card.CostText}] {card.Title}{recSuffix}",
                        Disabled = !card.Playable,
                        TooltipText = BuildCardTooltip(card, zh),
                    };
                    if (card.IsRecommended && card.Playable)
                    {
                        HudTheme.ApplyStepButtonStyle(cardBtn, _hostStyle);
                    }
                    else
                    {
                        HudTheme.ApplyToggleStyle(cardBtn, card.Playable, _hostStyle);
                    }
                    cardBtn.AddThemeFontSizeOverride("font_size", 10);
                    cardBtn.Pressed += () => OnCardClicked(botId, card);
                    handFlow.AddChild(cardBtn);
                }

                if (!b.EndedTurn)
                {
                    string endPrefix = b.EndTurnRecommended ? "★ " : "";
                    string endSuffix = b.EndTurnRecommended && b.EndTurnRecommendProb > 0f
                        ? $" {MathF.Round(b.EndTurnRecommendProb * 100f):0}%"
                        : "";
                    var endBtn = new Button
                    {
                        Text = $"{endPrefix}{(zh ? "结束回合" : "End Turn")}{endSuffix}",
                        TooltipText = b.EndTurnRecommended
                            ? (zh ? $"AI 推荐结束回合（置信度 {MathF.Round(b.EndTurnRecommendProb * 100f):0}%）；点击立即指挥该队友结束回合"
                                  : $"AI recommends End Turn ({MathF.Round(b.EndTurnRecommendProb * 100f):0}%); click to end this teammate's turn now")
                            : (zh ? "立即指挥该 AI 队友结束本回合" : "Immediately command this AI teammate to end its turn"),
                    };
                    if (b.EndTurnRecommended)
                    {
                        HudTheme.ApplyStepButtonStyle(endBtn, _hostStyle);
                    }
                    else
                    {
                        HudTheme.ApplyToolbarButtonStyle(endBtn, _hostStyle);
                    }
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
        sb.Append((int)_hostStyle).Append('|').Append(_hostLang).Append('|').Append(_hostCompact).Append('|')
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
              .Append(b.InCombat).Append(':').Append(b.EndedTurn).Append(':').Append(b.EndTurnRecommended).Append(':')
              .Append(b.StatusText).Append('#');
            for (int c = 0; c < b.HandCards.Count; c++)
            {
                BotHandCardView card = b.HandCards[c];
                sb.Append(card.Title).Append(card.CostText).Append(card.Playable ? '1' : '0')
                  .Append(card.IsRecommended ? 'R' : 'n').Append((int)(card.RecommendProb * 100f)).Append(',');
            }
            sb.Append('P');
            for (int p = 0; p < b.Potions.Count; p++)
            {
                BotPotionView pot = b.Potions[p];
                sb.Append(pot.SlotIndex).Append(pot.Title).Append(pot.Usable ? '1' : '0')
                  .Append(pot.IsRecommended ? 'R' : 'n').Append((int)(pot.RecommendProb * 100f)).Append(',');
            }
            sb.Append(';');
        }
        return sb.ToString();
    }

    private static string BuildCardTooltip(BotHandCardView card, bool zh)
    {
        if (!card.Playable)
        {
            return zh ? $"[{card.CostText}] {card.Title}（当前无法打出）" : $"[{card.CostText}] {card.Title} (unplayable right now)";
        }
        if (card.IsRecommended)
        {
            string targetNote = string.IsNullOrWhiteSpace(card.RecommendTargetName)
                ? ""
                : (zh ? $" → {card.RecommendTargetName}" : $" -> {card.RecommendTargetName}");
            return zh
                ? $"★ AI 推荐打出（{MathF.Round(card.RecommendProb * 100f):0}%{targetNote}）；点击立即指挥 AI 打出"
                : $"★ AI recommended ({MathF.Round(card.RecommendProb * 100f):0}%{targetNote}); click to command AI to play now";
        }
        return zh
            ? (card.NeedsTarget ? $"点击后选择目标，指挥 AI 立即打出「{card.Title}」" : $"点击指挥 AI 立即打出「{card.Title}」")
            : (card.NeedsTarget ? $"Click to choose target and command AI to play {card.Title}" : $"Click to command AI to play {card.Title}");
    }

    private static string BuildPotionTooltip(BotPotionView pot, bool zh)
    {
        if (!pot.Usable)
        {
            return zh ? $"{pot.Title}（当前不可使用）" : $"{pot.Title} (not usable right now)";
        }
        if (pot.IsRecommended)
        {
            string targetNote = string.IsNullOrWhiteSpace(pot.RecommendTargetName)
                ? ""
                : (zh ? $" → {pot.RecommendTargetName}" : $" -> {pot.RecommendTargetName}");
            return zh
                ? $"★ AI 推荐使用（{MathF.Round(pot.RecommendProb * 100f):0}%{targetNote}）；点击立即指挥 AI 使用"
                : $"★ AI recommended ({MathF.Round(pot.RecommendProb * 100f):0}%{targetNote}); click to command AI to use now";
        }
        return zh
            ? (pot.NeedsTarget ? $"点击后选择目标，指挥 AI 立即使用「{pot.Title}」" : $"点击指挥 AI 立即使用「{pot.Title}」")
            : (pot.NeedsTarget ? $"Click to choose target and command AI to use {pot.Title}" : $"Click to command AI to use {pot.Title}");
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
