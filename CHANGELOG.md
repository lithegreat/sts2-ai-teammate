# Changelog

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
