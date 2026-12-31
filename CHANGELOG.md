# Changelog

## [0.2.1] - 2026-12-31

### 面向玩家 / Player-Facing

**中文**
- **修复 AI 队友结束回合的回合号问题**：当 AI 队友的个人回合号与全局回合号不一致时，现在会使用正确的个人回合号来结束回合和刷新推荐，避免卡在回合里或推荐没更新。
- **更新创意工坊介绍与角色译名**：重写全部 10 国语言的创意工坊描述，读起来更自然、更贴近玩家视角；修正中文字体中的角色译名（储君 / 亡灵契约师），并更新多人胜率参考数据（400 局总胜率 85.2%，均层 44.73）。

**English**
- **Fixed AI teammate turn-number handling**: AI teammates now use their own `TurnNumber` instead of the global round number when ending turns and refreshing combat recommendations, preventing stuck turns or stale recommendations when the two differ.
- **Updated Steam Workshop descriptions & character names**: Rewrote all 10 Workshop descriptions in a more natural, player-friendly tone, fixed Chinese character names (储君 / 亡灵契约师), and updated co-op win-rate stats (400 runs, 85.2% overall, avg floor 44.73).

### 开发者变更 / Developer Changes
- `RemoteSeatDriver.cs`: `BuildCombatRecommendKey` 与两处 `EndPlayerTurnAction` 改为优先使用 `bot.PlayerCombatState?.TurnNumber`，缺省时回退 `cs.RoundNumber`。
- `AGENTS.md`: 新增创意工坊文案规范（面向玩家、减少 AI 味、使用官方角色译名）。

## [0.2.0] - 2026-12-29

### 面向玩家 / Player-Facing

**中文**
- **同步遵守卡牌/遗物黑名单**：AI 队友现在自动与主 Mod（`Sts2AiAutoPlay >= 0.4.0`）共享同一份卡牌与遗物黑名单配置及生效范围（仅永久获取 / 含战斗临时选牌）；在主 Mod 设置窗口修改后，AI 队友在下一帧即可生效。
- **联机宝箱避让优先保护**：在多人宝箱遗物投票中，避让真人队友已选遗物的优先级高于软黑名单，确保 AI 队友不会为了避开黑名单遗物而与真人抢夺遗物。
- 补充创意工坊 10 国语言标签并更新实机介绍视频链接。

**English**
- **Synced Card & Relic Blacklist**: AI teammates now share the same card/relic acquisition blacklist and scope ("Permanent only" / "Include combat picks") configured in `Sts2AiAutoPlay >= 0.4.0`, updating live on the next frame whenever you change settings.
- **Non-Stealing Priority on Co-op Chests**: In multiplayer treasure relic votes, avoiding human players' chosen relics takes priority over soft blacklist bans so AI teammates never contest a human ally's relic pick.
- Added all 10 Steam Workshop language tags and updated demo video links.

### 开发者变更 / Developer Changes
- 升级共享核心 `third_party/sts2-ai-core` 至 `5f4340a`（与 `sts2-ai` `v0.4.0` 对齐；含 `CoreApiVersion` `1.3` 黑名单契约及共享文档站视频与胜率更新），前置依赖提升为 `Sts2AiAutoPlay >= 0.4.0`。
- 创意工坊 `workshop.json` 补齐 10 个官方语言标签，同步更新全部 10 国语言工坊描述（`v0.2.0` / `v0.1.2`）与 `metadata.json`。

## [0.2.0-rc.1] - 2026-12-29 (Preview)

### 面向玩家 / Player-Facing

**中文**
- **同步遵守卡牌/遗物黑名单**：AI 队友现在自动与主 Mod（`Sts2AiAutoPlay >= 0.4.0-rc.1`）共享同一份卡牌与遗物黑名单配置及生效范围（仅永久获取 / 含战斗临时选牌）；在主 Mod 设置窗口修改后，AI 队友在下一帧即可生效。
- **联机宝箱避让优先保护**：在多人宝箱遗物投票中，避让真人队友已选遗物的优先级高于软黑名单，确保 AI 队友不会为了避开黑名单遗物而与真人抢夺遗物。

**English**
- **Synced Card & Relic Blacklist**: AI teammates now share the same card/relic acquisition blacklist and scope ("Permanent only" / "Include combat picks") configured in `Sts2AiAutoPlay >= 0.4.0-rc.1`, updating live on the next frame whenever you change settings.
- **Non-Stealing Priority on Co-op Chests**: In multiplayer treasure relic votes, avoiding human players' chosen relics takes priority over soft blacklist bans so AI teammates never contest a human ally's relic pick.

