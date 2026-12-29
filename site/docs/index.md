# 欢迎使用《杀戮尖塔 2》AI 魔王护

你好！**AI 魔王护（`Sts2AiTeammate`）** 是 [AI 辅助与自动打牌（`Sts2AiAutoPlay`）](https://steamcommunity.com/sharedfiles/filedetails/?id=3858623880) 的超轻量扩展插件（仅 ~85 KB），让你在**单个游戏窗口**里随时拉上 **1～3 名 SpireNet 多人合作 AI 队友**一起打联机模式，也能在房主大厅里与真人好友混排！

- **超轻量复用**：直接复用主 Mod 的纯 .NET 9 推理引擎与联机合作模型 `COOP.snm`，零重复文件，主 Mod 升级棋力后自动同步变强。
- **单人开黑 & 好友混排通吃**：既可离线“1 真人 + 1～3 AI”，也可和真人好友混排（**仅房主需要安装本扩展**，好友无需安装即可加入）。
- **统一面板 & 手动指挥**：自动嵌入主 Mod 同一个原生尖塔风格 HUD，随时展开查看 AI 手牌/药水并点选指挥出牌。

![AI 魔王护封面](assets/cover.png){ width="360" }

[前往 Steam 创意工坊订阅 AI 魔王护](https://steamcommunity.com/sharedfiles/filedetails/?id=3865124550){ .md-button .md-button--primary }
[阅读 AI 队友使用指南](ai-teammate.md){ .md-button }
[实机介绍视频（B站）](https://www.bilibili.com/video/BV1zC2uzoEEx/){ .md-button }
[订阅前置主 Mod（AutoPlay）](https://steamcommunity.com/sharedfiles/filedetails/?id=3858623880){ .md-button }

!!! warning "开始前确认两件事"
    1. 游戏需切换到 **`public-beta` 分支（`v0.115.0` 或更新版本）**，详见[安装与准备](install.md)。
    2. 需**同时启用**主 Mod **AI 辅助与自动打牌（`Sts2AiAutoPlay >= 0.3.4`）** 与 **AI 魔王护（`Sts2AiTeammate`）**。

## 实机介绍视频

<div class="video-embed">
  <iframe src="https://player.bilibili.com/player.html?bvid=BV1zC2uzoEEx&amp;autoplay=0" title="《杀戮尖塔 2》开源 AI 助手 &amp; AI 队友实机演示" allowfullscreen loading="lazy" referrerpolicy="no-referrer-when-downgrade"></iframe>
</div>

如果上方播放器无法加载，可以直接前往 B 站观看：[《杀戮尖塔 2》开源 AI 助手 & AI 队友实机演示](https://www.bilibili.com/video/BV1zC2uzoEEx/)。

## 3 步快速开局

<div class="grid cards" markdown>

-   **① 订阅并启用两个 Mod**

    ---

    订阅 **AI 魔王护**（Steam 会自动提示连带订阅主 Mod），进游戏确认两个 Mod 均已开启。

    [安装与准备 →](install.md)

-   **② 多人联机 → 创建房间（主机）**

    ---

    主菜单点**多人联机 → 创建房间（主机）**，右上角会出现原生尖塔风格的 **AI 队友**面板。

    [详细大厅操作 →](ai-teammate.md)

-   **③ 点 `+ 添加 AI 队友` 开打**

    ---

    自由选角、改名、最多拉 3 位 AI 队友；局内按 ++f6++ 随时暂停/继续 AI 队友。

    [查看 HUD 与手动指挥 →](ai-teammate.md)

</div>

## 说明书目录

- **AI 魔王护专属指南**：[AI 队友使用指南](ai-teammate.md)（大厅添加、读档与 QuickSL、统一 HUD、手动指挥出牌、不抢遗物规则）
- **主 Mod 基础说明（复用于 AutoPlay）**：[安装与准备](install.md) · [第一局怎么用（按键与模式）](controls.md) · [看懂面板、角标与金圈](hud.md) · [看懂选牌与商店收益](win-rate-estimates.md) · [和朋友联机怎么用](coop.md)
- **参考与帮助**：[AI 实力参考](win-rates.md) · [常见问题与排查](faq.md) · [更新记录与致谢](changelog.md)
