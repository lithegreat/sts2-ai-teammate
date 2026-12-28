using System;
using System.Collections.Generic;
using Godot;
using Sts2Rl.Inference;
using Sts2Rl.SpireObs.Ui;

namespace Sts2AiTeammate;

/// <summary>
/// Embedded AI Teammates section mounted directly inside Sts2AiAutoPlay's unified AiModOverlay via
/// <see cref="HudExtensionRegistry"/> — zero duplicate floating window, drag handle, or ribbon header.
/// Automatically hides itself (zero height) whenever the active run has no virtual AI teammates.
/// </summary>
public sealed class TeammateHudOverlay : IHostHudExtension
{
    private VBoxContainer? _root;
    private Label? _sectionHeading;
    private PanelContainer? _alertPanel;
    private Label? _alertLabel;
    private VBoxContainer? _botsBox;
    private Button? _pauseBtn;
    private Button? _voteBtn;
    private Button? _speedBtn;
    private Button? _coopBtn;

    private HudStyle _hostStyle = HudStyle.Spire;
    private string _hostLang = "eng";
    private bool _visible;
    private bool _registered;

    public string Id => AiTeammateMod.ModId;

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
            ApplyTheme();
        };
        row1.AddChild(_pauseBtn);

        _voteBtn = new Button { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _voteBtn.Pressed += () =>
        {
            AiTeammateMod.Preferences.CycleVotingMode();
            AiTeammateMod.SavePreferences();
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
        };
        row2.AddChild(_speedBtn);

        _coopBtn = new Button { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _coopBtn.Pressed += () =>
        {
            AiTeammateMod.Preferences.CycleCombatCoopMode();
            AiTeammateMod.SavePreferences();
        };
        row2.AddChild(_coopBtn);

        _alertPanel = new PanelContainer { Visible = false };
        _alertLabel = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _alertLabel.AddThemeFontSizeOverride("font_size", 11);
        _alertPanel.AddChild(_alertLabel);
        _root.AddChild(_alertPanel);

        _botsBox = new VBoxContainer();
        _botsBox.AddThemeConstantOverride("separation", 4);
        _root.AddChild(_botsBox);

        ApplyTheme();
        return _root;
    }

    public void OnHostThemeChanged(HudStyle style, string language)
    {
        _hostStyle = style;
        _hostLang = string.IsNullOrWhiteSpace(language) ? AiTeammateMod.GameLanguage : language;
        ApplyTheme();
    }

    public void SetVisible(bool visible)
    {
        _visible = visible;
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

        foreach (Node child in _botsBox.GetChildren())
        {
            child.QueueFree();
        }

        for (int i = 0; i < bots.Count; i++)
        {
            BotStatusSnapshot b = bots[i];
            var rowPanel = new PanelContainer();
            // Uniform teal gloss across all AI teammates (never gold #1 highlight on Bot 1).
            HudTheme.ApplyActionRowStyle(rowPanel, isTop: false, isHovered: false, _hostStyle);

            var rowBox = new HBoxContainer();
            rowBox.AddThemeConstantOverride("separation", 6);
            rowPanel.AddChild(rowBox);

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
                Text = $"{b.Hp}/{b.MaxHp}",
                VerticalAlignment = VerticalAlignment.Center,
            };
            hpLbl.AddThemeFontSizeOverride("font_size", 11);
            hpLbl.AddThemeColorOverride("font_color", HudTheme.GetWinRateColor(hpRatio, lang, _hostStyle));
            HudTheme.ApplyLabelEmphasis(hpLbl, _hostStyle, lang, bold: true, outlineSize: 1);
            rowBox.AddChild(hpLbl);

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

            _botsBox.AddChild(rowPanel);
        }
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
