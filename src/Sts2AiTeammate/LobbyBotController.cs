using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Lobby;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using Sts2Rl.Inference;
using Sts2Rl.SpireObs.Ui;

namespace Sts2AiTeammate;

/// <summary>
/// Integrates AI teammate management into:
///   1. NCharacterSelectScreen (Multiplayer Host StartRunLobby): adds an interactive in-lobby panel
///      to add/remove 1-3 AI teammates, choose their characters, and configure voting/pacing defaults.
///   2. NMultiplayerLoadGameScreen (Multiplayer Host LoadRunLobby): automatically reconnects and
///      readies any AI teammates stored in the multiplayer save file so Save &amp; Load is seamless.
/// </summary>
public static class LobbyBotController
{
    private static bool _installed;
    private static NCharacterSelectScreen? _activeScreen;
    private static StartRunLobby? _activeStartLobby;
    private static NetHostGameService? _lobbyHost;
    private static int _maxPlayers = 4;
    private static PanelContainer? _lobbyPanel;
    private static VBoxContainer? _botListBox;
    private static Button? _addButton;
    private static Label? _headerStatusLabel;
    private static Button? _voteToggleButton;
    private static Button? _speedToggleButton;
    private static readonly Dictionary<ulong, CharacterModel> BotCharacters = new();
    private static readonly Random Rng = new();

    public static void Install(Harmony harmony)
    {
        if (_installed)
        {
            return;
        }
        _installed = true;

        var startHostMethod = AccessTools.Method(typeof(NCharacterSelectScreen), nameof(NCharacterSelectScreen.InitializeMultiplayerAsHost));
        if (startHostMethod != null)
        {
            harmony.Patch(startHostMethod, postfix: new HarmonyMethod(typeof(LobbyBotController), nameof(OnCharSelectMultiplayerHostPostfix)));
        }

        var charClosedMethod = AccessTools.Method(typeof(NCharacterSelectScreen), nameof(NCharacterSelectScreen.OnSubmenuClosed));
        if (charClosedMethod != null)
        {
            harmony.Patch(charClosedMethod, postfix: new HarmonyMethod(typeof(LobbyBotController), nameof(OnCharSelectClosedPostfix)));
        }

        var playerConnMethod = AccessTools.Method(typeof(NCharacterSelectScreen), nameof(NCharacterSelectScreen.PlayerConnected));
        if (playerConnMethod != null)
        {
            harmony.Patch(playerConnMethod, postfix: new HarmonyMethod(typeof(LobbyBotController), nameof(OnLobbyMembershipChangedPostfix)));
        }

        var playerDiscMethod = AccessTools.Method(typeof(NCharacterSelectScreen), nameof(NCharacterSelectScreen.RemotePlayerDisconnected));
        if (playerDiscMethod != null)
        {
            harmony.Patch(playerDiscMethod, postfix: new HarmonyMethod(typeof(LobbyBotController), nameof(OnLobbyMembershipChangedPostfix)));
        }

        var loadHostMethod = AccessTools.Method(typeof(NMultiplayerLoadGameScreen), nameof(NMultiplayerLoadGameScreen.InitializeAsHost));
        if (loadHostMethod != null)
        {
            harmony.Patch(loadHostMethod, postfix: new HarmonyMethod(typeof(LobbyBotController), nameof(OnLoadGameHostPostfix)));
        }

        GD.Print("[Sts2AiTeammate] LobbyBotController Harmony patches installed.");
    }

    private static void OnCharSelectMultiplayerHostPostfix(NCharacterSelectScreen __instance, INetGameService gameService, int maxPlayers)
    {
        if (gameService is not NetHostGameService host)
        {
            return;
        }
        _activeScreen = __instance;
        _activeStartLobby = __instance._lobby;
        _lobbyHost = host;
        _maxPlayers = Math.Clamp(maxPlayers, 2, 4);
        VirtualNetBridge.BindHost(host);
        BotCharacters.Clear();
        VirtualNetBridge.ClearBots();

        Callable.From(() => AttachLobbyUi(__instance)).CallDeferred();
    }

