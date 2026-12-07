# Sicherheitskonzept

## Grundsätze

- `IPSwitcher.exe` läuft mit normalen Benutzerrechten. Alles Lesen funktioniert ohne Erhöhung.
- Nur `IPSwitcher.ElevatedHelper.exe` verlangt Administratorrechte, jeweils für **eine** Operation.
- Der Helper kennt eine feste Liste typisierter Operationen. Er startet keine Prozesse, führt keine Skripte aus
  und nimmt keine Befehle, Pfade oder Klassennamen entgegen.
- Keine Telemetrie. Netzwerkverbindungen entstehen nur durch die Werkzeuge, wenn der Benutzer sie startet.

## Operationen des Helpers

| Anforderung | Parameter |
|---|---|
| `applyConfiguration` | Interface-GUID, Zielzustand (Adressen, Gateways, Metrik, DNS, anzulegende und zu entfernende Routen), Bestätigungszeit |
| `setAdapterState` | Interface-GUID, ein/aus |
| `renameAdapter` | Interface-GUID, neuer Name |
| `renewDhcpLease` | Interface-GUID |

Wiederherstellen ist `applyConfiguration` mit dem gesicherten Zustand als Ziel.

## Ablauf

```
IPSwitcher.exe                                   ElevatedHelper
  Pipe mit Zufallsnamen öffnen
  Helper über UAC starten (Pipe-Name, PID) ────►  Argumente prüfen, verbinden
  Prozess-ID des Clients prüfen                   Prozess-ID und Programmpfad des Servers prüfen
  Anforderung senden ──────────────────────────►  erneut vollständig validieren
                      ◄────────────────────────   Sicherung (Ist-Zustand)
  Sicherung auf Datenträger schreiben
  Bestätigung ─────────────────────────────────►  anwenden, prüfen, ggf. zurücksetzen
                      ◄────────────────────────   Ergebnis
                                                  Prozessende
```

Mit Bestätigungszeit wartet der Helper nach dem Anwenden auf `changeConfirmation` und setzt sonst zurück, siehe
[RECOVERY.md](RECOVERY.md). Nur in diesem Fall läuft er bis zu fünf Minuten weiter. Er nimmt dabei ausschließlich diese
eine Nachricht an.

## Maßnahmen

| Risiko | Maßnahme |
|---|---|
| Fremder Prozess gibt sich als Helper oder App aus | Zufälliger Pipe-Name, nur eine Instanz, gegenseitige Prüfung der Prozess-ID, Pfadprüfung auf `IPSwitcher.exe` im selben Verzeichnis |
| Zugriff anderer Benutzer oder über das Netzwerk | Pipe-Berechtigung nur für den Benutzer und Administratoren, Netzwerkanmeldungen ausdrücklich verweigert |
| App übernimmt die Identität des Helpers | Helper verbindet sich mit Stufe „Identification“, Impersonation ist nicht möglich |
| Manipulierte oder fehlerhafte Anforderung | Geschlossene Menge von Nachrichtentypen, unbekannte Felder werden abgelehnt, Größenlimit, vollständige Validierung im Helper |
| Einschleusen von Befehlen | Es gibt keinen Befehlstext. Werte gehen als typisierte Parameter an CIM bzw. iphlpapi |
| Erhöhter Schreibzugriff auf Benutzerverzeichnisse | Der Helper schreibt keine Dateien |
| Manipulierte Importdatei | Reine Daten mit fester Kennung und Größenlimit; jedes Profil wird wie eine Eingabe geprüft, ungültige werden ausgelassen |
| Manipulierte DNS-Antwort | Längen und Verweise werden geprüft, Steuerzeichen ersetzt; Antworten anderer Absender verwirft Windows |
| Hängender Helper | Zeitlimits für Verbindung und jede erwartete Nachricht |

Die Pipe-Berechtigung schließt Administratoren ein, weil in Firmenumgebungen oft ein *anderes*
Administratorkonto im UAC-Dialog angegeben wird. Der Helper läuft dann unter diesem Konto.

## Grenzen

- Schadsoftware, die bereits unter demselben Benutzer läuft, kann die App selbst manipulieren. Der UAC-Dialog und
  die Validierung begrenzen den Schaden auf Netzwerkeinstellungen.
- Die Pfadprüfung ist nur so stark wie der Schutz des Installationsverzeichnisses. Unter `C:\Program Files` ist er
  gegeben. Ein benutzerbeschreibbares Verzeichnis (portabler Modus) schützt nicht vor dem Austausch der Dateien.
- Ohne Codesignatur zeigt UAC „Unbekannter Herausgeber“. Die Signierung wird in Phase 4 vorbereitet.

## Gespeicherte Daten

Profile, Sicherungen und Protokolle liegen unverschlüsselt unter `%LOCALAPPDATA%\IPSwitcher\`. Sie enthalten IP- und
MAC-Adressen und damit gegebenenfalls Informationen über Kundennetze, aber keine Zugangsdaten. Exportdateien enthalten dieselben Angaben, einschließlich des bevorzugten Interfaces.

Der Autostart ist ein Eintrag unter `HKEY_CURRENT_USER\...\Run` und startet die App ohne Administratorrechte.
