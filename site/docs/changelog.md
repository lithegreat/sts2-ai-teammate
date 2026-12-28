# 更新记录与致谢

## v0.1.0 (2026-12-28)

- 首个正式版发布：在单个游戏窗口内添加 **1–3 名 SpireNet 多人合作 AI 队友**（支持单窗口纯 AI 联机，或与真人好友混排），作为 [AI 辅助与自动打牌（`Sts2AiAutoPlay >= 0.3.4`）](https://steamcommunity.com/sharedfiles/filedetails/?id=3858623880) 的超轻量扩展插件（仅 ~85 KB，零重复 DLL 与权重）。
- 大厅支持一键添加/移除 AI 队友、6 角色下拉切换、自定义名称（自动保存），读档自动重连并准备，内置兼容 `RitsuLib` 与 `QuickSL` 多人快速 SL。
- 与主 Mod 共享同一个原生尖塔风格 HUD，支持 10 国语言、AI 手牌与药水实时查看及手动指挥（含行内选目标与金色 `★` AI 推荐角标）、联机让先（`CoopYieldGuard`）、跟随人类/AI 自主投票一键切换、不抢人宝箱遗物投票、营火治疗（MEND）与幕末 Boss 过幕投票。

## 开源致谢

- 直接复用 [STS2 AI Helper & Auto-Play (`sts2-ai`)](https://github.com/lithegreat/sts2-ai) 与共享核心 [sts2-ai-core](https://github.com/lithegreat/sts2-ai-core)。
- 观测与推理基础源自 YuuLuo 的 [SpireNet](https://github.com/YuuLuo/spirenet) 与 [spire-advisor](https://github.com/YuuLuo/spire-advisor)（MIT 许可），联机合作模型基于 plebrother 的 [SpireNet-Universal](https://github.com/plebrother/spirenet-universal)（MIT 许可）进一步微调。
- 本扩展代码以 [GPL-3.0-or-later](https://github.com/lithegreat/sts2-ai-teammate/blob/main/LICENSE) 开源。游戏美术资源版权归《杀戮尖塔 2》版权方所有。

如果这个扩展让你玩得开心，欢迎到 [Steam 创意工坊](https://steamcommunity.com/sharedfiles/filedetails/?id=3865124550) 点个赞！
