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

Am 08.12.2026 in Windows Sandbox: Eine lokal gebaute Version 1.0.1 fand mit dem Haken „Vorabversionen einbeziehen“ die
veröffentlichte 1.1.0-rc.1, lud sie herunter, prüfte sie und startete den Installer. Offen bleibt derselbe Weg zwischen zwei
veröffentlichten Versionen; 1.0.0-rc.1 und 1.1.0-rc.1 finden nur endgültige Versionen.

## IP-Scanner (nächste Minor-Version)

Nachtrag zum ursprünglichen Auftrag. Die offenen Punkte oben brauchen Hardware, ein Zertifikat oder eine Entscheidung und
berühren den Scanner nicht; er wurde deshalb am 07.12.2026 auf ausdrücklichen Wunsch vorgezogen. Aufbau: [docs/IP_SCANNER.md](docs/IP_SCANNER.md).

### Phase A – Grundfunktionen

- [x] Seite „IP-Scanner“, Auswahl von Interface und Quelladresse, Vorschlag des Subnetzes
- [x] Bereiche lesen, zusammenfassen, zählen; Warnung und Höchstzahl
- [x] Ping, ARP und Reverse DNS, gebunden an das Interface
- [x] Herstellerdaten: aus Dateien laden, suchen, optional automatisch aktualisieren
- [x] Herstellerdaten vom echten Server der IEEE heruntergeladen
- [x] Ergebnistabelle mit Sortierung und Suche, Fortschritt, Abbruch, Auswahl erneut prüfen
- [x] Ende des Scans, wenn sich das Interface ändert

Geprüft am 07.12.2026: alle 20 Integrationstests in Windows Sandbox, darunter ein echter Scan mit Ping und ARP; ARP dort
zusätzlich ohne Administratorrechte. Die Oberfläche lief mit einem simulierten Netz. Am 08.12.2026 in Windows Sandbox: Download
der drei Listen vom Server der IEEE, Speichern, erneutes Laden und Suche. Nicht geprüft: die Bindung auf einem Rechner mit
mehreren verbundenen Interfaces.

### Phase B – Ports, Dienste und Integration

- [x] TCP-Ports mit den Zuständen offen, geschlossen, keine Antwort, nicht geprüft
- [x] Portprofile: vordefiniert und eigene, Import und Export
- [x] NetBIOS, mDNS/DNS-SD
- [x] Gerätedetails, Kontextmenü, Übergabe an die Netzwerktools
- [x] Weitere Filter; Spalten ein- und ausblenden, anordnen und merken

Geprüft am 08.12.2026: alle 23 Integrationstests in Windows Sandbox, darunter 5000 Ports des eigenen Rechners und mDNS mit
einem simulierten Drucker. Über Rechnergrenzen: mDNS von der Sandbox zum Host, NetBIOS vom Host zur Sandbox. Die Programme des
Kontextmenüs wurden in der Sandbox gestartet. Die Oberfläche lief mit einem simulierten Netz. Nicht geprüft: Drucker, Kameras und
andere echte Geräte, ein Domänencontroller.

Der Filter „neue Geräte“ braucht den Scanverlauf, die Übernahme in ein Scanprofil die Scanprofile; beides gehört zu Phase C.

### Phase C – Speichern und Auswerten

- [x] Scanprofile, Verknüpfung mit Netzwerkprofilen, Aufruf aus Interface- und Profilansicht
- [x] Scanverlauf mit Aufbewahrung, Vergleich zweier Scans, Filter „neue Geräte“
- [x] Eigene Namen und Notizen zu Geräten
- [x] Export als CSV, JSON und HTML
- [x] Bereich „IP-Scanner“ in den Einstellungen, Scannerdaten in der vollständigen Sicherung

Geprüft am 08.12.2026: Unit-Tests mit simuliertem Netz, alle 23 Integrationstests in Windows Sandbox. Dort lief auch die komplette
Scannerseite gegen das echte Netz der Sandbox, vom Knopf „Netz scannen“ bis zum gespeicherten Verlauf. Alle neuen Fenster wurden
gerendert. Nicht geprüft: die CSV-Datei in Excel selbst.

### Phase D – Abschluss

- [x] Leistung mit großen Netzen, Sicherheitsprüfung, vollständige Regression
- [x] Übersetzungen, Dokumentation, Installer, portable Version, Release vorbereiten
- [x] Vorabversion 1.1.0-rc.1 veröffentlicht (08.12.2026)

Geprüft am 08.12.2026 mit den Paketen 1.1.0-rc.1 in Windows Sandbox: Update von 1.0.0-rc.1 über den Installer, während die alte
Version läuft; Daten bleiben erhalten; Scan mit der installierten App; Profil mit verknüpftem Scan über den echten Helper
anwenden; Deinstallation; portable Version über die alte entpackt, ohne Spuren außerhalb ihres Ordners. Der ARM64-Installer lehnt
x64-Systeme ab. Leistung: simuliertes `/16` mit 6.500 Geräten, siehe [docs/SCANNER_LIMITATIONS.md](docs/SCANNER_LIMITATIONS.md).

Dabei gefunden und behoben: Mit fest gewähltem hellen oder dunklen Design startete die App nicht. Das betrifft auch die
veröffentlichte Version 1.0.0-rc.1.

Später möglich, nicht geplant: IPv6 Neighbor Discovery, SNMP, LLDP, UDP, Topologie, IPAM-Systeme.

## Vor der nächsten Veröffentlichung

- [x] Lizenz festgelegt: GPL 3.0
- [x] `Microsoft.Management.Infrastructure` durch `System.Management` ersetzt. Die Lizenz des Teilpakets
  `Microsoft.Management.Infrastructure.Runtime.Win` erlaubt nur die Nutzung mit PowerShell und keine Weitergabe.
- [x] `Microsoft.Windows.SDK.NET.dll` entfernt, Lizenzhinweise der Komponenten liegen den Paketen bei
- [x] Downloads der Vorabversionen 1.0.0-rc.1, 1.1.0-rc.1 und 1.1.0-rc.2 entfernt, weil sie die Bibliothek enthalten
- [x] [Zusätzliche Erlaubnis](licenses/ADDITIONAL-PERMISSION.txt) zur GPL: Weitergabe zusammen mit den wenigen Dateien der
  .NET-Laufzeit, die nicht unter MIT stehen (siehe [licenses/NOTICE.txt](licenses/NOTICE.txt))

Geprüft am 08.12.2026 in Windows Sandbox: alle 25 Integrationstests; mit lokal gebauten Paketen das Update über 1.1.0-rc.1 (die
alten Bibliotheken verschwinden), ein statisches Profil über den echten Helper, Deinstallation und portable Version. Nicht erneut
geprüft: Anwenden bei gezogenem Netzwerkkabel und ARM64.
