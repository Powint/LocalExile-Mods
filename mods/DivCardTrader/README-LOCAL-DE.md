# DivCardTrader

DivCardTrader löst vollständige Divinationskarten-Stapel über Lilly Roths natives Kartenhandelsfenster ein und verteilt die Belohnungen auf passende persönliche Truhenfächer.

## Verhalten

- Der Vorgang wird ausdrücklich über die Schaltfläche in der Truhen-UI gestartet. Das Öffnen einer Truhe startet keine Automatik.
- Nur vollständige Divinationskarten-Stapel werden entnommen und eingelöst. Unvollständige Stapel und andere Gegenstände bleiben unangetastet.
- Belohnungen werden in dieser Reihenfolge verteilt: Währungsfächer, passende Affinitätsfächer und danach persönliche Truhenfächer, deren sichtbarer Name das konfigurierte Fallback-Schlüsselwort enthält (Groß-/Kleinschreibung egal).
- Ein leeres Fallback-Schlüsselwort deaktiviert diese Route. Wenn kein Ziel die Belohnung aufnehmen kann, stoppt die Verarbeitung sicher mit `Stashes are full.`.

## Waypoint-Einstellung

Waypoint → Mods → DivCardTrader → **Fallback stash tab keyword**. Ein Wort wie `DCT` eintragen. Jedes sichtbare persönliche Truhenfach, dessen Name diesen Text enthält, kommt für den letzten Verteilungsschritt infrage. Gespeicherte Werte aus `fallbackStashTabName` werden nach `fallbackStashTabKeyword` migriert.

## Build und Release

Das Projekt verwendet die offiziellen LocalExile-Buildwerkzeuge und die LECE-1.9.0-Pakete. Einen Tag im Format `divcardtrader-vX.Y.Z` erstellen, der mit der Version in `mod.json` übereinstimmt. GitHub Actions baut Server- und Clientteil und erstellt einen **Entwurfs-Release** mit `divcardtrader-X.Y.Z.zip`. Das Paket im Spiel testen und den Release anschließend manuell veröffentlichen.

Für die Aufnahme in den Community-Katalog von Waypoint das GitHub-Topic `localexile-mod` unter About hinzufügen. Alternativ lässt sich die Repository-URL direkt in Waypoints Browse-Bereich hinzufügen.
