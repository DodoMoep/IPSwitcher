# Sicherung und Wiederherstellung

## Inhalt einer Sicherung

Vor jeder Änderung der IP- oder DNS-Konfiguration wird der Ist-Zustand des betroffenen Interfaces gespeichert:

- IPv4: DHCP-Status, konfigurierte Adressen, Gateways mit Metrik, Interface-Metrik
- IPv6: DHCP-Status, Adressen mit Herkunft, Gateways, Interface-Metrik
- DNS: statische Server je Adressfamilie, Suffix, Registrierung
- persistente statische Routen des Interfaces
- Identität des Interfaces, Zeitpunkt, Anlass, Profilname

Ablage: `%LOCALAPPDATA%\IPSwitcher\backups\`, eine Datei je Sicherung. Die neuesten 200 bleiben erhalten.

## Stufe 1: Fehler während der Änderung (Phase 1)

Schlägt ein Schritt fehl oder stimmt der geprüfte Zustand nicht, stellt der Helper den gesicherten Zustand sofort
selbst wieder her. Das gilt auch, wenn die App inzwischen beendet wurde. Das Ergebnis unterscheidet:

| Ergebnis | Bedeutung |
|---|---|
| `Succeeded` | Zielzustand erreicht und überprüft |
| `FailedNothingChanged` | Abbruch vor der ersten Änderung |
| `FailedRolledBack` | Änderung fehlgeschlagen, vorheriger Zustand wiederhergestellt und überprüft |
| `FailedRollbackIncomplete` | Auch die Wiederherstellung schlug fehl; manueller Eingriff nötig |

## Stufe 2: Automatischer Rollback ohne Bestätigung (Phase 2)

Einschaltbar in den Einstellungen, je Profil und bei jedem Anwenden. Bei einer möglichen Remotedesktopverbindung ist die
Option immer vorausgewählt.

1. Nach erfolgreichem Anwenden bleibt der Helper aktiv, meldet `confirmationRequired` und misst die Zeit (10 bis 300 Sekunden).
2. Die App zeigt den Countdown und sendet bei „Behalten“ oder „Jetzt zurücksetzen“ die Nachricht `changeConfirmation`.
3. Läuft die Zeit ab **oder bricht die Verbindung ab**, stellt der Helper den gesicherten Zustand wieder her.

| Ergebnis | Bedeutung |
|---|---|
| `RevertedOnRequest` | Benutzer hat zurückgesetzt |
| `RevertedUnconfirmed` | Keine Bestätigung erhalten |

Der Countdown liegt im Helper, deshalb wirkt der Rollback auch bei einem Absturz der App, und zwar sofort.

### Absturz des Helpers oder Neustart von Windows

Die App schreibt vor der Änderung einen Vermerk mit der ID der Sicherung nach `pending.json` und löscht ihn, sobald das
Ergebnis feststeht. Findet sie beim Start einen Vermerk und weicht der Zustand von der Sicherung ab, bietet sie die
Wiederherstellung an. Das ursprünglich vorgesehene Journal unter `%ProgramData%` entfällt: Der Helper müsste dafür
Dateien schreiben. Grenze: In diesem Fall wird nicht automatisch, sondern erst nach Rückfrage zurückgesetzt.

## Stufe 3: Manuelle Wiederherstellung

Der Bereich „Verlauf“ zeigt jede Änderung mit vorheriger und neuer Konfiguration, Ergebnis und Fehlern. Beide Zustände
lassen sich wiederherstellen. Vorher wird erneut gesichert, eine Wiederherstellung ist also selbst umkehrbar.

- Verlaufseinträge liegen unter `history\`, die neuesten 500 bleiben erhalten.
- Eine Sicherung ohne Verlaufseintrag gehört zu einer Änderung, die nie zurückgemeldet hat. Sie erscheint mit „Ergebnis unbekannt“.
- Sicherungen aus Phase 1 enthalten nicht, welche IPv6-Gateways manuell waren. Bei ihnen bleibt IPv6 unverändert.
