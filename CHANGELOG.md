# Changelog

Format nach [Keep a Changelog](https://keepachangelog.com/de/1.1.0/), Versionen nach
[Semantic Versioning](https://semver.org/lang/de/).

## [Unveröffentlicht]

### Behoben (seit 1.0.0-rc.1)

- Profile lassen sich auch anwenden, wenn kein Netzwerkkabel angeschlossen ist
- Adresskonflikte im Netzwerk werden auch bei IPv6 gemeldet

### Hinzugefügt

- Erkennung und Anzeige aller Netzwerkinterfaces mit automatischer Aktualisierung
- Profile für IPv4 und DNS: erstellen, bearbeiten, duplizieren, löschen, suchen, anwenden
- Profil aus der aktuellen Konfiguration eines Interfaces erzeugen
- Direktes Bearbeiten eines Interfaces und Umschalten auf DHCP
- Vorschau der Änderungen mit Warnungen zu Gateways, Subnetzen, Adresskonflikten und Remotedesktop
- Getrennter Helper-Prozess für Operationen mit Administratorrechten
- Sicherung vor jeder Änderung, Überprüfung danach, Rücksetzen bei Teilfehlern, manuelle Wiederherstellung
- Interface aktivieren, deaktivieren, umbenennen, DHCP-Lease erneuern
- Deutsche und englische Oberfläche, helles und dunkles Design
- IPv6-Konfiguration
- Profiladressen als zusätzliche Adressen hinzufügen und wieder entfernen, ohne DHCP abzuschalten
- Automatisches Zurücksetzen, wenn eine Änderung nicht bestätigt wird
- Kategorien, Favoriten, Farben, Symbole, Filter und Sortierung
- Import und Export, vollständige Sicherung und Wiederherstellung der Anwendungsdaten
- Verlauf mit vorheriger und neuer Konfiguration, Ergebnis und Fehlern
- Symbol im Infobereich mit Schnellzugriff, Start mit Windows
- Statische Routen in Profilen; beim Wechsel werden nur selbst angelegte Routen entfernt
- Netzwerktools: Ping, DNS-Lookup, TCP-Port-Test, Traceroute, Subnetzrechner, Routing- und Neighbor-Tabelle
- Installer und portable Version für x64 und ARM64
- Optionale Suche nach Updates mit Prüfung der heruntergeladenen Dateien
- DNS-Cache leeren, Netzwerkkonfiguration in die Zwischenablage kopieren
