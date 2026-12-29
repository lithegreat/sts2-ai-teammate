# 更新记录与致谢

## v0.2.0-rc.1 (2026-12-29，预览版)

- **同步遵守卡牌/遗物黑名单**：AI 队友自动与主 Mod（`Sts2AiAutoPlay >= 0.4.0-rc.1`）共享同一份卡牌与遗物黑名单及生效范围设置，在主 Mod 设置窗口修改后即时生效。
- **联机宝箱避让优先保护**：多人宝箱遗物投票中，优先避让真人队友已选遗物，不会为了避开黑名单遗物而与真人抢夺。

## v0.1.2-rc.1 (2026-12-29，预览版)

- **大幅修复战斗掉帧与卡顿**：AI 队友推理全面移至后台线程并按队友独立缓存，消除每帧同步推理与磁盘文件探测；折叠面板或单个队友卡片时跳过手牌/药水推荐计算，1–3 名 AI 队友下帧率显著改善。
- **AI 出牌节奏放慢**：所有 AI 队友共用一个出牌间隔（默认 1.5 秒，面板可调 0.10–5 秒），回合开头停顿约 2 秒。
- **等你先行动**：事件、火堆、商店、战后奖励/选牌和过幕投票中，AI 会等待所有存活真人玩家行动完再行动。

## v0.1.1-rc.3 (2026-12-29，预览版)

- **跨 Mod 共享模型缓存与更快就绪**：与 `Sts2AiAutoPlay >= 0.3.5-rc.1` 通过 `SharedSnmModelCache` 直接共享内存中的 `COOP.snm` 模型并启用惰性 `.snm` 文件头探测，减少内存占用且不再重复加载权重。
- **同局公平观测共享与 HUD 清理加固**：双 Mod 同开时共享同一对局的 `DrawPileKnowledge` 公平观测上下文，并在 HUD 节点退出场景树（`TreeExiting`）时自动清理 Godot 控件引用。
- **运行期跨 Mod 兼容校验**：内置 `CoreApiVersion` v1.1 校验（请同步更新主 Mod 至 `Sts2AiAutoPlay >= 0.3.5-rc.1`）。

## v0.1.1-rc.2 (2026-12-28，预览版)

- **支持 Steam 离线模式创建多人房**：在 Steam 离线模式、Steam 建房失败/超时或 ENet 端口被占时自动切换为本机离线多人房（保留原 SteamID64，多人存档在线/离线互通，并自动隐藏离线 Steam 邀请按钮）。
- **修复大厅点准备卡“正在等待其他玩家”**：添加 AI 队友后自动补发标准 `LobbyPlayerSetReadyMessage` 并在全员就绪时立刻开局；在新建与读档大厅点击准备前自动清理虚拟 AI 残留连接状态并强制校验就绪，同时输出阻塞诊断日志。

## v0.1.1-rc.1 (2026-12-28，预览版)

- **混排多人配合增强**：在房主 + 真人好友 + AI 队友的混排大厅中，战斗结束回合等待与宝箱不抢遗物规则现已覆盖**全部存活真人玩家**。
- **客户端隔离与状态清理**：好友端同样安装本插件时不再误触发主机端同步/选择钩子；退出对局或取消读档界面时自动清理虚拟连接与房间缓存。
- **推理稳定性与手动指挥加固**：接入按 AI 槽位隔离的 `SpireNetCycleGuard` 防循环保护、修复跳过满药水等终结奖励时的重复推理、增强战斗 `★` 推荐缓存键（纳入 Buff/Debuff 与队友状态）、补齐手动用药水二次校验并优化模型加载异常降级与重试退避。

## v0.1.0 (2026-12-28)

- 首个正式版发布：在单个游戏窗口内添加 **1–3 名 SpireNet 多人合作 AI 队友**（支持单窗口纯 AI 联机，或与真人好友混排），作为 [AI 辅助与自动打牌（`Sts2AiAutoPlay >= 0.3.4`）](https://steamcommunity.com/sharedfiles/filedetails/?id=3858623880) 的超轻量扩展插件（仅 ~85 KB，零重复 DLL 与权重）。
- 大厅支持一键添加/移除 AI 队友、6 角色下拉切换、自定义名称（自动保存），读档自动重连并准备，内置兼容 `RitsuLib` 与 `QuickSL` 多人快速 SL。
- 与主 Mod 共享同一个原生尖塔风格 HUD，支持 10 国语言、AI 手牌与药水实时查看及手动指挥（含行内选目标与金色 `★` AI 推荐角标）、联机让先（`CoopYieldGuard`）、跟随人类/AI 自主投票一键切换、不抢人宝箱遗物投票、营火治疗（MEND）与幕末 Boss 过幕投票。

## 开源致谢

- 直接复用 [STS2 AI Helper & Auto-Play (`sts2-ai`)](https://github.com/lithegreat/sts2-ai) 与共享核心 [sts2-ai-core](https://github.com/lithegreat/sts2-ai-core)。
- 观测与推理基础源自 YuuLuo 的 [SpireNet](https://github.com/YuuLuo/spirenet) 与 [spire-advisor](https://github.com/YuuLuo/spire-advisor)（MIT 许可），联机合作模型基于 plebrother 的 [SpireNet-Universal](https://github.com/plebrother/spirenet-universal)（MIT 许可）进一步微调。
- 本扩展代码以 [GPL-3.0-or-later](https://github.com/lithegreat/sts2-ai-teammate/blob/main/LICENSE) 开源。游戏美术资源版权归《杀戮尖塔 2》版权方所有。

如果这个扩展让你玩得开心，欢迎到 [Steam 创意工坊](https://steamcommunity.com/sharedfiles/filedetails/?id=3865124550) 点个赞！
