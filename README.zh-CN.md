# STS2 AI 队友（`Sts2AiTeammate`）

[English README](README.md)

在**单个游戏窗口**里与 **1–3 名 SpireNet 多人合作 AI 队友**一起打《杀戮尖塔 2》联机模式，也兼容在 Steam / ENet 房主大厅中与真人好友混排（如 2 真人 + 1–2 AI）。

本 Mod 作为 [STS2 AI 助手与自动托管（`Sts2AiAutoPlay`）](https://github.com/lithegreat/sts2-ai) 的**超轻量扩展插件（仅 ~100 KB）**，通过游戏原生 `dependencies` 声明依赖 `Sts2AiAutoPlay`，运行时直接复用其已加载的纯 .NET 9 推理/观测 DLL（`Sts2Rl.Inference.dll`、`Sts2Rl.SpireObs.dll`）、词表与多人合作模型 `COOP.snm`——**零重复 DLL、零重复权重**，主 Mod 更新模型后本插件自动同步享用最新棋力。

## 前置依赖

- 需同时安装并启用 **STS2 AI Helper & Auto-Play（`Sts2AiAutoPlay >= 0.3.4-rc.2`）**（Steam 创意工坊订阅时会自动提示一键连带订阅）。

## 核心功能

- **大厅一键添加 AI 队友（`StartRunLobby`）**：点击**多人联机 → 创建房间（主机）**后，可在右上角原生 STS2 风格面板直接添加 1–3 名 AI 队友、切换角色（全 6 角色）或移除队友；单窗口离线即可开局，也支持真人好友加入混排。
- **读档自动重连（`LoadRunLobby`）**：读取含 AI 队友的多人存档时，Mod 自动重连并准备所有已保存的 AI 队友，零手动操作。
- **全流程联机锁步驱动**：AI 队友通过游戏原生 `INetMessage` 协议独立完成战斗（出牌、用药水、结束回合、战中选牌）、奖励领取与选牌、宝箱开启与共享遗物投票、火堆（含 **MEND 治疗队友**）、商店购物、独立/共享事件与地图投票。
- **玩家主导的配合体验与原生 `sts2-ai` 风格 HUD**：
  - 复用 `sts2-ai-core` 提供的原生 Spire 羊皮纸飘带与撕边面板样式（`HudTheme`）。
  - **投票策略**：默认**跟随人类投票**（你选路线/共享事件后 AI 立即跟票），面板可一键切换为「AI 自主投票」。
  - **战斗节奏与配合**：默认自然间隔 400ms（可切 120ms / 400ms / 800ms），并提供 3 种配合模式（并发出牌 / 等我结束回合 / 等我先打完）。
  - **快捷键**：`F6` 暂停/继续 AI 队友 · `F11` 折叠/展开面板（与 `Sts2AiAutoPlay` 的 `F7–F10` 互不冲突，可同时启用）。
- **通过 Steam 创意工坊 PE 合规自检**：零 `System.IO` / `System.Net` / P/Invoke，所有读写经官方 `ModStorage`，打包时自动运行 `Sts2Rl.PeAudit`。

## 构建与打包

```bash
git clone --recursive https://github.com/lithegreat/sts2-ai-teammate.git
cd sts2-ai-teammate

# 运行纯 .NET 9 单元测试（无需游戏 DLL）
dotnet run --project tests/Sts2AiTeammate.Tests/Sts2AiTeammate.Tests.csproj -c Release

# 编译轻量插件 Release、生成一键安装脚本并执行 PE 审计
python3 scripts/package_mod.py --game-dir <游戏目录>
```

## 许可与致谢

- 仓库代码采用 GPL-3.0-or-later 许可（见 [LICENSE](LICENSE)）。
- 共享核心与 SpireNet / spire-advisor / SpireNet-Universal 开源致谢见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
