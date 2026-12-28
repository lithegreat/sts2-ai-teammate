using System;
using System.Collections.Generic;
using Godot;
using Sts2Rl.Inference;
using Sts2Rl.SpireObs.Ui;

namespace Sts2AiTeammate;

/// <summary>
/// Draggable, bilingual (ZH/EN) in-run HUD reusing sts2-ai's native <see cref="HudStyle.Spire"/>
/// visual system (<see cref="HudTheme"/>): parchment ribbon header (reward_banner.png), torn-edge panel
/// (reward_panel.png), teal gloss rows (reward_item_button.png), pointed hexagonal buttons
/// (reward_skip_button.png), warm cream/gold typography, and localized game fonts.
/// </summary>
public sealed class TeammateHudOverlay
{
    private const HudStyle SpireStyle = HudStyle.Spire;
    private const float ExpandedWidth = 342f;
    private const float CollapsedWidth = 248f;
    private const float ViewportMargin = 14f;

    private CanvasLayer? _layer;
    private PanelContainer? _panel;
    private PanelContainer? _headerPanel;
    private Panel? _statusDot;
    private Label? _gripLabel;
    private Label? _titleLabel;
    private PanelContainer? _badgePanel;
    private Label? _badgeLabel;
    private Button? _opacityBtn;
    private Button? _collapseBtn;

    private PanelContainer? _bodyWell;
    private TextureRect? _bodyWellBg;
    private MarginContainer? _bodyMargin;
    private PanelContainer? _alertPanel;
    private Label? _alertLabel;
    private VBoxContainer? _botsBox;
    private Label? _sectionHeading;
    private Button? _pauseBtn;
    private Button? _voteBtn;
    private Button? _speedBtn;
    private Button? _coopBtn;
    private Label? _footerLabel;

    private bool _dragging;
    private bool _hovered;
    private Vector2 _dragOffset;
    private string _appliedLang = string.Empty;

