# Changelog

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