    private static void OnCharSelectClosedPostfix(NCharacterSelectScreen __instance)
    {
        if (_lobbyPanel != null && GodotObject.IsInstanceValid(_lobbyPanel))
        {
            _lobbyPanel.QueueFree();
        }
        _lobbyPanel = null;
        _botListBox = null;
        _addButton = null;
        _headerStatusLabel = null;
        _voteToggleButton = null;
        _speedToggleButton = null;

        bool startingRun = _activeStartLobby?.IsAboutToBeginGame() == true;
        _activeScreen = null;
        _activeStartLobby = null;
        if (!startingRun)
        {
            BotCharacters.Clear();
            VirtualNetBridge.ClearBots();
        }
    }

    private static void OnLobbyMembershipChangedPostfix()
    {
        RefreshLobbyUi();
    }

    private static void OnLoadGameHostPostfix(NMultiplayerLoadGameScreen __instance, INetGameService gameService, SerializableRun run)
    {
        if (gameService is not NetHostGameService host)
        {
            return;
        }
        VirtualNetBridge.BindHost(host);
        VirtualNetBridge.ClearBots();
        BotCharacters.Clear();

        var savedBots = new List<SerializablePlayer>(3);
        foreach (SerializablePlayer sp in run.Players)
        {
            if (AiBotIds.IsBotId(sp.NetId))
            {
                savedBots.Add(sp);
            }
        }
        if (savedBots.Count == 0)
        {
            return;
        }

        LoadRunLobby? loadLobby = __instance._runLobby;
        Callable.From(() =>
        {
            bool zh = AiTeammateMod.IsChineseLocale;
            foreach (SerializablePlayer sp in savedBots)
            {
                try
                {
                    string display = ResolveBotDisplayName(sp.NetId, sp.CharacterId?.Entry, zh);
                    VirtualNetBridge.ConnectBot(host, sp.NetId, display);
                    if (loadLobby != null)
                    {
                        AdmitBotToLoadLobby(loadLobby, host, sp.NetId);
                    }
                    else
                    {
                        VirtualNetBridge.SendFromBot(host, sp.NetId, new ClientLoadJoinRequestMessage());
                    }
                    VirtualNetBridge.SendFromBot(host, sp.NetId, new LobbyPlayerSetReadyMessage { ready = true });
                    GD.Print($"[Sts2AiTeammate] Auto-rejoined saved AI teammate {display} ({sp.NetId}).");
                }
                catch (Exception ex)
                {
                    GD.PrintErr($"[Sts2AiTeammate] Failed to rejoin saved AI bot {sp.NetId}: {ex.Message}");
                }
            }
        }).CallDeferred();
    }

