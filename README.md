# LocalExile-Mods

A community mod repository for [LocalExile](https://github.com/LocalExile/LocalExile), Path of Exile 1 local gameplay, Waypoint and LECE.

> [!CAUTION]
> Path of Exile is a registered trademark and the intellectual property of Grinding Gear Games. This repository is an independent community project and is not affiliated with, endorsed by, or sponsored by Grinding Gear Games or LocalExile. It does not claim ownership of game assets or trademarks.

## Add this repository in Waypoint

1. Open **Waypoint → Mods → Browse**.
2. Open the repository menu and choose **Add repository**.
3. Enter the repository URL:
   `https://github.com/Powint/LocalExile-Mods`
4. Confirm the third-party repository warning.
5. Find **DivCardTrader**, install it and enable it.

Waypoint reads the root `mods.json` index. Each mod lives in its own folder under `mods/<mod-folder>/`. Releases are packaged as individual mod ZIP files, so multiple mods can share this repository.

## Mods

| Mod | ID | Version | Description |
|---|---|---:|---|
| [DivCardTrader](mods/DivCardTrader/) | `divcardtrader` | `1.0.0` | Automates complete Divination Card stack redemption through Lilly Roth and routes rewards to personal stash tabs. |

## Requirements

- LocalExile with a compatible Gateway build.
- Waypoint for browsing, installing and configuring mods.
- LocalExile Client Extender (LECE) for the DivCardTrader native UI.
- Path of Exile 1 client build supported by the mod manifest.

## Repository layout

```
mods.json
mods/
  DivCardTrader/
    mod.json
    README.md
    settings.json
    Server/
    Client/
    payload/
.github/
  workflows/
```

See [DivCardTrader documentation](mods/DivCardTrader/README.md) for features, configuration and usage. Contribution guidance is in [CONTRIBUTING.md](CONTRIBUTING.md).

## Releases

Each mod is versioned independently. DivCardTrader release tags use `divcardtrader-vX.Y.Z`, with the tag matching `mods/DivCardTrader/mod.json`. GitHub Actions builds both the Gateway and native-client halves and validates the package before a release is published.

## Compatibility

The `compatibleClientVersions` field in each mod manifest is the source of compatibility metadata shown by Waypoint. Add a LocalExile version only after the mod has been checked against that version.

## License

No license has been selected for this repository yet. Until a license is added, do not assume that the source code may be redistributed, modified or used under an open-source license.
