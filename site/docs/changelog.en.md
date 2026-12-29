# Updates & Credits

## v0.2.0-rc.1 (2026-12-29, Preview)

- **Synced Card & Relic Blacklist**: AI teammates automatically share the same card/relic blacklist and scope settings configured in `Sts2AiAutoPlay >= 0.4.0-rc.1`, applying changes live on the next frame.
- **Non-Stealing Priority on Co-op Chests**: In multiplayer treasure votes, avoiding human teammates' chosen relics takes precedence over soft blacklist bans so bots never contest a human pick.

## v0.1.2-rc.1 (2026-12-29, Preview)

- **Major frame-drop & stutter fix**: Moved all AI teammate neural-network inference to background threads with per-bot caching and 150ms throttling, eliminating per-frame main-thread blocking and disk probes; collapsed HUD panels/cards now skip hand/potion recommendation scans.
- **Slower AI pacing**: All AI teammates share one action gap (default 1.5s, adjustable 0.10s–5s) with a ~2s pause at the start of each turn.
- **Humans act first**: In events, rest sites, shops, post-combat rewards and act-change votes, AI teammates wait until every living human player is done.

## v0.1.1-rc.3 (2026-12-29, Preview)

- **Shared In-Memory Model Cache & Faster Readiness**: Shares the loaded `COOP.snm` instance directly with `Sts2AiAutoPlay >= 0.3.5-rc.1` via `SharedSnmModelCache` and lazy `.snm` header probing, avoiding duplicate weight loads and lowering memory usage.
- **Shared Run Knowledge & HUD Teardown**: Shares fair `DrawPileKnowledge` across both mods within the same run and clears Godot control references on `TreeExiting` to prevent stale-node errors across scene transitions.
- **Runtime API Version Guard**: Validates `CoreApiVersion` v1.1 at startup (requires updating `Sts2AiAutoPlay >= 0.3.5-rc.1`).

## v0.1.1-rc.2 (2026-12-28, Preview)

- **Offline Multiplayer Hosting Support**: Automatically activates a socketless local multiplayer host when Steam is in Offline Mode, Steam lobby creation fails/times out, or ENet port binding fails (preserves native SteamID64 for online/offline save compatibility and hides the offline invite button).
- **Fix Lobby Stuck on "Waiting for Other Players"**: Bot admission now emits an official `LobbyPlayerSetReadyMessage` and starts immediately if everyone is ready; added `StartRunLobby`/`LoadRunLobby` `SetReady` pre-guards to clear stale bot connecting entries, enforce readiness, and log wait diagnostics.

## v0.1.1-rc.1 (2026-12-28, Preview)

- **Hybrid Co-op Coordination**: Combat turn-end waiting and non-stealing treasure relic voting now cover **all alive human players** in mixed lobbies (Host + remote friends + AI bots).
- **Host/Client Isolation & Clean Teardown**: Clients with this add-on installed no longer trigger host-only synchronization or remote choice hooks; virtual bridge and room choice caches now reset cleanly on run exit or load-lobby cancel.
- **Inference Stability & Command Validation**: Wired per-bot `SpireNetCycleGuard` loop protection, fixed per-frame reward re-inference when skipping full-belt potion rewards, enriched combat `★` recommendation cache keys with powers and teammate state, hardened manual potion command checks, and improved model load fallback/backoff.

## v0.1.0 (2026-12-28)

- Initial stable release: add **1–3 SpireNet co-op AI teammates** in a single game window (offline 1 Human + 1–3 AI or hybrid host lobbies with real friends) as a lightweight (~85 KB) add-on for [AI Helper & Auto-Play (`Sts2AiAutoPlay >= 0.3.4`)](https://steamcommunity.com/sharedfiles/filedetails/?id=3858623880) with zero duplicate DLLs or weights.
- In-lobby bot management with 6-character dropdown, editable persisted bot names, seamless `LoadRunLobby` auto-rejoin, and runtime compatibility with `RitsuLib` and `QuickSL` multiplayer fast save/load.
- Mounts inside `Sts2AiAutoPlay`'s unified Spire HUD with full 10-language i18n, live AI hand/potion inspection & manual commanding (inline target picker + gold `★` AI recommendation badges), `CoopYieldGuard` combat pacing, Follow Human / AI Auto voting toggle, non-stealing treasure relic voting, campfire Mend healing, and Act Boss next-act voting.

## Credits

- Powered by [STS2 AI Helper & Auto-Play (`sts2-ai`)](https://github.com/lithegreat/sts2-ai) and the shared core [sts2-ai-core](https://github.com/lithegreat/sts2-ai-core).
- Observation and inference foundations derive from [SpireNet](https://github.com/YuuLuo/spirenet) and [spire-advisor](https://github.com/YuuLuo/spire-advisor) by YuuLuo (MIT License); co-op weights are fine-tuned from [SpireNet-Universal](https://github.com/plebrother/spirenet-universal) by plebrother (MIT License).
- Open source under [GPL-3.0-or-later](https://github.com/lithegreat/sts2-ai-teammate/blob/main/LICENSE). Game assets belong to the owners of Slay the Spire 2.

If this add-on made your co-op runs more fun, consider giving it a thumbs up on the [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3865124550)!
