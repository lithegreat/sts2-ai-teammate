# STS2 AI 队友（`Sts2AiTeammate`）

[![Steam Workshop Subscribers](https://img.shields.io/steam/subscriptions/3865124550?style=flat-square&logo=steam&label=subscribers)](https://steamcommunity.com/sharedfiles/filedetails/?id=3865124550)
[![Steam Workshop Favorites](https://img.shields.io/steam/favorites/3865124550?style=flat-square&logo=steam&label=favorites)](https://steamcommunity.com/sharedfiles/filedetails/?id=3865124550)
[![Steam Workshop Views](https://img.shields.io/steam/views/3865124550?style=flat-square&logo=steam&label=views)](https://steamcommunity.com/sharedfiles/filedetails/?id=3865124550)

[English README](README.md)

在**单个游戏窗口**里与 **1–3 名 SpireNet 多人合作 AI 队友**一起打《杀戮尖塔 2》联机模式，也兼容在 Steam / ENet 房主大厅中与真人好友混排（如 2 真人 + 1–2 AI）。

本 Mod 作为 [STS2 AI 助手与自动托管（`Sts2AiAutoPlay`）](https://github.com/lithegreat/sts2-ai) 的**超轻量扩展插件（仅 ~100 KB）**，通过游戏原生 `dependencies` 声明依赖 `Sts2AiAutoPlay`，运行时直接复用其已加载的纯 .NET 9 推理/观测 DLL（`Sts2Rl.Inference.dll`、`Sts2Rl.SpireObs.dll`）、词表与多人合作模型 `COOP.snm`——**零重复 DLL、零重复权重**，主 Mod 更新模型后本插件自动同步享用最新棋力。

## 前置依赖

- 需同时安装并启用 **STS2 AI Helper & Auto-Play（`Sts2AiAutoPlay >= 0.3.5`）**（Steam 创意工坊订阅时会自动提示一键连带订阅）。两者通过共享核心的 `SharedSnmModelCache` 与 `RunContext` 共享内存中的 `COOP.snm` 与同局公开抽牌堆追踪，无重复内存开销。
- 📖 **玩家使用说明书**：https://lithegreat.github.io/sts2-ai-teammate/
- 🎬 **实机介绍视频（B站）**：[《杀戮尖塔 2》开源 AI 助手 & AI 队友实机演示](https://www.bilibili.com/video/BV1zC2uzoEEx/)
- 🧩 **跨 Mod 兼容性架构与校验指南**：[third_party/sts2-ai-core/docs/CROSS_MOD_COMPAT.md](third_party/sts2-ai-core/docs/CROSS_MOD_COMPAT.md)

## 核心功能

- **大厅一键添加 AI 队友与自定义名称（`StartRunLobby`）**：点击**多人联机 → 创建房间（主机）**后，可在右上角原生 STS2 风格面板直接添加 1–3 名 AI 队友、下拉切换全 6 角色、自定义 AI 队友名字（自动持久化）或移除队友；单窗口离线即可开局，也支持真人好友加入混排。
- **读档自动重连与 QuickSL 兼容（`LoadRunLobby`）**：读取含 AI 队友的多人存档时自动重连并准备所有 AI 队友；内置零依赖 `QuickSL`（多人快速 SL）兼容补丁，AI 队友自动同意并秒过重载同步屏障。
- **全流程联机锁步驱动**：AI 队友通过游戏原生 `INetMessage` 协议独立完成战斗（出牌、用药水、结束回合、战中选牌）、奖励领取与选牌、宝箱开启与**不抢人共享遗物投票**（等人类先投并自动避让）、火堆（含 **MEND 治疗队友**）、商店购物、独立/共享事件、幕末 Boss 过幕投票与地图投票。
- **统一 HUD 集成与玩家主导的配合体验**：
  - 自动嵌入 `Sts2AiAutoPlay` 的原生 Spire HUD 面板（共用一个面板，支持精简模式同步与完整 10 国语言本地化）。
  - **实时手牌 / 药水手动指挥**：可在 HUD 中直接查看 AI 队友的手牌与药水，点击手动指派 AI 出牌/用药（含行内目标选择与金色 `★` AI 推荐角标）。
  - **投票策略**：默认**跟随人类投票**（你选路线/共享事件后 AI 立即跟票，中途切回时自动撤回旧票），面板可一键切换为「AI 自主投票」。
  - **战斗配合与节奏**：接入 `CoopYieldGuard` 联机让先，提供 2 种配合模式（**同时出牌 / 等我先打完**）；所有 AI 共用一个出牌间隔（默认 `1.50s`，可调 `0.10s–5.00s`），回合开头先停顿约 2 秒。事件、火堆、商店、奖励与过幕投票等真人行动完再行动。
  - **快捷键**：`F6` 暂停/继续 AI 队友（与 `Sts2AiAutoPlay` 的 `F7–F10` 互不冲突）。
- **通过 Steam 创意工坊 PE 合规自检**：零 `System.IO` / `System.Net` / P/Invoke，所有读写经官方 `ModStorage`，打包时自动运行 `Sts2Rl.PeAudit`。

## 构建与打包

```bash
git clone --recursive https://github.com/lithegreat/sts2-ai-teammate.git
cd sts2-ai-teammate

# 运行纯 .NET 9 单元测试（无需游戏 DLL）
dotnet run --project tests/Sts2AiTeammate.Tests/Sts2AiTeammate.Tests.csproj -c Release

# 校验与 Sts2AiAutoPlay / sts2-ai-core 的跨 Mod 契约兼容性
python3 third_party/sts2-ai-core/scripts/check_cross_mod_compat.py

# 编译轻量插件 Release、生成一键安装脚本并执行跨 Mod 契约检查与 PE 审计
python3 scripts/package_mod.py --game-dir <游戏目录>
```

## 许可与致谢

- 仓库代码采用 GPL-3.0-or-later 许可（见 [LICENSE](LICENSE)）。
- 共享核心与 SpireNet / spire-advisor / SpireNet-Universal 开源致谢见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
