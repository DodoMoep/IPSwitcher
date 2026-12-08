# IPSwitcher

**Switch networks. Not settings.**

IPSwitcher verwaltet Netzwerkkonfigurationen unter Windows 11: Einstellungen als Profil speichern und mit wenigen Klicks
auf ein beliebiges Netzwerkinterface anwenden. Gedacht für Administratoren, Support und Servicetechniker, die häufig
zwischen Kundennetzen wechseln oder Geräte mit statischen Adressen einrichten.

Die Anwendung arbeitet vollständig lokal, ohne Konto, Cloud oder Telemetrie.

> **Stand:** Alle geplanten Funktionen sind implementiert und in Windows Sandbox geprüft, aber noch nicht freigegeben. Offen ist die
> Prüfung mit UAC-Abfrage und echter Netzwerkkarte, siehe [ROADMAP.md](ROADMAP.md).

## Funktionen

- Alle Netzwerkinterfaces mit vollständiger Konfiguration, automatisch aktualisiert
- Profile für IPv4, IPv6, DNS und statische Routen, unabhängig vom Interface
- Zusätzliche Adressen hinzufügen und entfernen, auch neben aktivem DHCP
- Kategorien, Favoriten, Farben und Symbole, Suche und Sortierung
- Vorschau der Änderungen und Warnungen vor dem Anwenden
- Automatische Sicherung vor jeder Änderung, Überprüfung danach, Zurücksetzen bei Fehlern
- Optionaler Countdown: Ohne Bestätigung wird die Änderung zurückgesetzt, auch wenn die App abstürzt
- Verlauf aller Änderungen, frühere Konfigurationen wiederherstellen
- Import und Export von Profilen, vollständige Sicherung der Anwendungsdaten
- Netzwerktools: Ping, DNS-Lookup, Port-Test, Traceroute, Subnetzrechner, Routing- und ARP-Tabelle
- IP-Scanner: Geräte mit Namen, Hersteller, offenen Ports und Diensten finden, Scans vergleichen und exportieren
- Schnellzugriff über den Infobereich, optional Start mit Windows
- Installer oder portable Version, optionale Suche nach Updates
- Interface aktivieren, deaktivieren, umbenennen, DHCP-Lease erneuern
- Deutsch und Englisch, helles und dunkles Design

## Installation

Voraussetzung ist Windows 11 (x64 oder ARM64). .NET muss nicht installiert sein.

- **Installer** (`IPSwitcher-Setup-…exe`): installiert nach `C:\Program Files`. Empfohlen, weil dort das Programm mit
  Administratorrechten vor Veränderung geschützt ist.
- **Portabel** (`IPSwitcher-Portable-…zip`): in einen beschreibbaren Ordner entpacken und `IPSwitcher.exe` starten. Alle Daten
  liegen im Unterordner `data`. Zum Aktualisieren die neue Version darüber entpacken.

Beim Deinstallieren bleiben Profile und Einstellungen unter `%LOCALAPPDATA%\IPSwitcher\` erhalten.

## Bedienung

1. **Profil anlegen:** „Profile“ → „Neues Profil“, oder unter „Netzwerkinterfaces“ im Menü „⋯“ die aktuelle
   Konfiguration als Profil speichern.
2. **Anwenden:** Profil und Interface wählen, Änderungen prüfen, „Anwenden“. Windows fragt nach Administratorrechten.
3. **Zurück:** „DHCP aktivieren“ oder unter „Verlauf“ den vorherigen Zustand wiederherstellen.

**Netz scannen:** „Netzwerkinterfaces“ → „Netz scannen“ oder die Seite „IP-Scanner“. Scannen Sie nur Netze, für die Sie eine
Berechtigung haben. Für Herstellernamen laden Sie einmalig die Listen der IEEE herunter („Optionen und Herstellerdaten“).

Im Feld für Präfix oder Maske sind `24`, `/24` und `255.255.255.0` möglich. `192.168.1.10/24` lässt sich direkt in das
Adressfeld einfügen.

Profile, Sicherungen, Scans und Protokolle liegen unter `%LOCALAPPDATA%\IPSwitcher\`, bei der portablen Version im Ordner `data`.

## Aus dem Quellcode starten

Voraussetzungen: Windows 11, [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet build IPSwitcher.sln
dotnet test IPSwitcher.sln
dotnet run --project src/IPSwitcher.App
```

Mit `--data-dir <Ordner>` verwendet die App ein anderes Datenverzeichnis, etwa zum Ausprobieren.

Wie die Pakete gebaut und veröffentlicht werden, steht in [docs/RELEASE.md](docs/RELEASE.md).

## Dokumentation

- [ARCHITECTURE.md](ARCHITECTURE.md): Aufbau, Datenmodell, Entscheidungen
- [docs/NETWORK_CONFIGURATION.md](docs/NETWORK_CONFIGURATION.md): Netzwerkoperationen und isolierte Tests
- [docs/SECURITY.md](docs/SECURITY.md): Sicherheitskonzept
- [docs/RECOVERY.md](docs/RECOVERY.md): Sicherung und Wiederherstellung
- [docs/UI_DESIGN.md](docs/UI_DESIGN.md): Oberfläche
- [docs/IP_SCANNER.md](docs/IP_SCANNER.md): IP-Scanner, dazu [Verfahren](docs/SCAN_METHODS.md),
  [Portprofile](docs/PORT_SCAN_PROFILES.md), [Verlauf und Export](docs/SCAN_HISTORY.md) und [Grenzen](docs/SCANNER_LIMITATIONS.md)
- [docs/RELEASE.md](docs/RELEASE.md): Pakete bauen und veröffentlichen
- [ROADMAP.md](ROADMAP.md) · [CHANGELOG.md](CHANGELOG.md) · [AGENTS.md](AGENTS.md)

## Lizenz

Copyright © 2026 Dominic. IPSwitcher steht unter der GNU General Public License, Version 3 (`GPL-3.0-only`), und wird ohne jede
Gewährleistung bereitgestellt. Der vollständige Text steht in [LICENSE](LICENSE).

Eine [zusätzliche Erlaubnis](licenses/ADDITIONAL-PERMISSION.txt) nach Abschnitt 7 der GPL gestattet die Weitergabe zusammen mit
der .NET-Laufzeit, von der einige Dateien nicht unter einer freien Lizenz stehen.
