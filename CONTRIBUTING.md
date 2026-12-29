# Contributing to DivCardTrader

Bug reports, reproducible gameplay findings and focused pull requests are welcome.

## Before opening an issue

- Check whether the problem has already been reported.
- Include the DivCardTrader version, LocalExile version, Waypoint version, LECE version and game client build.
- For gameplay or UI issues, include clear reproduction steps and screenshots where useful.
- Attach relevant LocalExile Gateway and client logs. Remove account names, tokens and other private information before uploading logs.

## Pull requests

- Keep changes focused and explain the user-visible effect.
- Preserve the separation between the Gateway/server half and native client half.
- Keep the version in `mods/divcardtrader/mod.json` and the matching Waypoint catalogue entry in `mods.json` synchronized whenever the mod release version changes.
- Do not commit generated `bin/`, `obj/` or build artifacts.
- Include the result of the GitHub Actions build and catalogue validation in your PR description.
- Gameplay, inventory-transfer and timing changes should include in-game verification details. A successful compilation alone is not proof of correct behavior.

## Build and release

The GitHub Actions workflow uses the official LocalExile mod build tooling, LocalExile source and the pinned LECE client SDK package to build both mod halves and package the release. Normal pushes and pull requests run validation/build checks. Release tags follow `divcardtrader-vX.Y.Z` and must match `mods/divcardtrader/mod.json`.

Do not publish a release until the resulting ZIP has been installed and tested through Waypoint.
