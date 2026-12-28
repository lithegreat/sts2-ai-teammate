# STS2 AI Teammate (`Sts2AiTeammate`)

[中文说明](README.zh-CN.md)

Play **Slay the Spire 2** multiplayer co-op with **1–3 SpireNet AI teammates** inside a single game window — or mix AI bots with real human friends in your Steam / ENet host lobby!

Designed as a **lightweight add-on (~100 KB)** for [STS2 AI Helper & Auto-Play (`Sts2AiAutoPlay`)](https://github.com/lithegreat/sts2-ai): it declares `Sts2AiAutoPlay` as a prerequisite mod and directly reuses its pure-.NET 9 inference DLLs (`Sts2Rl.Inference.dll`, `Sts2Rl.SpireObs.dll`), vocabulary, and `COOP.snm` multiplayer weights with **zero duplicate DLLs or model files**.

## Prerequisites

- **STS2 AI Helper & Auto-Play (`Sts2AiAutoPlay >= 0.3.4-rc.2`)** installed and enabled. Whenever `Sts2AiAutoPlay` updates its `COOP.snm` co-op model, `Sts2AiTeammate` automatically uses the latest weights!

## Features

- **In-Lobby AI Teammate Controls (`StartRunLobby`)**: Open **Multiplayer → Host** and add 1–3 AI teammates directly from the top-right Spire-styled panel, switch each bot's character (Ironclad / Silent / Defect / Regent / Necrobinder / Fool), or remove them at any time. Works for **1 Human + 1–3 AI** offline in one window as well as hybrid lobbies (**2 Humans + 1–2 AI**).
- **Seamless Save & Load (`LoadRunLobby`)**: Loading a multiplayer save with AI teammates automatically reconnects and readies all saved bots.
- **Full Co-op Lockstep Coverage**: AI teammates independently handle Combat (cards, potions, end turn, mid-combat card selection), Rewards, Treasure chests & shared relic voting, Rest sites (including **Mend** to heal you!), Shops, Events (shared & non-shared), and Map voting through vanilla `INetMessage` synchronization.
- **Player-First Controls & Authentic STS2 HUD**:
  - Reuses `sts2-ai`'s native `HudStyle.Spire` parchment ribbon & torn-edge panel art (`HudTheme` from `sts2-ai-core`).
  - **Voting Mode**: Defaults to **Follow Human** (mirrors your map & shared event votes) with 1-click toggle to **AI Auto**.
  - **Combat Pacing & Cooperation**: Natural 400ms default pacing (120ms / 400ms / 800ms) plus 3 co-op modes (`Free` / `Wait End` / `You 1st`).
  - **Hotkeys**: `F6` Pause/Resume AI teammates · `F11` Collapse/Expand HUD (zero overlap with `Sts2AiAutoPlay`'s `F7–F10`).
- **Steam Workshop Compliant**: Pure managed C#, all asset/settings I/O routed through `ModStorage`, verified by `Sts2Rl.PeAudit`.

## Building & Packaging

```bash
git clone --recursive https://github.com/lithegreat/sts2-ai-teammate.git
cd sts2-ai-teammate

# Run unit tests (no game DLLs required)
dotnet run --project tests/Sts2AiTeammate.Tests/Sts2AiTeammate.Tests.csproj -c Release

# Build lightweight add-on, generate Windows installer, and run PE compliance audit
python3 scripts/package_mod.py --game-dir <path-to-Slay-the-Spire-2>
```

## License & Attribution

- Repository code: GPL-3.0-or-later ([LICENSE](LICENSE)).
- Shared core & SpireNet / spire-advisor / SpireNet-Universal attribution: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