### 开发者变更 / Developer Changes
- 升级共享核心 `third_party/sts2-ai-core` 至 `1908692`（`CoreApiVersion` 1.3），前置依赖提升为 `Sts2AiAutoPlay >= 0.4.0-rc.1`。
- `AiTeammateMod.cs` 启动校验 `CoreApiVersion >= 1.3` 并在未加载时经共享 `ModStorage` 预读 `blacklist.json`；`RemoteSeatDriver.cs` 通过 `SpireUxBanHelper` 接入黑名单并在合并 `extraBans` 时优先保障非抢夺投票与必选安全回退。

## [0.1.2] - 2026-12-29

### 面向玩家 / Player-Facing

**中文**
- **大幅修复战斗掉帧与卡顿**：将 AI 队友的全部神经网络推理移至后台线程并按队友独立缓存，主循环统一节流（150ms），结合静止战斗盘面指纹跳过重复扫描，消除每帧同步推理与磁盘文件探测；折叠面板或折叠单个队友卡片时跳过手牌/药水推荐计算，1–3 名 AI 队友下帧率显著改善。
- **AI 出牌节奏放慢**：所有 AI 队友共用一个出牌间隔（默认 1.5 秒，面板可调 0.10–5 秒），从上一张牌（包括你出的牌）结算完开始计时；每个回合开始先停顿约 2 秒。旧设置中的速度会重置为新默认值。
- **等你先行动**：事件、火堆、商店、战后奖励/选牌和过幕投票中，AI 会等所有存活真人玩家行动完再行动。战后奖励在你关掉奖励界面后开始；商店没有“逛完”信号，以你投出下一张地图票为准。

**English**
- **Major frame-drop & stutter fix**: Moved all AI teammate neural-network inference to background threads with per-bot caching, 150ms loop throttling, and quiescent combat-state fingerprint fast-skipping, eliminating per-frame main-thread blocking and disk probes; collapsed HUD panels/cards now skip hand/potion recommendation scans, greatly smoothing FPS with 1–3 AI teammates.
- **Slower AI pacing**: All AI teammates now share one action gap (default 1.5s, adjustable 0.10s–5s) counted from the last card that resolved, including yours, and pause about 2s at the start of each turn. Previously saved speeds reset to the new default.
- **Humans act first**: In events, rest sites, shops, post-combat rewards and act-change votes, AI teammates wait until every living human player is done. Combat rewards start once you close your reward screen; shops have no "done" signal, so the bots shop after you vote for the next map node.

### 开发者变更 / Developer Changes
- 升级共享核心 `third_party/sts2-ai-core` 至 `5ed8194`（`CoreApiVersion` 1.2，新增零 Hook `CombatStateFingerprint` 读取 `player.MaxEnergy`），前置依赖提升为 `Sts2AiAutoPlay >= 0.3.6`。
- `RemoteSeatDriver.cs` 接入 `CombatStateFingerprint` 在静止战斗盘面下快路径跳过重复扫描；`TeammateHudOverlay.cs` 进一步减少每帧 UI 遍历与重建。
- 聚合 `v0.1.2-rc.1` 全部改动：异步预测缓存 `BotPredictionCache`、共享出牌间隔与回合初停顿、非战斗房间等待真人玩家先行、工坊 10 国描述「最近更新」自动防漏校验。

## [0.1.2-rc.1] - 2026-12-29 (Preview)

### 面向玩家 / Player-Facing

**中文**
- **大幅修复战斗掉帧与卡顿**：将 AI 队友的全部神经网络推理移至后台线程并按队友独立缓存，主循环统一节流（150ms），消除每帧同步推理与磁盘文件探测；折叠面板或折叠单个队友卡片时跳过手牌/药水推荐计算，1–3 名 AI 队友下帧率显著改善。
- **AI 出牌节奏放慢**：所有 AI 队友共用一个出牌间隔（默认 1.5 秒，面板可调 0.10–5 秒），从上一张牌（包括你出的牌）结算完开始计时；每个回合开始先停顿约 2 秒。旧设置中的速度会重置为新默认值。
- **等你先行动**：事件、火堆、商店、战后奖励/选牌和过幕投票中，AI 会等所有存活真人玩家行动完再行动。战后奖励在你关掉奖励界面后开始；商店没有“逛完”信号，以你投出下一张地图票为准。

