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
- [ ] **Freigabekriterium:** Schreiboperationen in einer isolierten Umgebung geprüft

Der letzte Punkt ist offen, weil auf dem Entwicklungsrechner weder Windows Sandbox noch Hyper-V aktiviert ist. Geprüft
sind Planung, Rücksetzen und Protokoll gegen ein simuliertes Netzwerk, das Lesen gegen ein echtes System und der Helper
als eigener Prozess ohne Erhöhung. Noch nie real ausgeführt wurden `WindowsNetworkWriter`, das Setzen der
DNS-Einstellungen und der Start über UAC. Vor Version 1.0 nötig:

1. `tests/sandbox/Start-SandboxTests.ps1` ausführen, alle Tests müssen bestehen.
2. In einer VM die App selbst bedienen: Profil anwenden, UAC ablehnen, UAC mit anderem Administratorkonto, Wiederherstellen.
3. Dasselbe mit getrenntem Netzwerkkabel. Die Sandbox kann diesen Fall nicht nachstellen.

## Phase 2 – Erweiterte Profilverwaltung (Version 1.1)

- [ ] Automatischer Rollback mit Countdown, siehe [docs/RECOVERY.md](docs/RECOVERY.md)
- [ ] Modus „Zusätzliche IP-Adresse“ samt DHCP-Erkennung und gezieltem Entfernen
- [ ] Kategorien, Favoriten, Farbe, Symbol, Sortierung und Filter
- [ ] Import und Export mit Konfliktauswahl, vollständige Sicherung der Anwendungsdaten
- [ ] Verlauf mit vorheriger und neuer Konfiguration, Ergebnis und Fehlern
- [ ] IPv6-Konfiguration
- [ ] System-Tray, Autostart

## Phase 3 – Netzwerkdiagnose (Version 1.2)

- [ ] Ping, TCP-Port-Test, Subnetzrechner
- [ ] DNS-Lookup mit wählbarem Server und Record-Typ, DNS-Cache leeren
- [ ] Traceroute
- [ ] Routing- und Neighbor-Tabelle
- [ ] Statische Routen in Profilen

## Phase 4 – Veröffentlichung und Distribution

- [ ] GitHub Actions: Build, Tests, Release bei Tags
- [ ] Portabler Modus und ZIP-Paket
- [ ] Installer (Inno Setup), Prüfsummen, vorbereitete Codesignierung
- [ ] Update-Prüfung über GitHub Releases mit Integritätsprüfung
- [ ] ARM64-Pakete
- [ ] Übersetzungen und Dokumentation vervollständigen

## Offene Entscheidungen

- **Lizenz:** noch nicht festgelegt, deshalb gibt es noch keine Datei `LICENSE`.
