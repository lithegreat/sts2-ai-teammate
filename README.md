# STS2 AI Teammate (`Sts2AiTeammate`)

[![Steam Workshop Subscribers](https://img.shields.io/steam/subscriptions/3865124550?style=flat-square&logo=steam&label=subscribers)](https://steamcommunity.com/sharedfiles/filedetails/?id=3865124550)
[![Steam Workshop Favorites](https://img.shields.io/steam/favorites/3865124550?style=flat-square&logo=steam&label=favorites)](https://steamcommunity.com/sharedfiles/filedetails/?id=3865124550)
[![Steam Workshop Views](https://img.shields.io/steam/views/3865124550?style=flat-square&logo=steam&label=views)](https://steamcommunity.com/sharedfiles/filedetails/?id=3865124550)

[中文说明](README.zh-CN.md)

Play **Slay the Spire 2** multiplayer co-op with **1–3 SpireNet AI teammates** inside a single game window — or mix AI bots with real human friends in your Steam / ENet host lobby!

Designed as a **lightweight add-on (~100 KB)** for [STS2 AI Helper & Auto-Play (`Sts2AiAutoPlay`)](https://github.com/lithegreat/sts2-ai): it declares `Sts2AiAutoPlay` as a prerequisite mod and directly reuses its pure-.NET 9 inference DLLs (`Sts2Rl.Inference.dll`, `Sts2Rl.SpireObs.dll`), vocabulary, and `COOP.snm` multiplayer weights with **zero duplicate DLLs or model files**.

## Prerequisites

- **STS2 AI Helper & Auto-Play (`Sts2AiAutoPlay >= 0.3.5`)** installed and enabled. Both mods share the in-memory `COOP.snm` instance via `SharedSnmModelCache` and per-run public draw-pile tracking via `RunContext`, and `Sts2AiTeammate` automatically uses the latest co-op model whenever `Sts2AiAutoPlay` updates.
- 📖 **Player Guide**: https://lithegreat.github.io/sts2-ai-teammate/en/
- 🧩 **Cross-Mod Compatibility Architecture & Verification**: [third_party/sts2-ai-core/docs/CROSS_MOD_COMPAT.md](third_party/sts2-ai-core/docs/CROSS_MOD_COMPAT.md)

## Features

- **In-Lobby AI Teammate Controls & Custom Names (`StartRunLobby`)**: Open **Multiplayer → Host** and add 1–3 AI teammates directly from the top-right Spire-styled panel, pick any of the 6 characters via dropdown, customize each bot's display name (persisted automatically), or remove bots at any time. Works offline for **1 Human + 1–3 AI** in a single window as well as hybrid lobbies (**2 Humans + 1–2 AI**).
- **Seamless Save & Load + QuickSL Compatibility (`LoadRunLobby`)**: Loading a multiplayer save with AI teammates automatically reconnects and readies all saved bots; includes zero-dependency runtime compatibility with **QuickSL** multiplayer fast save/load so AI bots auto-approve and clear reload barriers immediately.
- **Full Co-op Lockstep Coverage**: AI teammates independently handle Combat (cards, potions, end turn, mid-combat card selection), Rewards, Treasure chests & **non-stealing shared relic voting** (waits for human pick first and avoids conflicts), Rest sites (including **Mend** to heal you!), Shops, Events (shared & non-shared), Act Boss next-act voting, and Map voting through vanilla `INetMessage` synchronization.
- **Unified HUD Integration & Player-First Controls**:
  - Mounts directly inside `Sts2AiAutoPlay`'s native `HudStyle.Spire` panel (single unified HUD with Compact mode sync and full 10-language localization).
  - **Live Hand & Potion Commanding**: Inspect each AI teammate's live hand cards and potions in the HUD and click to manually order cards/potions (with inline target picker and gold `★` AI recommendation badges).
  - **Voting Mode**: Defaults to **Follow Human** (mirrors your map & shared event votes and withdraws stale independent votes on toggle) with 1-click switch to **AI Auto**.
  - **Combat Cooperation & Pacing**: Integrates `CoopYieldGuard` with 2 cooperation modes (**Play Together / Player First**). All AI teammates share one action gap (default `1.50s`, `0.10s–5.00s`) and pause ~2s at the start of each turn. In events, rest sites, shops, rewards and act-change votes they act after the human players.
  - **Hotkey**: `F6` Pause/Resume AI teammates (zero overlap with `Sts2AiAutoPlay`'s `F7–F10`).
- **Steam Workshop Compliant**: Pure managed C#, all asset/settings I/O routed through `ModStorage`, verified by `Sts2Rl.PeAudit`.

## Building & Packaging

```bash
git clone --recursive https://github.com/lithegreat/sts2-ai-teammate.git
cd sts2-ai-teammate

# Run unit tests (no game DLLs required)
dotnet run --project tests/Sts2AiTeammate.Tests/Sts2AiTeammate.Tests.csproj -c Release

# Verify cross-mod compatibility with Sts2AiAutoPlay & sts2-ai-core
python3 third_party/sts2-ai-core/scripts/check_cross_mod_compat.py

# Build lightweight add-on, generate Windows installer, and run cross-mod + PE compliance audit
python3 scripts/package_mod.py --game-dir <path-to-Slay-the-Spire-2>
```

## License & Attribution

- Repository code: GPL-3.0-or-later ([LICENSE](LICENSE)).
- Shared core & SpireNet / spire-advisor / SpireNet-Universal attribution: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