**English**
- **Major frame-drop & stutter fix**: Moved all AI teammate neural-network inference to background threads with per-bot caching and 150ms loop throttling, eliminating per-frame main-thread blocking and disk probes; collapsed HUD panels/cards now skip hand/potion recommendation scans, greatly smoothing FPS with 1–3 AI teammates.
- **Slower AI pacing**: All AI teammates now share one action gap (default 1.5s, adjustable 0.10s–5s) counted from the last card that resolved, including yours, and pause about 2s at the start of each turn. Previously saved speeds reset to the new default.
- **Humans act first**: In events, rest sites, shops, post-combat rewards and act-change votes, AI teammates wait until every living human player is done. Combat rewards start once you close your reward screen; shops have no "done" signal, so the bots shop after you vote for the next map node.

### 开发者变更 / Developer Changes
- 新增 `Core/BotPredictionCache.cs`（按 Bot 隔离的单飞 `Task.Run` 异步预测缓存 + 失败退避）并补齐单元测试；`RemoteSeatDriver.cs` 全链路（战斗、HUD 推荐、非战斗房间与 `RemoteChoiceRouter` 远端选牌）非阻塞异步化并按 150ms 节流；`AiTeammateMod.cs` 缓存模型路径解析消除每帧磁盘 `File.Exists`；`TeammateHudOverlay.cs` 在折叠/不可见时跳过遍历与渲染。
- 升级共享核心 `third_party/sts2-ai-core` 至 `3acdb35`（推理引擎 `link_own`/`link_rel`/`phi_var`/动作头批处理提速与 `SpireUiAnchors` 缓存）。
- `scripts/upload_workshop.py` 增加 10 国工坊描述「最近更新」自动防漏校验，并同步补齐 `v0.1.1` 工坊文案。

## [0.1.1] - 2026-12-29

### 面向玩家 / Player-Facing

**中文**
- **跨 Mod 共享内存模型与同局公平观测共享**：与 `Sts2AiAutoPlay >= 0.3.5` 直接共享进程内 `COOP.snm` 模型实例与同局 `DrawPileKnowledge` 公平观测上下文，减少内存占用并加快进入多人房间的就绪速度；内置运行期 `CoreApiVersion` v1.1 兼容校验。
- **支持 Steam 离线模式直接创建多人房**：Steam 离线模式、大厅创建失败/超时或无 Steam 下端口被占用时，自动回退到本机离线多人房（`OfflineLocalNetHost`），保留原 SteamID64 确保存档互通。
- **修复大厅点准备卡“正在等待其他玩家”与混排协同增强**：补发标准 `LobbyPlayerSetReadyMessage` 并即时检测全员就绪；混排对局中等待全部存活真人玩家并避开所有真人的宝箱遗物选择。
- **客户端隔离与稳定性提升**：真人好友作为客户端同装本 Mod 时不再误触发主机端同步；接入按槽位隔离的防死循环保护、`TreeExiting` 控件引用清理与模型加载失败重试退避。

**English**
- **Shared In-Memory Model Cache & Fair Draw-Pile Sharing**: Shares the loaded `COOP.snm` instance (`SharedSnmModelCache`) and per-run `DrawPileKnowledge` (`RunContext`) with `Sts2AiAutoPlay >= 0.3.5` to reduce memory use and speed up lobby readiness; enforces runtime `CoreApiVersion` v1.1 compatibility.
- **Offline Multiplayer Hosting Support**: Automatically falls back to `OfflineLocalNetHost` when Steam is offline, lobby creation fails/times out, or ENet port binding fails, preserving your native SteamID64 for save compatibility.
- **Lobby Ready Fix & Hybrid Co-op Coordination**: Sends official `LobbyPlayerSetReadyMessage` on bot admission so runs start reliably; in mixed lobbies, AI bots wait for all alive human players and avoid contesting any human player's treasure relic pick.
- **Client Isolation & Stability**: Prevents client-installed copies from triggering host-only hooks; adds per-bot `SpireNetCycleGuard`, HUD `TreeExiting` control cleanup, and model-load retry backoff.

### 开发者变更 / Developer Changes
- 正式发布 `v0.1.1`，前置依赖提升为 `Sts2AiAutoPlay >= 0.3.5`（聚合 `v0.1.1-rc.1`、`v0.1.1-rc.2` 与 `v0.1.1-rc.3` 全部改动）。
- 创意工坊可见性切换为 `public`。

