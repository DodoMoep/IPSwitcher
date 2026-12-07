# Roadmap

Aufgaben sind erst abgehakt, wenn sie implementiert **und** überprüft sind. Reihenfolge innerhalb einer Phase = Priorität.

## Phase 1 – MVP (Version 1.0)

- [x] Solution, Projektstruktur, zentrale Paketversionen
- [x] IPv4-Berechnung und Validierung mit Fehlercodes
- [x] Zielzustand, Planer, Executor mit Rücksetzen bei Teilfehlern
- [x] JSON-Speicher: atomar, Schema-Version, beschädigte Dateien aufbewahren
- [x] Adapter und Konfiguration lesen, Änderungen automatisch erkennen
- [x] Helper: Protokoll, gegenseitige Prüfung, Validierung
- [x] Oberfläche: Übersicht, Interfaces, Profile, Editor, Anwenden-Dialog
- [x] Sicherungen ansehen und wiederherstellen
- [x] Einstellungen: Design, Sprache, Adapterfilter
- [x] Schreiboperationen in einer isolierten Umgebung geprüft (Windows Sandbox, 07.12.2026)
- [x] Schreiboperationen mit aktivem UAC und ohne Netzwerkkabel geprüft (Windows Sandbox, 07.12.2026)
- [ ] **Freigabekriterium:** Prüfung der UAC-Abfrage selbst und mit echter WLAN- und USB-Netzwerkkarte

In der Sandbox bestehen alle 17 Integrationstests mit Verbindung; ohne Verbindung bestehen 14, und 3 entfallen, weil sie
einen DHCP-Server brauchen. Mit aktivem UAC wurde die App ohne Administratorrechte bedient und der Helper erhöht gestartet.
Die Richtlinie stand dabei auf „Erhöhen ohne Eingabeaufforderung“. Offen ist deshalb, was nur ein Mensch am Gerät prüfen kann:

1. UAC-Abfrage ablehnen und mit einem anderen Administratorkonto bestätigen.
2. Profile auf einer echten WLAN- und einer USB-Netzwerkkarte anwenden.

## Phase 2 – Erweiterte Profilverwaltung (Version 1.1)

- [x] Automatischer Rollback mit Countdown, siehe [docs/RECOVERY.md](docs/RECOVERY.md)
- [x] Modus „Zusätzliche IP-Adresse“ samt DHCP-Erkennung und gezieltem Entfernen
- [x] Kategorien, Favoriten, Farbe, Symbol, Sortierung und Filter
- [x] Import und Export mit Konfliktauswahl, vollständige Sicherung der Anwendungsdaten
- [x] Verlauf mit vorheriger und neuer Konfiguration, Ergebnis und Fehlern
- [x] IPv6-Konfiguration
- [x] System-Tray, Autostart

Geprüft am 07.12.2026 in Windows Sandbox: alle 13 Integrationstests sowie mit der echten App Ablauf ohne Bestätigung,
Absturz der App, Absturz von App und Helper, eine Zusatzadresse neben DHCP, Export und Import über die Dateidialoge, das
Menü im Infobereich und der automatische Start nach einer Windows-Anmeldung.

## Phase 3 – Netzwerkdiagnose (Version 1.2)

- [x] Ping, TCP-Port-Test, Subnetzrechner
- [x] DNS-Lookup mit wählbarem Server und Record-Typ, DNS-Cache leeren
- [x] Traceroute
- [x] Routing- und Neighbor-Tabelle, Konfiguration in die Zwischenablage kopieren
- [x] Statische Routen in Profilen

Geprüft am 07.12.2026: alle 17 Integrationstests in Windows Sandbox. Mit der echten App dort: Profil mit zwei Routen
anwenden, zurücksetzen lassen, bestätigen und auf DHCP wechseln, während eine fremde Route bestehen bleibt. Die Werkzeuge
liefen zusätzlich auf einem echten System ohne Administratorrechte. Persistente Routen überstehen einen Windows-Neustart.
Eine Quelladresse für Ping gibt es nur bei IPv4.

## Phase 4 – Veröffentlichung und Distribution

- [x] Workflows für Build, Tests und Release bei Tags geschrieben
- [x] Workflows auf GitHub ausgeführt (Vorabversion 1.0.0-rc.1)
- [x] Portabler Modus und ZIP-Paket
- [x] Installer (Inno Setup), Prüfsummen
- [ ] Codesignierung: vorbereitet, aber ohne Zertifikat nicht geprüft
- [x] Update-Prüfung über GitHub Releases mit Integritätsprüfung
- [ ] Update von einer veröffentlichten Version zur nächsten durchgespielt
- [x] ARM64-Pakete bauen
- [ ] ARM64-Version auf einem ARM64-Gerät gestartet
- [x] Übersetzungen und Dokumentation vervollständigen

Geprüft am 07.12.2026 in Windows Sandbox: Installer bauen, installieren, bei laufender App im Infobereich aktualisieren,
deinstallieren. Der ARM64-Installer lehnt x64-Systeme ab. Die portable Version schreibt nur in den eigenen Ordner. Die
Update-Suche wurde mit echten GitHub-Antworten geprüft, Herunterladen und Ablehnen gegen einen simulierten Server. Die
offenen Punkte brauchen zwei veröffentlichte Versionen, ein Zertifikat oder ein ARM64-Gerät.

## Offene Entscheidungen

- **Lizenz:** noch nicht festgelegt, deshalb gibt es noch keine Datei `LICENSE`. Vor der ersten Veröffentlichung nötig.
