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
/// Shows each AI teammate's name, live status, Hand cards, and Potions, and allows direct manual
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
    private readonly HashSet<ulong> _compactExpandedBots = new();
    private readonly Dictionary<ulong, Label> _botStatusLabels = new();
    private PendingManualTarget? _pendingTarget;
    private string _lastRenderSignature = string.Empty;
    private string _lastToolbarSignature = string.Empty;

    private HudStyle _hostStyle = HudStyle.Spire;
    private string _hostLang = "eng";
    private bool _hostCompact;
    private bool _visible;
    private bool _registered;

    public string Id => AiTeammateMod.ModId;
    public bool IsVisibleInTree => _visible && _root != null && GodotObject.IsInstanceValid(_root) && _root.IsVisibleInTree();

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
            _lastToolbarSignature = string.Empty;
            ApplyTheme();
        };
        _toolbarRow.AddChild(_pauseBtn);

        _voteBtn = new Button { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _voteBtn.Pressed += () =>
        {
            AiTeammateMod.Preferences.CycleVotingMode();
            AiTeammateMod.SavePreferences();
            _lastToolbarSignature = string.Empty;
            ApplyTheme();
        };
        _toolbarRow.AddChild(_voteBtn);

        _speedBtn = new Button { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _speedBtn.Pressed += () =>
        {
            AiTeammateMod.Preferences.StepSpeed(1);
            AiTeammateMod.SavePreferences();
            _lastToolbarSignature = string.Empty;
        };
        _speedBtn.GuiInput += ev =>
        {
            if (ev is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Right)
            {
                AiTeammateMod.Preferences.StepSpeed(-1);
                AiTeammateMod.SavePreferences();
                _lastToolbarSignature = string.Empty;
            }
        };
        _toolbarRow.AddChild(_speedBtn);

        _coopBtn = new Button { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _coopBtn.Pressed += () =>
        {
            AiTeammateMod.Preferences.CycleCombatCoopMode();
            AiTeammateMod.SavePreferences();
            _lastToolbarSignature = string.Empty;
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

        VBoxContainer builtRoot = _root;
        builtRoot.TreeExiting += () =>
        {
            if (ReferenceEquals(_root, builtRoot))
            {
                _root = null;
                _separator = null;
                _sectionHeading = null;
                _toolbarRow = null;
                _alertPanel = null;
                _alertLabel = null;
                _botsBox = null;
                _pauseBtn = null;
                _voteBtn = null;
                _speedBtn = null;
                _coopBtn = null;
                _botStatusLabels.Clear();
                _lastRenderSignature = string.Empty;
                _lastToolbarSignature = string.Empty;
            }
        };

        _botStatusLabels.Clear();
        _lastRenderSignature = string.Empty;
        _lastToolbarSignature = string.Empty;
        ApplyCompactLayout();
        ApplyTheme();
        return _root;
    }

    public void OnHostThemeChanged(HudStyle style, string language)
    {
        _hostStyle = style;
        _hostLang = string.IsNullOrWhiteSpace(language) ? AiTeammateMod.GameLanguage : language;
        _lastRenderSignature = string.Empty;
        _lastToolbarSignature = string.Empty;
        ApplyTheme();
    }

    public void OnHostCompactChanged(bool compact)
    {
        if (_hostCompact == compact)
        {
            return;
        }
        _hostCompact = compact;
        if (compact)
        {
            // Entering Compact mode starts cleanly with collapsed teammate bars (each can be expanded on click).
            _compactExpandedBots.Clear();
        }
        _lastRenderSignature = string.Empty;
        _lastToolbarSignature = string.Empty;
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

        string lang = string.IsNullOrWhiteSpace(_hostLang) ? AiTeammateMod.GameLanguage : _hostLang;
        TeammateStrings loc = TeammateLocalization.For(lang);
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

        string toolbarSig = ComputeToolbarSignature(bots.Count, warningBanner, prefs);
        if (!string.Equals(toolbarSig, _lastToolbarSignature, StringComparison.Ordinal))
        {
            _lastToolbarSignature = toolbarSig;
            if (_sectionHeading != null)
            {
                string modelTag = AiTeammateMod.ActiveModelName.Replace(".snm", "", StringComparison.OrdinalIgnoreCase);
                _sectionHeading.Text = loc.HudHeading(bots.Count, modelTag);
            }

            if (_pauseBtn != null)
            {
                _pauseBtn.Text = prefs.Paused ? loc.BtnResume : loc.BtnPause;
                _pauseBtn.TooltipText = loc.TipPause;
            }
            if (_voteBtn != null)
            {
                bool follow = prefs.VotingMode == TeammateVotingMode.FollowHuman;
                _voteBtn.Text = follow ? loc.BtnVoteFollow : loc.BtnVoteAi;
                _voteBtn.TooltipText = follow ? loc.TipVoteFollow : loc.TipVoteAi;
            }
            if (_speedBtn != null)
            {
                float sec = prefs.ActionDelaySeconds;
                _speedBtn.Text = $"{sec:0.00}s";
                _speedBtn.TooltipText = loc.TipSpeed;
            }
            if (_coopBtn != null)
            {
                bool together = prefs.CombatCoopMode == TeammateCombatCoopMode.PlayTogether;
                _coopBtn.Text = together ? loc.BtnCoopTogether : loc.BtnCoopYouFirst;
                _coopBtn.TooltipText = together ? loc.TipCoopTogether : loc.TipCoopYouFirst;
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
        }

        // Structural signature excludes StatusText so status-only changes update labels in-place without
        // QueueFree + AddChild rebuilding the entire Godot Control subtree.
        string sig = ComputeRenderSignature(bots, prefs);
        if (string.Equals(sig, _lastRenderSignature, StringComparison.Ordinal))
        {
            for (int i = 0; i < bots.Count; i++)
            {
                BotStatusSnapshot b = bots[i];
                if (_botStatusLabels.TryGetValue(b.BotId, out Label? lbl)
                    && GodotObject.IsInstanceValid(lbl)
                    && !string.Equals(lbl.Text, b.StatusText, StringComparison.Ordinal))
                {
                    lbl.Text = b.StatusText;
                }
            }
            return;
        }
        _lastRenderSignature = sig;
        _botStatusLabels.Clear();

        foreach (Node child in _botsBox.GetChildren())
        {
            child.QueueFree();
        }

        for (int i = 0; i < bots.Count; i++)
        {
            BuildBotCard(bots[i], loc, lang);
        }
    }

    public bool IsBotExpanded(ulong botId) =>
        _hostCompact ? _compactExpandedBots.Contains(botId) : !_collapsedBots.Contains(botId);

    private void ToggleBotExpanded(ulong botId)
    {
        if (_hostCompact)
        {
            if (!_compactExpandedBots.Add(botId))
            {
                _compactExpandedBots.Remove(botId);
            }
        }
        else
        {
            if (!_collapsedBots.Add(botId))
            {
                _collapsedBots.Remove(botId);
            }
        }
        _lastRenderSignature = string.Empty;
    }

    private void BuildBotCard(BotStatusSnapshot b, TeammateStrings loc, string lang)
    {
        if (_botsBox == null)
        {
            return;
        }

        bool expanded = IsBotExpanded(b.BotId);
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
            TooltipText = loc.TipToggleExpand,
        };
        HudTheme.ApplyHeaderButtonStyle(toggleBtn, _hostStyle, fontSize: 10, padX: 2, padY: 0);
        ulong botId = b.BotId;
        toggleBtn.Pressed += () => ToggleBotExpanded(botId);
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
        _botStatusLabels[botId] = statusLbl;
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
                        TooltipText = BuildPotionTooltip(pot, loc),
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
                        TooltipText = BuildCardTooltip(card, loc),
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
                    int endPct = (int)MathF.Round(b.EndTurnRecommendProb * 100f);
                    string endSuffix = b.EndTurnRecommended && endPct > 0 ? $" {endPct}%" : "";
                    var endBtn = new Button
                    {
                        Text = $"{endPrefix}{loc.BtnEndTurn}{endSuffix}",
                        TooltipText = b.EndTurnRecommended ? loc.TipEndTurnRec(endPct) : loc.TipEndTurn,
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
                    Text = loc.TargetPrompt(pt.Label),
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

                var cancelBtn = new Button { Text = loc.BtnCancel };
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

    private string ComputeToolbarSignature(int botCount, string? warningBanner, TeammatePreferences prefs)
    {
        return $"{(int)_hostStyle}|{_hostLang}|{_hostCompact}|{botCount}|{AiTeammateMod.ActiveModelName}|{prefs.Paused}|{(int)prefs.VotingMode}|{prefs.ActionGapPresetIndex}|{(int)prefs.CombatCoopMode}|{warningBanner ?? ""}";
    }

    private string ComputeRenderSignature(IReadOnlyList<BotStatusSnapshot> bots, TeammatePreferences prefs)
    {
        var sb = new StringBuilder(256);
        sb.Append((int)_hostStyle).Append('|').Append(_hostLang).Append('|').Append(_hostCompact).Append('|');
        if (_pendingTarget != null)
        {
            sb.Append("T:").Append(_pendingTarget.BotId).Append(':').Append(_pendingTarget.Label).Append(':')
              .Append(_pendingTarget.Targets.Count).Append('|');
        }
        for (int i = 0; i < bots.Count; i++)
        {
            BotStatusSnapshot b = bots[i];
            sb.Append(b.BotId).Append(':').Append(IsBotExpanded(b.BotId)).Append(':')
              .Append(b.Name).Append(':').Append(b.Hp > 0 ? 'A' : 'D').Append(':')
              .Append(b.InCombat).Append(':').Append(b.EndedTurn).Append(':').Append(b.EndTurnRecommended).Append('#');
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

    private static string BuildCardTooltip(BotHandCardView card, TeammateStrings loc)
    {
        if (!card.Playable)
        {
            return loc.TipCardUnplayable(card.CostText, card.Title);
        }
        if (card.IsRecommended)
        {
            string targetNote = string.IsNullOrWhiteSpace(card.RecommendTargetName)
                ? ""
                : $" → {card.RecommendTargetName}";
            return loc.TipCardRec((int)MathF.Round(card.RecommendProb * 100f), targetNote);
        }
        return card.NeedsTarget ? loc.TipCardPlayTarget(card.Title) : loc.TipCardPlay(card.Title);
    }

    private static string BuildPotionTooltip(BotPotionView pot, TeammateStrings loc)
    {
        if (!pot.Usable)
        {
            return loc.TipPotionUnusable(pot.Title);
        }
        if (pot.IsRecommended)
        {
            string targetNote = string.IsNullOrWhiteSpace(pot.RecommendTargetName)
                ? ""
                : $" → {pot.RecommendTargetName}";
            return loc.TipPotionRec((int)MathF.Round(pot.RecommendProb * 100f), targetNote);
        }
        return pot.NeedsTarget ? loc.TipPotionUseTarget(pot.Title) : loc.TipPotionUse(pot.Title);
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