    private static void AttachLobbyUi(NCharacterSelectScreen screen)
    {
        if (!GodotObject.IsInstanceValid(screen))
        {
            return;
        }
        if (_lobbyPanel != null && GodotObject.IsInstanceValid(_lobbyPanel))
        {
            _lobbyPanel.QueueFree();
        }

        const HudStyle style = HudStyle.Spire;
        string lang = AiTeammateMod.GameLanguage;
        bool zh = AiTeammateMod.IsChineseLocale;
        Color accent = HudTheme.GetModeAccent(AiModMode.AutoFullRun, style);

        var panel = new PanelContainer
        {
            Name = "Sts2AiTeammateLobbyPanel",
            ZIndex = 90,
            CustomMinimumSize = new Vector2(342f, 0f),
            MouseFilter = Control.MouseFilterEnum.Stop,
            Theme = HudTheme.GetPanelTheme(style, lang),
        };
        panel.SetAnchorsPreset(Control.LayoutPreset.TopRight);
        panel.OffsetLeft = -360f;
        panel.OffsetRight = -18f;
        panel.OffsetTop = 18f;
        panel.OffsetBottom = 340f;
        panel.AddThemeStyleboxOverride("panel", HudTheme.CreateMainPanelStyle(style, accent, isDragging: false, isCollapsed: false));

        var outer = new VBoxContainer();
        outer.AddThemeConstantOverride("separation", 0);
        panel.AddChild(outer);

        var header = new PanelContainer
        {
            CustomMinimumSize = new Vector2(0f, HudTheme.GetRibbonBannerMetrics(isCollapsed: false).MinHeight),
        };
        header.AddThemeStyleboxOverride("panel", HudTheme.CreateHeaderStyle(style, isDragging: false, isCollapsed: false));
        outer.AddChild(header);

        var headerRow = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        var title = new Label
        {
            Text = zh ? "AI 队友大厅" : "AI Teammates",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        title.AddThemeFontSizeOverride("font_size", 15);
        title.AddThemeColorOverride("font_color", HudTheme.GetHeaderTitleColor(style));
        HudTheme.ApplyLabelEmphasis(title, style, lang, bold: true, outlineSize: 3, bannerTone: true);
        headerRow.AddChild(title);
        headerRow.SortChildren += () => HudTheme.ApplyRibbonHeaderLayout(header, new Control[] { title }, style, isCollapsed: false);
        header.AddChild(headerRow);

        var bodyWell = new PanelContainer { ClipContents = true };
        bodyWell.AddThemeStyleboxOverride("panel", HudTheme.CreateBodyWellStyle(style));
        outer.AddChild(bodyWell);

        Texture2D? panelTex = HudTheme.GetRewardPanelTexture();
        if (panelTex != null)
        {
            var bg = new TextureRect
            {
                Texture = panelTex,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.Scale,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                Modulate = new Color(0.22f, 0.20f, 0.18f, 0.94f),
            };
            bg.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            bodyWell.AddChild(bg);
        }

        var margin = new MarginContainer();
        (int ml, int mr, int mt, int mb) = HudTheme.GetBodyMargins(style);
        margin.AddThemeConstantOverride("margin_left", ml);
        margin.AddThemeConstantOverride("margin_right", mr);
        margin.AddThemeConstantOverride("margin_top", mt);
        margin.AddThemeConstantOverride("margin_bottom", mb);
        bodyWell.AddChild(margin);

        var root = new VBoxContainer();
        root.AddThemeConstantOverride("separation", 8);
        margin.AddChild(root);

        _headerStatusLabel = new Label { Text = "" };
        _headerStatusLabel.AddThemeFontSizeOverride("font_size", 12);
        _headerStatusLabel.AddThemeColorOverride("font_color", HudTheme.GetTextSecondary(style));
        HudTheme.ApplyLabelEmphasis(_headerStatusLabel, style, lang, bold: false, outlineSize: 1);
        root.AddChild(_headerStatusLabel);

        _addButton = new Button
        {
            Text = zh ? "+ 添加 AI 队友" : "+ Add AI Teammate",
            CustomMinimumSize = new Vector2(0, 32),
            TooltipText = zh ? "向当前多人房间加入一名 SpireNet AI 队友（最多 4 人同队）" : "Add a SpireNet AI teammate to the lobby (up to 4 players total)",
        };
        HudTheme.ApplyStepButtonStyle(_addButton, style);
        _addButton.Pressed += OnAddBotPressed;
        root.AddChild(_addButton);

        _botListBox = new VBoxContainer();
        _botListBox.AddThemeConstantOverride("separation", 5);
        root.AddChild(_botListBox);

        var controlsRow = new HBoxContainer();
        controlsRow.AddThemeConstantOverride("separation", 6);
        root.AddChild(controlsRow);

        _voteToggleButton = new Button
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 28),
            TooltipText = zh ? "切换地图选路与共享事件投票策略：跟票（随你选）或 AI 自主投票" : "Toggle map & shared event voting: Follow your vote or let AI vote independently",
        };
        _voteToggleButton.Pressed += () =>
        {
            AiTeammateMod.Preferences.CycleVotingMode();
            AiTeammateMod.SavePreferences();
            RefreshLobbyUi();
        };
        controlsRow.AddChild(_voteToggleButton);

