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

## Stufe 2: Manuelle Wiederherstellung (Phase 1)

Im Bereich „Sicherungen“ lässt sich jede Sicherung ansehen und anwenden. Vor einer Wiederherstellung wird erneut
gesichert, sie ist also selbst umkehrbar. In Phase 1 werden IPv4, DNS und fehlende Routen zurückgesetzt.
IPv6-Adressen werden gesichert, aber nicht zurückgeschrieben, weil Phase 1 sie auch nie verändert.

## Stufe 3: Automatischer Rollback mit Bestätigung (Phase 2, Konzept)

1. Nach erfolgreichem Anwenden bleibt der Helper aktiv und startet einen Countdown (Standard 30 Sekunden).
2. Die App zeigt den Countdown und sendet bei Klick auf „Behalten“ die Nachricht `confirm`.
3. Läuft die Zeit ab **oder bricht die Pipe ab**, stellt der Helper den gesicherten Zustand wieder her.

Der Countdown liegt im Helper, deshalb wirkt der Rollback auch bei einem Absturz der App.

Offen für Phase 2: Absturz des Helpers oder Neustart während des Countdowns. Vorgesehen ist ein Journal unter
`%ProgramData%\IPSwitcher\pending\`, beschreibbar nur für Administratoren. Beim nächsten Start erkennt die App einen
offenen Eintrag und bietet die Wiederherstellung an. Eine geplante Aufgabe wäre die vollautomatische Variante; sie
hinterlässt aber eine dauerhafte Systemänderung und soll nur bei echtem Bedarf kommen.