    public void EnsureAttached()
    {
        if (_layer != null && GodotObject.IsInstanceValid(_layer))
        {
            return;
        }
        SceneTree? tree = Engine.GetMainLoop() as SceneTree;
        Window? root = tree?.Root;
        if (root == null)
        {
            return;
        }

        _layer = new CanvasLayer
        {
            Name = "Sts2AiTeammateHudLayer",
            Layer = 115,
        };

        _panel = new PanelContainer
        {
            Name = "Sts2AiTeammateHudPanel",
            CustomMinimumSize = new Vector2(ExpandedWidth, 0),
            MouseFilter = Control.MouseFilterEnum.Stop,
        };
        _panel.MouseEntered += () => { _hovered = true; UpdateOpacity(); };
        _panel.MouseExited += () => { _hovered = false; UpdateOpacity(); };

        var outer = new VBoxContainer();
        outer.AddThemeConstantOverride("separation", 0);
        _panel.AddChild(outer);

        // --- Draggable ribbon header (matching sts2-ai AiModOverlay) ---
        _headerPanel = new PanelContainer
        {
            MouseFilter = Control.MouseFilterEnum.Stop,
            MouseDefaultCursorShape = Control.CursorShape.Move,
        };
        _headerPanel.GuiInput += OnHeaderGuiInput;
        outer.AddChild(_headerPanel);

        var headerRow = new HBoxContainer();
        headerRow.AddThemeConstantOverride("separation", 6);
        headerRow.MouseFilter = Control.MouseFilterEnum.Pass;
        _headerPanel.AddChild(headerRow);

        _gripLabel = new Label
        {
            Text = "⋮⋮",
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _gripLabel.AddThemeFontSizeOverride("font_size", 11);
        headerRow.AddChild(_gripLabel);

        var dotCenter = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        _statusDot = new Panel
        {
            CustomMinimumSize = new Vector2(8, 8),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        dotCenter.AddChild(_statusDot);
        headerRow.AddChild(dotCenter);

        _titleLabel = new Label
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _titleLabel.AddThemeFontSizeOverride("font_size", 13);
        headerRow.AddChild(_titleLabel);

        _badgePanel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        _badgeLabel = new Label
        {
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _badgeLabel.AddThemeFontSizeOverride("font_size", 10);
        _badgePanel.AddChild(_badgeLabel);
        headerRow.AddChild(_badgePanel);

        _opacityBtn = new Button { Text = "◐" };
        _opacityBtn.Pressed += () =>
        {
            AiTeammateMod.Preferences.CycleOpacity();
            AiTeammateMod.SavePreferences();
            UpdateOpacity();
        };
        headerRow.AddChild(_opacityBtn);

        _collapseBtn = new Button { Text = "−", CustomMinimumSize = new Vector2(22, 22) };
        _collapseBtn.Pressed += ToggleCollapse;
        headerRow.AddChild(_collapseBtn);

        // --- Body well (darkened parchment well inside torn-edge reward_panel.png) ---
        _bodyWell = new PanelContainer { ClipContents = true };
        outer.AddChild(_bodyWell);

        _bodyWellBg = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Modulate = new Color(0.22f, 0.20f, 0.18f, 0.94f),
        };
        _bodyWellBg.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _bodyWell.AddChild(_bodyWellBg);

        _bodyMargin = new MarginContainer();
        _bodyWell.AddChild(_bodyMargin);

        var body = new VBoxContainer();
        body.AddThemeConstantOverride("separation", 7);
        _bodyMargin.AddChild(body);

        // Toolbar row 1: Pause/Resume (CTA) + Voting Mode toggle
        var row1 = new HBoxContainer();
        row1.AddThemeConstantOverride("separation", 6);
        body.AddChild(row1);

        _pauseBtn = new Button { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _pauseBtn.Pressed += () =>
        {
            AiTeammateMod.Preferences.Paused = !AiTeammateMod.Preferences.Paused;
            AiTeammateMod.SavePreferences();
            ApplyTheme(force: true);
        };
        row1.AddChild(_pauseBtn);

        _voteBtn = new Button { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _voteBtn.Pressed += () =>
        {
            AiTeammateMod.Preferences.CycleVotingMode();
            AiTeammateMod.SavePreferences();
            ApplyTheme(force: true);
        };
        row1.AddChild(_voteBtn);

        // Toolbar row 2: Speed + Combat Cooperation Mode
        var row2 = new HBoxContainer();
        row2.AddThemeConstantOverride("separation", 6);
        body.AddChild(row2);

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

        // Alert banner
        _alertPanel = new PanelContainer { Visible = false };
        _alertLabel = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _alertLabel.AddThemeFontSizeOverride("font_size", 11);
        _alertPanel.AddChild(_alertLabel);
        body.AddChild(_alertPanel);

        // Teammates section
        _sectionHeading = new Label();
        _sectionHeading.AddThemeFontSizeOverride("font_size", 11);
        body.AddChild(_sectionHeading);

        _botsBox = new VBoxContainer();
        _botsBox.AddThemeConstantOverride("separation", 4);
        body.AddChild(_botsBox);

        _footerLabel = new Label { HorizontalAlignment = HorizontalAlignment.Center };
        _footerLabel.AddThemeFontSizeOverride("font_size", 10);
        body.AddChild(_footerLabel);

        TeammatePreferences prefs = AiTeammateMod.Preferences;
        float x = prefs.HudX >= 0f ? prefs.HudX : ViewportMargin;
        float y = prefs.HudY >= 0f ? prefs.HudY : 108f;
        _panel.Position = new Vector2(x, y);

        _layer.AddChild(_panel);
        root.AddChild(_layer);

        ApplyTheme(force: true);
        ApplyCollapse();
        UpdateOpacity();
    }

    public void SetVisible(bool visible)
    {
        if (_layer != null && GodotObject.IsInstanceValid(_layer))
        {
            _layer.Visible = visible;
        }
    }

    public void ToggleCollapse()
    {
        AiTeammateMod.Preferences.HudCollapsed = !AiTeammateMod.Preferences.HudCollapsed;
        AiTeammateMod.SavePreferences();
        ApplyCollapse();
        ApplyTheme(force: true);
    }

    public void Refresh(IReadOnlyList<BotStatusSnapshot> bots, string? warningBanner)
    {
        if (_panel == null || !GodotObject.IsInstanceValid(_panel) || _botsBox == null)
        {
            return;
        }

        string lang = AiTeammateMod.GameLanguage;
        if (!string.Equals(lang, _appliedLang, StringComparison.Ordinal))
        {
            ApplyTheme(force: true);
        }

        bool zh = AiTeammateMod.IsChineseLocale;
        TeammatePreferences prefs = AiTeammateMod.Preferences;

        if (_titleLabel != null)
        {
            _titleLabel.Text = zh ? "AI 队友" : "AI Teammates";
        }
        if (_badgeLabel != null)
        {
            _badgeLabel.Text = prefs.Paused
                ? (zh ? "暂停" : "PAUSED")
                : $"{bots.Count} · {AiTeammateMod.ActiveModelName.Replace(".snm", "", StringComparison.OrdinalIgnoreCase)}";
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
        if (_sectionHeading != null)
        {
            _sectionHeading.Text = zh ? "队友实时状态" : "TEAMMATE STATUS";
        }
        if (_footerLabel != null)
        {
            _footerLabel.Text = zh
                ? "F6 暂停/继续 · F11 折叠 · 双击标题栏复位"
                : "F6 Pause/Resume · F11 Collapse · Double-click header reset";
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
            HudTheme.ApplyActionRowStyle(rowPanel, isTop: i == 0 && b.Hp > 0, isHovered: false, SpireStyle);

            var rowBox = new HBoxContainer();
            rowBox.AddThemeConstantOverride("separation", 6);
            rowPanel.AddChild(rowBox);

            var nameLbl = new Label
            {
                Text = b.Name,
                VerticalAlignment = VerticalAlignment.Center,
            };
            nameLbl.AddThemeFontSizeOverride("font_size", 12);
            nameLbl.AddThemeColorOverride("font_color", HudTheme.GetActionNameColor(SpireStyle, i == 0));
            HudTheme.ApplyLabelEmphasis(nameLbl, SpireStyle, lang, bold: true, outlineSize: 2);
            rowBox.AddChild(nameLbl);

            float hpRatio = b.MaxHp > 0 ? (float)b.Hp / b.MaxHp : 0f;
            var hpLbl = new Label
            {
                Text = $"{b.Hp}/{b.MaxHp}",
                VerticalAlignment = VerticalAlignment.Center,
            };
            hpLbl.AddThemeFontSizeOverride("font_size", 11);
            hpLbl.AddThemeColorOverride("font_color", HudTheme.GetWinRateColor(hpRatio, lang, SpireStyle));
            HudTheme.ApplyLabelEmphasis(hpLbl, SpireStyle, lang, bold: true, outlineSize: 1);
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
            statusLbl.AddThemeColorOverride("font_color", HudTheme.GetActionProbColor(SpireStyle, i == 0));
            HudTheme.ApplyLabelEmphasis(statusLbl, SpireStyle, lang, bold: false, outlineSize: 1);
            rowBox.AddChild(statusLbl);

            _botsBox.AddChild(rowPanel);
        }
    }

    private void ApplyTheme(bool force)
    {
        if (_panel == null || !GodotObject.IsInstanceValid(_panel))
        {
            return;
        }
        string lang = AiTeammateMod.GameLanguage;
        if (!force && string.Equals(lang, _appliedLang, StringComparison.Ordinal))
        {
            return;
        }
        _appliedLang = lang;

        TeammatePreferences prefs = AiTeammateMod.Preferences;
        AiModMode visualMode = prefs.Paused ? AiModMode.Off : AiModMode.AutoFullRun;
        Color accent = HudTheme.GetModeAccent(visualMode, SpireStyle);

        _panel.Theme = HudTheme.GetPanelTheme(SpireStyle, lang);
        _panel.AddThemeStyleboxOverride("panel", HudTheme.CreateMainPanelStyle(SpireStyle, accent, _dragging, prefs.HudCollapsed));

        if (_headerPanel != null)
        {
            _headerPanel.AddThemeStyleboxOverride("panel", HudTheme.CreateHeaderStyle(SpireStyle, _dragging, prefs.HudCollapsed));
        }
        if (_statusDot != null)
        {
            _statusDot.AddThemeStyleboxOverride("panel", HudTheme.CreateStatusDotStyle(SpireStyle, accent));
        }
        if (_gripLabel != null)
        {
            _gripLabel.AddThemeColorOverride("font_color", HudTheme.GetGripColor(SpireStyle));
        }
        if (_titleLabel != null)
        {
            _titleLabel.AddThemeColorOverride("font_color", HudTheme.GetHeaderTitleColor(SpireStyle));
            HudTheme.ApplyLabelEmphasis(_titleLabel, SpireStyle, lang, bold: true, outlineSize: 3, bannerTone: true);
        }
        if (_badgePanel != null && _badgeLabel != null)
        {
            _badgePanel.AddThemeStyleboxOverride("panel", HudTheme.CreatePillStyle(SpireStyle, accent));
            _badgeLabel.AddThemeColorOverride("font_color", HudTheme.GetHeaderTitleColor(SpireStyle));
            HudTheme.ApplyLabelEmphasis(_badgeLabel, SpireStyle, lang, bold: true, outlineSize: 2, bannerTone: true);
        }
        if (_opacityBtn != null)
        {
            HudTheme.ApplyHeaderButtonStyle(_opacityBtn, SpireStyle, fontSize: 10);
        }
        if (_collapseBtn != null)
        {
            HudTheme.ApplyCollapseButtonStyle(_collapseBtn, SpireStyle);
        }

        if (_bodyWell != null)
        {
            _bodyWell.AddThemeStyleboxOverride("panel", HudTheme.CreateBodyWellStyle(SpireStyle));
        }
        if (_bodyWellBg != null)
        {
            Texture2D? panelTex = HudTheme.GetRewardPanelTexture();
            _bodyWellBg.Texture = panelTex;
            _bodyWellBg.Visible = panelTex != null;
        }
        if (_bodyMargin != null)
        {
            (int l, int r, int t, int b) = HudTheme.GetBodyMargins(SpireStyle);
            _bodyMargin.AddThemeConstantOverride("margin_left", l);
            _bodyMargin.AddThemeConstantOverride("margin_right", r);
            _bodyMargin.AddThemeConstantOverride("margin_top", t);
            _bodyMargin.AddThemeConstantOverride("margin_bottom", b);
        }

        if (_pauseBtn != null)
        {
            if (prefs.Paused)
            {
                HudTheme.ApplyStepButtonStyle(_pauseBtn, SpireStyle);
            }
            else
            {
                HudTheme.ApplyToolbarButtonStyle(_pauseBtn, SpireStyle);
            }
        }
        if (_voteBtn != null)
        {
            HudTheme.ApplyToggleStyle(_voteBtn, prefs.VotingMode == TeammateVotingMode.FollowHuman, SpireStyle);
        }
        if (_speedBtn != null)
        {
            HudTheme.ApplyToolbarButtonStyle(_speedBtn, SpireStyle);
        }
        if (_coopBtn != null)
        {
            HudTheme.ApplyToolbarButtonStyle(_coopBtn, SpireStyle);
        }

        if (_alertPanel != null && _alertLabel != null)
        {
            _alertPanel.AddThemeStyleboxOverride("panel", HudTheme.CreateBannerStyle(SpireStyle, isError: false));
            _alertLabel.AddThemeColorOverride("font_color", HudTheme.GetBannerTextColor(SpireStyle, isError: false));
        }
        if (_sectionHeading != null)
        {
            _sectionHeading.AddThemeColorOverride("font_color", HudTheme.GetRecHeadingColor(SpireStyle));
            HudTheme.ApplyLabelEmphasis(_sectionHeading, SpireStyle, lang, bold: true, outlineSize: 2);
        }
        if (_footerLabel != null)
        {
            _footerLabel.AddThemeColorOverride("font_color", HudTheme.GetFooterColor(SpireStyle));
        }
    }

    private void ApplyCollapse()
    {
        bool collapsed = AiTeammateMod.Preferences.HudCollapsed;
        if (_bodyWell != null && GodotObject.IsInstanceValid(_bodyWell))
        {
            _bodyWell.Visible = !collapsed;
        }
        if (_panel != null && GodotObject.IsInstanceValid(_panel))
        {
            float w = collapsed ? CollapsedWidth : ExpandedWidth;
            _panel.CustomMinimumSize = new Vector2(w, 0);
            _panel.Size = new Vector2(w, 0);
        }
        if (_collapseBtn != null && GodotObject.IsInstanceValid(_collapseBtn))
        {
            _collapseBtn.Text = collapsed ? "+" : "−";
        }
    }

    private void UpdateOpacity()
    {
        if (_panel == null || !GodotObject.IsInstanceValid(_panel))
        {
            return;
        }
        float alpha = (_hovered || _dragging) ? 1.0f : AiTeammateMod.Preferences.IdleOpacity;
        _panel.Modulate = new Color(1f, 1f, 1f, alpha);
    }

    private void OnHeaderGuiInput(InputEvent ev)
    {
        if (_panel == null || !GodotObject.IsInstanceValid(_panel))
        {
            return;
        }
        if (ev is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
        {
            if (mb.Pressed && mb.DoubleClick)
            {
                _dragging = false;
                _panel.Position = new Vector2(ViewportMargin, 108f);
                AiTeammateMod.Preferences.HudX = _panel.Position.X;
                AiTeammateMod.Preferences.HudY = _panel.Position.Y;
                AiTeammateMod.SavePreferences();
                ApplyTheme(force: true);
                return;
            }
            if (mb.Pressed)
            {
                _dragging = true;
                _dragOffset = _panel.GetGlobalMousePosition() - _panel.Position;
                ApplyTheme(force: true);
                UpdateOpacity();
            }
            else if (_dragging)
            {
                _dragging = false;
                AiTeammateMod.Preferences.HudX = _panel.Position.X;
                AiTeammateMod.Preferences.HudY = _panel.Position.Y;
                AiTeammateMod.SavePreferences();
                ApplyTheme(force: true);
                UpdateOpacity();
            }
        }
        else if (ev is InputEventMouseMotion && _dragging)
        {
            Vector2 next = _panel.GetGlobalMousePosition() - _dragOffset;
            Vector2 vp = _panel.GetViewportRect().Size;
            next.X = Math.Clamp(next.X, ViewportMargin, Math.Max(ViewportMargin, vp.X - _panel.Size.X - ViewportMargin));
            next.Y = Math.Clamp(next.Y, ViewportMargin, Math.Max(ViewportMargin, vp.Y - _panel.Size.Y - ViewportMargin));
            _panel.Position = next;
        }
    }
}
