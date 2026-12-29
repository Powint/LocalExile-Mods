# DivCardTrader

DivCardTrader automates redemption of complete Divination Card stacks through Lilly Roth's native Card Trade window and routes rewards to appropriate personal stash tabs.

## Behavior

- Redemption is started explicitly from the stash UI; opening a stash does not start automation.
- Only complete Divination Card stacks are withdrawn and redeemed. Partial stacks and unrelated items remain untouched.
- Rewards are routed in this order: currency tabs, matching specialized affinity tabs, then personal stash tabs whose visible names contain the configured fallback keyword (case-insensitive substring).
- An empty fallback keyword disables fallback routing. If no destination accepts a reward, processing stops safely and reports `Stashes are full.`.
- Lilly window control, stack validation, transfer sequencing and reward routing remain server-authoritative.

## Waypoint setting

Waypoint → Mods → DivCardTrader → **Fallback stash tab keyword**. Enter one word such as `DCT`. Every visible personal stash tab containing that text is eligible for the final fallback pass. Existing `fallbackStashTabName` values migrate to `fallbackStashTabKeyword`.

## Build and release

The project uses the official LocalExile mod build tooling and LECE 1.9.0 packages. Push a tag in the form `divcardtrader-vX.Y.Z` matching `mod.json`. GitHub Actions builds the server and native client halves and creates a **draft** release containing `divcardtrader-X.Y.Z.zip`. Test the package in-game, then publish the release manually.

To list the public repository in Waypoint's community catalogue, add the GitHub topic `localexile-mod` under the repository's About settings. You can also add the repository URL directly in Waypoint Browse.

## Project structure

- `Server/`: LocalExile Gateway/server mod project and source.
- `Client/`: LECE native-client project and UI lifecycle.
- `DivCardTraderMessages.cs`: shared client/server wire contract.
- `mod.json`, `settings.json`: mod manifest and Waypoint settings.
- `.github/workflows/release.yml`: build and draft-release automation.

## Version 0.2.72

Repository migration of the existing 0.2.71 implementation into the standard single-mod repository layout, with official build tooling, pinned SDK package references and automated release packaging. No intended change to card redemption or routing semantics. Compilation and in-game verification are performed by the GitHub Actions build and local test process; do not treat a source-only commit as a tested release.
