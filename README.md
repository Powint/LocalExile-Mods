# DivCardTrader

> [!CAUTION]
> Path of Exile is a registered trademark and the intellectual property of Grinding Gear Games. DivCardTrader is an independent community project and is not affiliated with, endorsed by, or sponsored by Grinding Gear Games or LocalExile. It does not claim ownership of any game assets or trademarks.

DivCardTrader automates the redemption of complete Divination Card stacks through Lilly Roth's native Card Trade interface in **Path of Exile 1 running on LocalExile**. Rewards are routed into appropriate personal stash tabs.

## Features

- Opens and closes Lilly Roth's native Divination Card Trade window.
- Starts and stops card redemption explicitly; opening a stash or Lilly's window does not start automation.
- Withdraws and redeems only complete Divination Card stacks. Partial stacks and unrelated items are left untouched.
- Routes rewards in this order: Currency tabs, matching specialized affinity tabs, then personal stash tabs matching the configured fallback keyword.
- Supports a Waypoint setting for the fallback stash-tab keyword.
- Provides an in-game control window for Card Trade, Start Trade, Stop Trade and Close.

## Requirements

- LocalExile with a compatible Gateway/server build.
- Waypoint for mod installation and configuration.
- A compatible Path of Exile 1 client and LocalExile Client Extender (LECE).
- Supported client builds and LECE SDK range are declared in [mod.json](mods/divcardtrader/mod.json).

DivCardTrader contains both a Gateway/server half and a native client half. Both are required.

## Installation

Install DivCardTrader through **Waypoint**. In Waypoint, open Browse and add this repository URL if it is not already present:

```
https://github.com/Powint/DivCardTrader
```

Find DivCardTrader, install it, and enable it. Restart or reload the LocalExile setup as required by Waypoint.

## Configuration

Open **Waypoint → Mods → DivCardTrader** and set **Fallback stash tab keyword**.

For example, entering `DCT` makes every visible personal stash tab whose name contains `DCT` eligible for the final fallback routing pass. Matching is case-insensitive. Leave the field empty to disable fallback routing.

Older `fallbackStashTabName` values are migrated to `fallbackStashTabKeyword`.

## Using the mod

1. Open a personal stash and select a Divination tab.
2. Use the DivCardTrader stash button to open its control window.
3. Select **CARD TRADE** to open Lilly's native Card Trade interface.
4. Press **START TRADE** to begin automated redemption and reward routing.
5. Press **STOP TRADE** to stop further processing. Use **CLOSE** or the window's close control to dismiss the mod window.

Only complete stacks are redeemed. If no destination can accept a reward, processing stops rather than discarding the item.

## Releases

Published releases contain a Waypoint-installable ZIP package. GitHub Actions builds and validates the server and native client assemblies. Release tags use this format:

```
divcardtrader-vX.Y.Z
```

The tag version must match `version` in `mods/divcardtrader/mod.json`. See [Build and release workflow](.github/workflows/release.yml).

## Development

The repository is a single-mod source project:

- `mods/divcardtrader/Server/` — LocalExile Gateway/server implementation.
- `mods/divcardtrader/Client/` — LECE native-client implementation and UI.
- `mods/divcardtrader/DivCardTraderMessages.cs` — shared client/server message contract.
- `mods/divcardtrader/mod.json` and `settings.json` — mod manifest and Waypoint settings.
- `.github/workflows/` — build/release and Waypoint catalogue validation.

See [CONTRIBUTING.md](CONTRIBUTING.md) before opening an issue or pull request.

## Project status

DivCardTrader is an independently maintained community mod. Compatibility can change with LocalExile, Waypoint, LECE and Path of Exile client updates. Check the latest release notes before reporting a compatibility problem.

## License

No license has been selected for this repository yet. Until a license is added, do not assume that the source code may be redistributed, modified or used under an open-source license.