## [0.1.1-rc.3] - 2026-12-29 (Preview)

### 面向玩家 / Player-Facing

**中文**
- **跨 Mod 共享内存模型缓存与更快加载**：与 `Sts2AiAutoPlay >= 0.3.5-rc.1` 直接共享进程内 `COOP.snm` 模型实例与惰性文件头探测，避免重复加载模型权重、降低内存占用并加快进入多人房间的就绪速度。
- **同局抽牌堆公平观测共享与 HUD 稳定性提升**：双 Mod 同开时在同一场对局中共享 `DrawPileKnowledge` 公平观测上下文，并在 HUD 面板卸载（`TreeExiting`）时自动清理已释放的 Godot 控件引用，防止切场景或重开对局出现悬空控件错误。
- **前置版本与跨 Mod 兼容校验**：内置运行期 `CoreApiVersion` v1.1 版本校验（需配套 `Sts2AiAutoPlay >= 0.3.5-rc.1`）。

**English**
- **Shared In-Memory Model Cache & Faster Startup**: Directly shares the loaded `COOP.snm` instance with `Sts2AiAutoPlay >= 0.3.5-rc.1` via `SharedSnmModelCache` and lazy `.snm` header probing, eliminating duplicate weight loads, reducing memory usage, and speeding up lobby readiness.
- **Shared Fair Draw-Pile Knowledge & HUD Cleanup**: Shares `RunContext` (`DrawPileKnowledge`) cleanly across both mods within the same run and clears Godot control references on `TreeExiting` to prevent stale-node issues across scene transitions.
- **Runtime API Version Guard**: Enforces `CoreApiVersion` v1.1 compatibility at startup (requires `Sts2AiAutoPlay >= 0.3.5-rc.1`).

### 开发者变更 / Developer Changes
- 升级共享核心 `third_party/sts2-ai-core` 至 `e995d59`（`CoreApiVersion` v1.1、`SharedModContract`、`SharedSnmModelCache`、`RunContext` 同局共享 `DrawPileKnowledge`、`scripts/check_cross_mod_compat.py` 与 `docs/CROSS_MOD_COMPAT.md`）。
- `AiTeammateMod.cs` 强类型接入 `CoreApiVersion.Supports(1, 1)`、`SharedModContract`、`SharedSnmModelCache` 与惰性 `.snm` 文件头探测（删除重复本地模型缓存，依赖提升至 `Sts2AiAutoPlay >= 0.3.5-rc.1`）；`TeammateHudOverlay.cs` 在 `TreeExiting` 清理 Godot 控件引用。
- 在 `scripts/package_mod.py` 与 `.github/workflows/ci.yml` 中接入自动跨仓兼容校验（CI 自动拉取 `lithegreat/sts2-ai` 验证双向契约）。

## [0.1.1-rc.2] - 2026-12-28 (Preview)

### 面向玩家 / Player-Facing

**中文**
- **支持 Steam 离线模式直接创建多人房**：在 Steam 离线模式、Steam 联机大厅创建失败/超时，或无 Steam 环境下 ENet 端口被占用时，自动平滑回退到本机离线多人房（`OfflineLocalNetHost`），保留原 SteamID64 确保存档在线/离线互通，并自动隐藏离线房间的 Steam 邀请按钮。
- **修复多人大厅点准备后卡“正在等待其他玩家”**：添加 AI 队友时自动经主机网络总线补发标准 `LobbyPlayerSetReadyMessage` 并即时检测全员就绪启动对局；在新建/读档大厅点击「准备」前自动清理虚拟 AI 残留连接状态并强校验就绪标记，同时补充阻塞诊断日志。

**English**
- **Offline Multiplayer Hosting Support**: Automatically falls back to a socketless local multiplayer host (`OfflineLocalNetHost`) when Steam is in Offline Mode, Steam lobby creation fails or times out, or ENet port binding fails, preserving your native SteamID64 for online/offline save compatibility while hiding the offline Steam invite button.
- **Fix Lobby Stuck on "Waiting for Other Players"**: Bot admission now sends an official `LobbyPlayerSetReadyMessage` through the host message bus and immediately triggers run start when all players are ready; added `StartRunLobby`/`LoadRunLobby` `SetReady` pre-guards to clear stale bot connecting entries, enforce bot readiness, and log wait diagnostics if another condition blocks start.

