# DivCardTrader 0.2.72

DivCardTrader löst vollständige Divinationskarten-Stapel über Lilly Roths natives Kartenhandelsfenster ein und verteilt die Belohnungen auf passende persönliche Truhenfächer.

## Verhalten
- Manueller Start über die Truhen-UI; das Öffnen einer Truhe startet keine Automatik.
- Nur vollständige Divinationskarten-Stapel werden entnommen und eingelöst. Unvollständige Stapel und andere Gegenstände bleiben unangetastet.
- Verteilungsreihenfolge: Währungsfächer, passende Affinitätsfächer und danach persönliche Truhenfächer, deren sichtbarer Name das Fallback-Schlüsselwort enthält (Groß-/Kleinschreibung egal).
- Ein leeres Fallback-Schlüsselwort deaktiviert diese Route. Wenn kein Ziel die Belohnung aufnehmen kann, stoppt die Verarbeitung sicher mit `Stashes are full.`.

## Waypoint-Einstellung
Waypoint → Mods → DivCardTrader → **Fallback stash tab keyword**. Ein Wort wie `DCT` eintragen. Jedes sichtbare persönliche Truhenfach, dessen Name diesen Text enthält, kommt für den letzten Verteilungsschritt infrage. Gespeicherte Werte aus `fallbackStashTabName` werden nach `fallbackStashTabKeyword` migriert.

## Build-Status
Diese Repository-Migration basiert auf dem letzten Paket 0.2.71. Dieser erste Repository-Commit enthält Gerüst und Metadaten; Kompilierung und ein Waypoint-installierbares Binärpaket benötigen die LocalExile-Serverassemblies und das LECE Client SDK.
