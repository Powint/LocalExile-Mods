# DivCardTrader 0.2.72

DivCardTrader automates redemption of complete Divination Card stacks through Lilly Roth's native Card Trade window and routes rewards to appropriate personal stash tabs.

## Behavior
- Explicit manual start from the stash UI; opening a stash does not start automation.
- Only complete Divination Card stacks are withdrawn and redeemed. Partial stacks and unrelated items remain untouched.
- Reward routing order: currency tabs, matching specialized affinity tabs, then personal stash tabs whose visible names contain the configured fallback keyword (case-insensitive substring).
- An empty fallback keyword disables fallback routing. If no destination accepts a reward, processing stops safely and reports `Stashes are full.`.
- Lilly window control, stack validation, transfer sequencing and reward routing remain server-authoritative.

## Waypoint setting
Waypoint → Mods → DivCardTrader → **Fallback stash tab keyword**. Enter one word such as `DCT`. Every visible personal stash tab containing that text is eligible for the final fallback pass. Existing `fallbackStashTabName` values migrate to `fallbackStashTabKeyword`.

## Layout
- `Server/`: LocalExile Gateway/server mod.
- `Client/`: Native client assembly.
- `DivCardTraderMessages.cs`: shared client/server wire contract.
- `mod.json`, `settings.json`: mod manifest and Waypoint settings.
- `.github/workflows/release.yml`: CI validation and tagged source release.

## Build status
This repository migration is being staged from the last 0.2.71 package. The current commit contains project scaffolding and metadata; server/client compilation and a Waypoint-ready binary package require the LocalExile server assemblies and LECE client SDK and must be run in an environment that has those dependencies.