## [0.1.1-rc.1] - 2026-12-28 (Preview)

### 面向玩家 / Player-Facing

**中文**
- **混排多人配合增强**：在房主 + 真人好友 + AI 队友的混排对局中，AI 队友在战斗结束回合门控与宝箱共享遗物投票时，现在会等待**全部存活真人玩家**完成操作并避开所有真人的遗物选择，不再仅以房主为判断标准。
- **客户端隔离与状态清理**：当真人好友作为客户端也安装了本 Mod 并加入带 AI 队友的房间时，本地不再误触发主机端同步与远程选择钩子；退出对局或取消读档大厅时自动彻底清理虚拟连接状态。
- **更稳健的推理与操作体验**：
  - 接入按槽位隔离的 `SpireNetCycleGuard` 防菜单死循环保护，并修复终结战斗跳过剩余奖励（如满药水栏）时的重复推理与自动领金币顺序；
  - 增强战斗中手牌/药水金色 `★` 推荐缓存键（纳入 Buff/Debuff 与队友状态变化），并补齐手动指挥使用药水的合法性二次校验；
  - 提升 `COOP.snm` 模型加载异常时的降级容错与失败重试退避，确保错误横幅正常展示。

**English**
- **Improved Hybrid Co-op Coordination**: In mixed lobbies (Host + remote human friends + AI bots), AI teammates now wait for **all alive human players** before ending combat turns or voting on treasure relics, and avoid contesting any human player's relic pick.
- **Host/Client Isolation & Clean Teardown**: Clients that also have `Sts2AiTeammate` installed no longer trigger host-only synchronization or remote choice hooks when joining a host's AI lobby; exiting a run or canceling a load lobby now cleanly resets virtual bridge state.
- **Reliability & Decision Polish**:
  - Wired per-bot `SpireNetCycleGuard` loop protection, eliminated per-frame reward re-inference when skipping non-card terminal rewards (e.g. full potion belt), and honored UXGuard gold-before-relic ordering;
  - Enriched combat `★` recommendation cache keys with creature powers and teammate state, and added execution-time validation for manual potion commands;
  - Made `COOP.snm` load failures degrade gracefully without aborting initialization and added retry backoff for failed async loads.

## [0.1.0] - 2026-12-28

### 面向玩家 / Player-Facing

**中文**
- 首个正式版发布：在单个游戏窗口内添加 **1–3 名 SpireNet 多人合作 AI 队友**（支持纯单人 + AI 或与真人好友混排），作为 [STS2 AI Helper & Auto-Play (`Sts2AiAutoPlay >= 0.3.4`)](https://github.com/lithegreat/sts2-ai) 的超轻量扩展插件（~115 KB），零重复 DLL 与模型文件。
- 大厅支持一键添加/移除 AI 队友、下拉切换全 6 角色与自定义名称（自动保存），读档自动重连并准备，并兼容 `RitsuLib` 与 `QuickSL` 多人快速 SL。
- 与主 Mod 共享同一个原生尖塔风格 HUD，支持 10 国语言本地化、AI 手牌与药水实时查看及手动指挥（含行内选目标与金色 `★` AI 推荐角标）、联机让先（`CoopYieldGuard`）、跟随人类投票/AI 自主投票一键切换、不抢人宝箱遗物投票以及幕末 Boss 过幕投票。

**English**
- Initial stable release: add **1–3 SpireNet co-op AI teammates** in a single game window (offline 1 Human + 1–3 AI or hybrid host lobbies with real friends) as a lightweight (~115 KB) add-on for [STS2 AI Helper & Auto-Play (`Sts2AiAutoPlay >= 0.3.4`)](https://github.com/lithegreat/sts2-ai) with zero duplicate DLLs or model weights.
- In-lobby bot management with 6-character dropdown, editable persisted bot names, seamless `LoadRunLobby` auto-rejoin, and runtime compatibility with `RitsuLib` and `QuickSL` multiplayer fast save/load.
- Mounts inside `Sts2AiAutoPlay`'s unified Spire HUD with full 10-language i18n, live AI hand/potion inspection & manual commanding (with inline target picker and gold `★` AI recommendation badges), `CoopYieldGuard` pacing, Follow Human / AI Auto voting toggle, non-stealing treasure relic voting, and Act Boss next-act voting.
