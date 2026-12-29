# Playing with AI Teammates

This chapter covers everything exclusive to **AI Teammate (`Sts2AiTeammate`)**: lobby setup, unified HUD controls, live manual hand/potion commanding, and player-first co-op rules.

---

## Lobby Setup, Characters & Custom Names

1. Open **Multiplayer → Host** from the main menu.
2. A Spire-styled **AI Teammates** panel appears in the top-right corner:
   - Click **`+ Add AI Teammate`** to add 1–3 AI bots (works offline for 1 Human + 1–3 AI, or mixed with real human friends).
   - Each bot row includes a **6-character dropdown** (Ironclad, Silent, Defect, Regent, Necrobinder, Fool) and an **editable name box** (automatically saved and reflected on in-run nameplates).
   - Remove any bot with one click; bots stay ready automatically.

!!! tip "Automatic Save & Load + QuickSL Compatibility"
    - **Seamless Rejoin (`LoadRunLobby`)**: Loading a multiplayer save with AI teammates automatically reconnects and readies all saved bots.
    - **`QuickSL` & `RitsuLib` Ready**: Built-in zero-dependency compatibility—bots auto-approve multiplayer **QuickSL** votes and pass all reload barriers immediately, and coexist cleanly with **RitsuLib** lobby checksums.

---

## Unified HUD & Toolbar

In a run, **AI Teammate** mounts directly at the bottom of `Sts2AiAutoPlay`'s HUD panel—no second floating window—automatically syncing language (all 10 game languages), theme, and Compact mode.

| Control | What It Does |
| --- | --- |
| **Pause / Resume (++f6++)** | Pause or resume all AI teammates anytime; ++f6++ toggles without conflicting with ++f7++–++f10++. |
| **Voting Mode** | Defaults to **Follow Human** (bots mirror your map & shared event votes; toggling back from Auto withdraws stale independent votes). Click to switch to **AI Auto**. |
| **Action Speed** | One action gap shared by all AI teammates, 7 presets (`0.10s`–`5.00s`, default `1.50s`), counted from the last resolved card (yours included), plus a ~2s pause at the start of each turn. **Left-click / right-click** steps forward or backward. |
| **Combat Cooperation** | Two modes:<br>— **Play Together**: Bots play alongside you with `CoopYieldGuard` yielding whenever the model wants you to act first;<br>— **Player First**: Bots wait until you finish your turn and click End Turn before playing out their hands. |

---

## Live Hand Inspection & Manual Commanding

Want to take direct control of a bot's key turn?

1. Click **`▸` / `▾`** next to any AI teammate's name to expand their live drawer (works in **both Expanded and Compact mode**).
2. Inside you'll see their live **Potions**, **Hand Cards**, and **End Turn** button:
   - Buttons marked with a gold **`★`** and percentage highlight the AI model's top recommendation.
   - Click any card or potion to order that bot to play it immediately; if targeting is required, an **inline target picker** (enemies or allies) pops up right below.

---

## Player-First Co-op Details

- **You go first**: In events, rest sites, shops, post-combat rewards and act-change votes, AI teammates wait until every living human player is done. Combat rewards start once you close your reward screen; the game has no "done shopping" signal, so in shops the bots act after you vote for the next map node.
- **Non-stealing treasure relic voting**: At shared treasure chests, AI teammates wait for human players to vote first and automatically avoid picking any relic already chosen by you or earlier teammates.
- **Campfire healing (Mend)**: At rest sites, AI bots evaluate team HP and use **Mend** to heal wounded teammates.
- **Act Boss progression**: After defeating an Act Boss and claiming rewards, AI bots automatically vote to move to the next act.

---

## Quick FAQ

??? question "Can I combine `FULL` auto-play with AI Teammate to watch 4 AI bots play?"
    Yes! Press ++f8++ to switch the main mod to `FULL` and watch a full 4-bot SpireNet squad climb the Spire together (100% A10 blind-eval win rate in 4P!).

??? question "Do my real friends need to install AI Teammate in a hybrid lobby?"
    **No.** AI teammates are driven locally on the host through vanilla multiplayer messages—your friends can join normally and see all bot plays, votes, and animations without installing `Sts2AiTeammate`.

??? question "Why don't I see the AI Teammates panel in the lobby?"
    Check that: (1) both `Sts2AiAutoPlay >= 0.3.4` and `Sts2AiTeammate` are enabled in game settings, and (2) you opened **Multiplayer → Host** (only the host can manage AI teammates).
