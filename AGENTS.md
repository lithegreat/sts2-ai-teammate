# AGENTS.md

本文件面向在 `lithegreat/sts2-ai-teammate`（`Sts2AiTeammate` / AI 魔王护）工作的 AI 编程代理，采用**渐进式披露（Progressive Disclosure）**组织：
- **第 0 层（常驻必读）**：不可违背的系统不变量与核心验证命令。
- **第 1 层（按任务路由）**：根据当前任务定位需要深入的模块，避免无关上下文加载。
- **第 2 层（按需深读）**：仅在触及对应边界前，按指引阅读宿主约束、联机协议与发布规范。

---

## 第 0 层：核心不变量（Always-On）

本项目是 [STS2 AI Helper & Auto-Play (`Sts2AiAutoPlay`)](https://github.com/lithegreat/sts2-ai) 的**超轻量扩展插件（~85–115 KB）**，允许房主在单个游戏窗口内添加 1–3 名 SpireNet 多人合作 AI 队友（支持离线单窗口或与真人好友混排）。在任何改动中都必须满足以下硬约束：

1. **轻量插件架构（零重复 DLL / 模型权重）**
   - `src/Sts2AiTeammate/Sts2AiTeammate.json` 通过原生 `dependencies` 声明依赖 `Sts2AiAutoPlay >= 0.3.5-rc.1`（Steam 创意工坊条目 `3865124550` 依赖 `3858623880`）。
   - `Sts2AiTeammate.csproj` 对 `third_party/sts2-ai-core` 下项目的引用必须保持 `Private="false"`，且打包时使用独立属性 `-p:ModOutputPath=...`（禁止使用 `-p:OutputPath=...` 导致共享 DLL 泄漏进 `dist/`）；运行时通过 `ModStorage.For(SharedModContract.AutoPlayModId)` 与 `SharedSnmModelCache` 直接复用主 Mod 内存中的 `COOP.snm` 及 `vocab.json` / `fair-localization-eng.json`。
2. **严格 POMDP & 真实联机锁步协议**
   - AI 队友决策严格只使用公平可见观测（经 `Sts2Rl.SpireObs` 编码）；所有动作均经 `VirtualNetBridge` 序列化为原版 `INetMessage` 发给 `NetHostGameService.OnPacketReceived`，确保混排大厅中的真人客户端天然收到完整同步广播。
   - 虚拟 AI 队友 ID 固定占用隔离区间 `AiBotIds.BaseId = 0x4149_0000_0000_0001UL..000FUL`（与 ENet / SteamID64 互斥）。
3. **纯托管 .NET 9 与 Steam Workshop PE 合规**
   - `.NET SDK` 锁定为 `global.json` 中的 `9.0.321`；严禁原生 DLL、P/Invoke、`System.IO`、`System.Net` 或进程调用，全部配置/多语言读写走官方 `ModStorage`，打包时必须通过 `third_party/sts2-ai-core/src/Sts2Rl.PeAudit` 规则 1–5 自检。
   - 仓库内不得硬编码机器路径（盘符、用户主目录、WSL 挂载点等）；严禁向游戏核心目录或玩家个人 Steam 存档写入测试文件。
4. **共享核心最小化复用 & 双开安全**
   - 推理引擎、观测/决策、HUD 主题（`HudTheme` / `InkFrame` / `HudExtensionRegistry`）、跨 Mod 契约（`CoreApiVersion` / `SharedModContract` / `SharedSnmModelCache`）、PE 审计与通用玩家手册页面统一由 `third_party/sts2-ai-core` 提供，禁止在本地复制重复实现。
   - 与 `Sts2AiAutoPlay` 同进程加载时必须校验 `CoreApiVersion.Supports(1, 1)`，并调用幂等入口 `SpireObsBridge.EnsureObsHooksInstalled(SharedModContract.SharedObsHarmonyId)` 与 `RegisterRunContextProvider()`；HUD 经 `HudExtensionRegistry` 挂载至主 Mod 面板（`F6` 暂停/继续，不与主 Mod `F7–F10` 冲突）。
   - 打包脚本 `scripts/package_mod.py` 与 CI 均自动运行 `third_party/sts2-ai-core/scripts/check_cross_mod_compat.py`（CI 会拉取 `lithegreat/sts2-ai` 做双向契约校验；本机可加 `--build` 联合编译双 Mod 并跑双份 PE 审计）。
5. **10 国语言、创意工坊与文档同步**
   - 局内 UI 文案（`src/Sts2AiTeammate/i18n/{deu,eng,esp,fra,jpn,kor,ptb,rus,zhs,zht}.json`）与创意工坊文案（`src/Sts2AiTeammate/workshop/description.txt` + `workshop/i18n/` 全部 10 国语言）须同步维护（默认 `description.txt` 仅用英文且与 `description.english.txt` 一致）；`workshop/mod_id.txt`（`3865124550`）严禁删除或清空，以免误建重复工坊条目。
   - 创意工坊描述的「最近更新 / Recent Updates」小节（开源致谢之前，前后用 `[hr][/hr]` 分隔）：**每次更新/发版时须同步更新全部 10 国语言，保留最近两次精简的面向玩家的更新说明**（含重要修复，取自 `CHANGELOG.md` 面向玩家部分），同时更新 `workshop/i18n/metadata.json` 中各语言的 `changeNote`（不要手写 `v版本号` 前缀，由 `upload_workshop.py` 自动校验并拼接）。
   - 创意工坊文案须**面向玩家、减少 AI 味**：用自然直白的口吻写清楚功能与用法，少用营销修饰词（如“无缝”“超轻量”“零配置”“全流程”“大幅修复”）、少堆砌 `[b]` 加粗，避免暴露开发者内部实现术语（如线程/缓存/节流/指纹快路径/软黑名单/盲测/模型文件名等）；角色名使用游戏官方译名（如简体/繁体中文用「储君 / 儲君」「亡灵契约师 / 亡靈契約師」）。
   - 玩家说明书站（`site/docs/` + `mkdocs.yml`，经 `third_party/sts2-ai-core/scripts/mkdocs_shared_docs.py` 复用通用章节）仅存放本插件专属页面（`index*.md`、`ai-teammate*.md`、`changelog*.md`、`assets/cover.png`），变更玩家可见功能时须同步更新中英文页面、`README*.md`、`CHANGELOG.md` 与 `AGENTS.md`。
6. **原子化 Git 提交**
   - 每次提交只包含一个逻辑完整、可独立回滚的变更；提交前确认 `git status` 与 `git diff` 干净准确。

### 核心验证命令

```bash
# 纯 .NET 9 单元测试（仓库根目录，无需游戏 DLL）
dotnet run --project tests/Sts2AiTeammate.Tests/Sts2AiTeammate.Tests.csproj -c Release

# 编译轻量插件、生成工坊工作区并执行 PE 规则 1–5 审计
python3 scripts/package_mod.py --game-dir <游戏目录>

# 校验玩家说明书站点（零警告）与 10 国工坊文案（dry-run）
mkdocs build --strict
python3 scripts/upload_workshop.py --dry-run
```

---

## 第 1 层：按任务路由（Task Routing）

仅根据当前任务阅读对应入口，无需通读全仓：

| 任务领域 | 关注目录 / 核心入口 | 修改前必读（第 2 层） | 最小验证范围 |
|---|---|---|---|
| **核心纯逻辑 / 配置 / 10 国文案模型** | `src/Sts2AiTeammate/Core/`（`AiBotIds.cs`、`TeammateConfig.cs`、`TeammateDecisionLogic.cs`、`TeammateStrings.cs`）、`src/Sts2AiTeammate/i18n/*.json` | `tests/Sts2AiTeammate.Tests/` | `dotnet run --project tests/Sts2AiTeammate.Tests/Sts2AiTeammate.Tests.csproj -c Release` |
| **虚拟联机桥 / 大厅 / 读档 / 第三方 Mod 兼容** | `src/Sts2AiTeammate/`（`AiTeammateMod.cs`、`VirtualNetBridge.cs`、`LobbyBotController.cs`、`RemoteChoiceRouter.cs`、`QuickSlCompat.cs`） | 第 2 层「大厅、RitsuLib 与 QuickSL 约束」 | `package_mod.py` 编译 + PE 审计 + 进游戏测大厅/读档/SL |
| **AI 队友全流程驱动（战斗/奖励/宝箱/火堆/商店/事件/过幕/地图）** | `src/Sts2AiTeammate/RemoteSeatDriver.cs`、`Core/TeammateDecisionLogic.cs` | `third_party/sts2-ai-core/src/Sts2Rl.SpireObs/Decisions/Rooms.cs` | `Sts2AiTeammate.Tests` + `package_mod.py` 编译 + PE 审计 |
| **统一嵌入式 HUD / 手牌药水手动指挥** | `src/Sts2AiTeammate/TeammateHudOverlay.cs`、`TeammateLocalization.cs`、`i18n/*.json` | `third_party/sts2-ai-core/src/Sts2Rl.SpireObs/Ui/`（`HudTheme.cs`、`HudExtensionRegistry.cs`） | `Sts2AiTeammate.Tests` + `package_mod.py` 编译 + PE 审计 |
| **打包 / 创意工坊上传 / 玩家文档站** | `scripts/`（`package_mod.py`、`upload_workshop.py`）、`src/Sts2AiTeammate/workshop/`、`site/docs/`、`mkdocs.yml`、`.github/workflows/pages.yml`、`CHANGELOG.md` | `src/Sts2AiTeammate/workshop/workshop.json` | `package_mod.py` + `upload_workshop.py --dry-run` + `mkdocs build --strict` |

---

## 第 2 层：按需深读指引（On-Demand Deep Context）

只有在触及以下边界时，才加载对应深层信息：

- **大厅、`RitsuLib` 与 `QuickSL` 宿主约束**：
  - `RitsuLib` 的 `[NetChecksums]` 会拦截无远端校验握手的 `ClientLobbyJoinRequestMessage` 导致 10s 超时，因此本机 AI 队友通过 `LobbyBotController` 直接接入 `StartRunLobby` / `LoadRunLobby`；**必须在触发 `StartRunLobby.PlayerConnected` 事件之前先设置好 `character` 与 `isReady = true`**，否则同帧换角会令 `NRemoteLobbyPlayer._originalPosition` 锁死在 `(0, 0)` 导致角色卡重叠。
  - `QuickSlCompat.cs` 通过纯反射无编译依赖地 Postfix `QuickSL` 的 `HostVoteState` 与 `HostLoadBarrierState` 构造函数，自动替 AI 队友通过确认投票及全部重载屏障。
- **玩家优先配合不变量**：
  - 宝箱共享遗物投票（`BuildTreasureRelicBans`）：始终等人类玩家先投，再禁止 AI 选人类与前序 AI 已投的遗物。
  - 战斗配合仅保留 2 种有效模式（`PlayTogether` + `CoopYieldGuard` 无限等待人类 / `PlayerFirst`），地图投票从 `AiIndependent` 切回 `FollowHuman` 时须发 `VoteForMapCoordAction(..., destination: null)` 撤回旧票；幕末 Boss 房（`IsLastBossOfAct`）须发送 `VoteToMoveToNextActAction`。
  - 节奏：所有 AI 共用一个出牌间隔（任意玩家的出牌结算中会重置计时），回合开头另等 `TurnOpeningDelayMs`；事件/火堆/商店/奖励/过幕投票须等存活真人行动完（`HasLeftRoom` / `AllHumans`，商店只能以真人地图票为准），且不能让真人反过来依赖 AI 才能继续。
- **创意工坊一键上传与可见性切换**：
  - `python3 scripts/upload_workshop.py` 支持 Windows 与 WSL2（自动探测 `cmd.exe` + `/init` 通道），自动执行打包、PE 审计、上传（带依赖 `3858623880`）、回写 `mod_id.txt` 并同步 10 国文案；仅同步文案用 `--i18n-only`，切公开用 `--visibility public --skip-package --no-i18n`。