        _speedToggleButton = new Button
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 28),
            TooltipText = zh ? "AI 出牌间隔（0.10s–2.50s）：左键变慢，右键变快" : "AI action delay (0.10s–2.50s): Left-click slower, Right-click faster",
        };
        HudTheme.ApplyToolbarButtonStyle(_speedToggleButton, style);
        _speedToggleButton.Pressed += () =>
        {
            AiTeammateMod.Preferences.StepSpeed(1);
            AiTeammateMod.SavePreferences();
            RefreshLobbyUi();
        };
        _speedToggleButton.GuiInput += ev =>
        {
            if (ev is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Right)
            {
                AiTeammateMod.Preferences.StepSpeed(-1);
                AiTeammateMod.SavePreferences();
                RefreshLobbyUi();
            }
        };
        controlsRow.AddChild(_speedToggleButton);

        screen.AddChild(panel);
        _lobbyPanel = panel;
        RefreshLobbyUi();
    }

    private static void OnAddBotPressed()
    {
        StartRunLobby? lobby = _activeStartLobby;
        NetHostGameService? host = _lobbyHost;
        if (lobby == null || host == null)
        {
            return;
        }
        if (lobby.Players.Count >= _maxPlayers)
        {
            return;
        }

        ulong botId = AllocateFreeBotId(lobby);
        if (botId == 0)
        {
            return;
        }

        List<CharacterModel> characters = GetSupportedCharacters();
        if (characters.Count == 0)
        {
            return;
        }

        // Pick a character not yet used in the lobby if possible, else random.
        var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (StartRunLobbyPlayer p in lobby.Players)
        {
            if (p.character != null)
            {
                usedIds.Add(p.character.Id.Entry);
            }
        }
        List<CharacterModel> unused = characters.Where(c => !usedIds.Contains(c.Id.Entry)).ToList();
        CharacterModel chosen = unused.Count > 0
            ? unused[Rng.Next(unused.Count)]
            : characters[Rng.Next(characters.Count)];

        bool zh = AiTeammateMod.IsChineseLocale;
        string displayName = ResolveBotDisplayName(botId, chosen.Id.Entry, zh);

        try
        {
            VirtualNetBridge.ConnectBot(host, botId, displayName);

            int maxStdAsc = Math.Max(10, SaveManager.Instance.Progress.MaxMultiplayerAscension);
            int maxBlitzAsc = Math.Max(10, SaveManager.Instance.Progress.MaxBlitzAscension);

            // Admit the in-process bot directly into StartRunLobby with its chosen character & ready state
            // set BEFORE PlayerConnected fires so NRemoteLobbyPlayer initializes at its true VBoxContainer
            // position (never triggering SetCharacter shake at (0,0) before layout!).
            if (!AdmitBotToStartLobby(lobby, host, botId, chosen, maxStdAsc, maxBlitzAsc))
            {
                VirtualNetBridge.DisconnectBot(host, botId);
                return;
            }

            BotCharacters[botId] = chosen;
            GD.Print($"[Sts2AiTeammate] Added {displayName} ({chosen.Id.Entry}) to lobby.");
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[Sts2AiTeammate] Failed to add AI bot {botId}: {ex.Message}");
        }

        RefreshLobbyUi();
    }

    private static void SetBotCharacter(ulong botId, CharacterModel next)
    {
        NetHostGameService? host = _lobbyHost;
        if (host == null)
        {
            return;
        }
        BotCharacters[botId] = next;

        bool zh = AiTeammateMod.IsChineseLocale;
        string displayName = ResolveBotDisplayName(botId, next.Id.Entry, zh);
        VirtualNetBridge.SetDisplayName(botId, displayName);

        try
        {
            VirtualNetBridge.SendFromBot(host, botId, new LobbyPlayerChangedCharacterMessage
            {
                character = next,
                isRotatingDread = false,
            });
            VirtualNetBridge.SendFromBot(host, botId, new LobbyPlayerSetReadyMessage
            {
                ready = true,
            });
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[Sts2AiTeammate] Character switch failed for bot {botId}: {ex.Message}");
        }
        RefreshLobbyUi();
    }

    private static void RemoveBot(ulong botId)
    {
        NetHostGameService? host = _lobbyHost;
        if (host == null)
        {
            return;
        }
        try
        {
            VirtualNetBridge.DisconnectBot(host, botId);
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[Sts2AiTeammate] Failed to remove AI bot {botId}: {ex.Message}");
        }
        BotCharacters.Remove(botId);
        RefreshLobbyUi();
    }

    private static void RefreshLobbyUi()
    {
        if (_lobbyPanel == null || !GodotObject.IsInstanceValid(_lobbyPanel) || _botListBox == null)
        {
            return;
        }
        StartRunLobby? lobby = _activeStartLobby;
        bool zh = AiTeammateMod.IsChineseLocale;

        int total = lobby?.Players.Count ?? 1;
        int bots = lobby?.Players.Count(p => AiBotIds.IsBotId(p.id)) ?? 0;

        if (_headerStatusLabel != null)
        {
            string modelNote = AiTeammateMod.IsModelReady
                ? (zh ? $"模型已就绪 ({AiTeammateMod.ActiveModelName})" : $"Model ready ({AiTeammateMod.ActiveModelName})")
                : (zh ? "正在加载 COOP.snm..." : "Loading COOP.snm...");
            _headerStatusLabel.Text = zh
                ? $"队伍 {total}/{_maxPlayers}（AI 队友 {bots}） · {modelNote}"
                : $"Party {total}/{_maxPlayers} (AI: {bots}) · {modelNote}";
        }

        if (_addButton != null)
        {
            _addButton.Disabled = lobby == null || total >= _maxPlayers;
        }

        if (_voteToggleButton != null)
        {
            bool follow = AiTeammateMod.Preferences.VotingMode == TeammateVotingMode.FollowHuman;
            _voteToggleButton.Text = zh
                ? (follow ? "投票: 跟票" : "投票: AI 自主")
                : (follow ? "Vote: Follow" : "Vote: AI Auto");
            HudTheme.ApplyToggleStyle(_voteToggleButton, follow, HudStyle.Spire);
        }

        if (_speedToggleButton != null)
        {
            float sec = AiTeammateMod.Preferences.ActionDelaySeconds;
            _speedToggleButton.Text = zh ? $"出牌: {sec:0.00}s" : $"Pace: {sec:0.00}s";
        }

        foreach (Node child in _botListBox.GetChildren())
        {
            child.QueueFree();
        }

        if (lobby == null)
        {
            return;
        }

        string lang = AiTeammateMod.GameLanguage;
        List<CharacterModel> allChars = GetSupportedCharacters();
        foreach (StartRunLobbyPlayer p in lobby.Players)
        {
            if (!AiBotIds.IsBotId(p.id))
            {
                continue;
            }
            ulong botId = p.id;
            string charEntry = p.character?.Id.Entry ?? "IRONCLAD";

            var rowPanel = new PanelContainer();
            // Uniform teal gloss for every AI teammate row (no #1 gold highlight mismatch).
            HudTheme.ApplyActionRowStyle(rowPanel, isTop: false, isHovered: false, HudStyle.Spire);

            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 6);
            rowPanel.AddChild(row);

            int slot = AiBotIds.SlotNumber(botId);
            string customName = AiTeammateMod.Preferences.GetCustomBotName(slot) ?? string.Empty;
            var nameInput = new LineEdit
            {
                Text = customName,
                PlaceholderText = AiBotIds.FormatName(botId, null, zh),
                MaxLength = 24,
                CustomMinimumSize = new Vector2(106, 26),
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                TooltipText = zh ? "自定义该 AI 队友的名称（回车或移出保存，留空恢复默认）" : "Custom name for this AI teammate (Enter/blur to save; blank for default)",
            };
            nameInput.AddThemeFontSizeOverride("font_size", 11);
            nameInput.AddThemeStyleboxOverride("normal", HudTheme.CreateInfoStyle(HudStyle.Spire, radius: 4, padX: 6, padY: 2));
            nameInput.AddThemeStyleboxOverride("focus", HudTheme.CreateCardStyle(HudStyle.Spire,
                bg: new Color(0.14f, 0.13f, 0.11f, 0.96f),
                border: HudTheme.GetGoldAccent(HudStyle.Spire),
                radius: 4, padX: 6, padY: 2));
            nameInput.AddThemeColorOverride("font_color", HudTheme.GetTextPrimary(HudStyle.Spire));
            nameInput.AddThemeColorOverride("font_placeholder_color", HudTheme.GetTextMuted(HudStyle.Spire));
            nameInput.TextSubmitted += txt => ApplyCustomBotName(botId, slot, charEntry, txt);
            nameInput.FocusExited += () => ApplyCustomBotName(botId, slot, charEntry, nameInput.Text);
            row.AddChild(nameInput);

            var charDropdown = new OptionButton
            {
                CustomMinimumSize = new Vector2(102, 26),
                TooltipText = zh ? "选择该 AI 队友使用的角色" : "Choose this AI teammate's character",
            };
            int selectedIdx = 0;
            for (int c = 0; c < allChars.Count; c++)
            {
                CharacterModel cm = allChars[c];
                charDropdown.AddItem(ShortCharacterLabel(cm.Id.Entry, zh), c);
                if (string.Equals(cm.Id.Entry, charEntry, StringComparison.OrdinalIgnoreCase))
                {
                    selectedIdx = c;
                }
            }
            if (allChars.Count > 0)
            {
                charDropdown.Select(selectedIdx);
            }
            HudTheme.ApplyOptionButtonStyle(charDropdown, HudStyle.Spire, fontSize: 11);
            charDropdown.ItemSelected += idx =>
            {
                int i = (int)idx;
                if (i >= 0 && i < allChars.Count)
                {
                    SetBotCharacter(botId, allChars[i]);
                }
            };
            row.AddChild(charDropdown);

            var rmBtn = new Button
            {
                Text = "×",
                CustomMinimumSize = new Vector2(28, 26),
                TooltipText = zh ? "从房间移除该 AI 队友" : "Remove this AI teammate from the lobby",
            };
            HudTheme.ApplyHeaderButtonStyle(rmBtn, HudStyle.Spire, fontSize: 12);
            rmBtn.Pressed += () => RemoveBot(botId);
            row.AddChild(rmBtn);

            _botListBox.AddChild(rowPanel);
        }
    }

    private static bool AdmitBotToStartLobby(
        StartRunLobby lobby,
        NetHostGameService host,
        ulong botId,
        CharacterModel chosenCharacter,
        int maxStdAsc,
        int maxBlitzAsc)
    {
        var unlocks = SaveManager.Instance.GenerateUnlockStateFromProgress().ToSerializable();
        StartRunLobbyPlayer? added = lobby.TryAddPlayerInFirstAvailableSlot(
            unlocks,
            maxStdAsc,
            maxBlitzAsc,
            host.LocalVersion.IsModded(),
            botId);
        if (!added.HasValue)
        {
            GD.PrintErr($"[Sts2AiTeammate] StartRunLobby had no available slot for bot {botId}.");
            return false;
        }

        // Apply chosen character and ready state BEFORE notifying UI so NRemoteLobbyPlayer initializes
        // cleanly at its true VBoxContainer slot without pre-layout SetCharacter shake pinning it to (0,0).
        StartRunLobbyPlayer lobbyPlayer = added.Value;
        lobbyPlayer.character = chosenCharacter;
        lobbyPlayer.isReady = true;
        int idx = lobby.Players.FindIndex(p => p.id == botId);
        if (idx >= 0)
        {
            lobby.Players[idx] = lobbyPlayer;
        }

        lobby.UpdateMaxSharedAscension(sync: true);
        host.SetPeerReadyForBroadcasting(botId);

        var joinedMsg = new PlayerJoinedMessage { lobbyPlayer = lobbyPlayer };
        foreach (StartRunLobbyPlayer other in lobby.Players)
        {
            if (other.id != host.NetId && other.id != botId && !AiBotIds.IsBotId(other.id))
            {
                host.SendMessage(joinedMsg, other.id);
            }
        }

        lobby.RemoveConnectingPlayer(botId);
        lobby.LobbyListener?.PlayerConnected(lobbyPlayer);
        if (AccessTools.Field(typeof(StartRunLobby), nameof(StartRunLobby.PlayerConnected))?.GetValue(lobby)
            is Action<StartRunLobbyPlayer> connectedEvent)
        {
            connectedEvent.Invoke(lobbyPlayer);
        }
        return true;
    }

    private static void AdmitBotToLoadLobby(
        LoadRunLobby loadLobby,
        NetHostGameService host,
        ulong botId)
    {
        if (loadLobby.Players.Any(p => p.id == botId))
        {
            loadLobby.RemoveConnectingPlayer(botId);
            return;
        }

        var lobbyPlayer = new LoadRunLobbyPlayer
        {
            id = botId,
            isReady = false,
            isModded = host.LocalVersion.IsModded(),
        };
        loadLobby.Players.Add(lobbyPlayer);
        loadLobby.LobbyListener?.PlayerConnected(lobbyPlayer);
        host.SetPeerReadyForBroadcasting(botId);

        var reconnectedMsg = new PlayerReconnectedMessage { player = lobbyPlayer };
        foreach (LoadRunLobbyPlayer other in loadLobby.Players)
        {
            if (other.id != host.NetId && other.id != botId && !AiBotIds.IsBotId(other.id))
            {
                host.SendMessage(reconnectedMsg, other.id);
            }
        }

        loadLobby.RemoveConnectingPlayer(botId);
    }

    private static ulong AllocateFreeBotId(StartRunLobby lobby)
    {
        for (int slot = 1; slot <= AiBotIds.MaxBots; slot++)
        {
            ulong candidate = AiBotIds.ForSlot(slot);
            if (!lobby.Players.Any(p => p.id == candidate))
            {
                return candidate;
            }
        }
        return 0;
    }

    private static List<CharacterModel> GetSupportedCharacters()
    {
        var list = new List<CharacterModel>(6);
        foreach (CharacterModel cm in ModelDb.AllCharacters)
        {
            if (cm != null && cm.Id != null)
            {
                list.Add(cm);
            }
        }
        return list;
    }

    public static string ResolveBotDisplayName(ulong botId, string? characterEntry, bool zh)
    {
        int slot = AiBotIds.SlotNumber(botId);
        string? custom = slot >= 1 ? AiTeammateMod.Preferences.GetCustomBotName(slot) : null;
        if (!string.IsNullOrWhiteSpace(custom))
        {
            return custom;
        }
        return AiBotIds.FormatName(botId, ShortCharacterLabel(characterEntry, zh), zh);
    }

    private static void ApplyCustomBotName(ulong botId, int slot, string charEntry, string rawText)
    {
        AiTeammateMod.Preferences.SetCustomBotName(slot, rawText);
        AiTeammateMod.SavePreferences();

        bool zh = AiTeammateMod.IsChineseLocale;
        string effective = ResolveBotDisplayName(botId, charEntry, zh);
        VirtualNetBridge.SetDisplayName(botId, effective);

        // Immediately update the live lobby nameplate label without triggering character-switch shake.
        if (_activeScreen != null && GodotObject.IsInstanceValid(_activeScreen) && _activeScreen._remotePlayerContainer != null)
        {
            var nodes = _activeScreen._remotePlayerContainer._nodes;
            for (int i = 0; i < nodes.Count; i++)
            {
                var node = nodes[i];
                if (node != null && GodotObject.IsInstanceValid(node) && node._playerId == botId && node._nameplateLabel != null)
                {
                    node._nameplateLabel.SetTextAutoSize(effective);
                    break;
                }
            }
        }
    }

    public static string ShortCharacterLabel(string? entry, bool zh)
    {
        if (string.IsNullOrWhiteSpace(entry))
        {
            return zh ? "随机" : "Random";
        }
        return entry.ToUpperInvariant() switch
        {
            "IRONCLAD" => zh ? "铁甲战士" : "Ironclad",
            "SILENT" => zh ? "静默猎手" : "Silent",
            "DEFECT" => zh ? "故障机器人" : "Defect",
            "REGENT" => zh ? "储君" : "Regent",
            "NECROBINDER" => zh ? "亡灵契约师" : "Necrobinder",
            "FOOL" => zh ? "弄臣" : "Fool",
            _ => entry,
        };
    }
}
