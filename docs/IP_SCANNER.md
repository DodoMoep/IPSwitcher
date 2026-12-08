# IP-Scanner

Der Scanner findet Geräte in einem IPv4-Netz. Er läuft ohne Administratorrechte, nur auf ausdrücklichen Start und ändert
keine Konfiguration. Was die einzelnen Verfahren leisten, steht in [SCAN_METHODS.md](SCAN_METHODS.md), was der Scanner nicht
kann, in [SCANNER_LIMITATIONS.md](SCANNER_LIMITATIONS.md).

> Scannen Sie nur Netze, für die Sie eine Berechtigung haben.

## Ablauf

1. Interface und Quelladresse wählen. Das Subnetz der Quelladresse wird als Bereich vorgeschlagen.
2. Bei Bedarf den Bereich ändern. Möglich sind einzelne Adressen, `192.168.1.10 - 192.168.1.50` und `192.168.1.0/24`, auch
   mehrere, getrennt durch Komma oder Semikolon. Doppelte und überlappende Bereiche werden zusammengefasst.
3. Verfahren und bei Bedarf TCP-Ports wählen, dann starten. Ergebnisse erscheinen sofort; ein Abbruch behält sie. Ein Gerät
   steht schon in der Tabelle, während seine Ports noch geprüft werden.

Aus CIDR-Angaben entfallen Netz- und Broadcast-Adresse. Bei `/31` sind beide Adressen nutzbar, `/32` ist eine einzelne.
Ein mit Anfang und Ende angegebener Bereich wird vollständig geprüft.

Vor dem Start fragt IPSwitcher nach, wenn der Bereich groß ist oder außerhalb des direkt verbundenen Netzes liegt. Beide
Grenzen, Warnung und Höchstzahl, sind einstellbar. Ab 100.000 möglichen Verbindungen zu Ports fragt IPSwitcher ebenfalls nach.

## Scanprofile

Ein Scanprofil speichert Bereich, Verfahren, Ports und Grenzen, auf Wunsch auch Interface und Quelladresse. Ohne Bereich gilt das
Subnetz des gewählten Interfaces; so passt ein Profil in jedes Netz. Die Auswahl steht oben rechts im Scanner. Wer danach etwas
ändert, verlässt das Profil, ohne es zu verändern.

Die Ports werden mit dem Scanprofil gespeichert. Ändert sich später das Portprofil, aus dem sie stammen, bleibt das Scanprofil gleich.

Der Scanner lässt sich auch von anderen Seiten öffnen. **Nichts davon startet einen Scan:**

- **Netzwerkinterfaces → Netz scannen:** Interface und sein Subnetz.
- **Profile → Scanner öffnen:** das verknüpfte Scanprofil, sonst das Subnetz der ersten statischen Adresse.
- **Nach dem Anwenden** eines Netzwerkprofils mit verknüpftem Scanprofil bietet IPSwitcher an, den Scanner zu öffnen. Verknüpft wird
  im Profileditor.

## Ergebnisse

- **Filter:** Anzeige (gefunden, neu, alle, erreichbar, ohne Antwort, mit offenen Ports, mit oder ohne Hostname), Hersteller, offene
  Ports und Freitext. Alle gelten zusammen.
- **Spalten** lassen sich über „Spalten“ ein- und ausblenden und mit der Maus verschieben. Die Anordnung bleibt gespeichert.
- **Details** öffnen sich per Doppelklick: Ergebnis je Verfahren, alle Portzustände, Namen und angekündigte Dienste. Dort lassen sich ein
  eigener Name und eine Beschreibung vergeben.
- **Verlauf, Vergleich und Export:** siehe [SCAN_HISTORY.md](SCAN_HISTORY.md).

Das Kontextmenü eines Geräts bietet:

| Eintrag | Verhalten |
|---|---|
| Öffnen | Webseite, SSH, Remotedesktop oder Freigaben im jeweiligen Windows-Programm |
| Netzwerktools | Ping, Dauerping, Traceroute und DNS-Lookup starten sofort; Port-Test und Subnetzrechner werden ausgefüllt |
| Kopieren | einzelne Angaben oder alle |
| Erneut prüfen | die Auswahl mit den gewählten Verfahren, oder einmalig zusätzlich die Ports |
| Netzwerkprofil aus Subnetz erstellen | übernimmt Subnetz, Gateway und DNS-Server, nie die Adresse des Geräts. In entfernten Netzen gilt der als CIDR gescannte Bereich, ohne Gateway und DNS-Server |
| Bereich als Scanprofil speichern | speichert die aktuellen Einstellungen des Scanners |

Für das neue Profil schlägt IPSwitcher die höchste Adresse vor, an der nichts gefunden wurde. Das beweist nicht, dass sie frei
ist; darauf weist ein Dialog hin, bevor sich der Editor öffnet.

## Aufbau

```
ScannerViewModel ──► NetworkScanner ──► IProbe          Ping, ARP, TCP
  sammelt Ergebnisse   begrenzt, taktet, ├► IDnsClient  Reverse DNS
  und zeigt sie        führt zusammen    ├► ILocalDiscovery  NetBIOS, mDNS
                                         ├► INetworkTables  Nachbartabelle
  stapelweise an                         └► INetworkMonitor  Interface noch vorhanden?
        └────────────► VendorService ───► IVendorSource  IEEE-Listen
```

| Typ | Aufgabe |
|---|---|
| `ScanRanges` | Eingabe lesen, zusammenfassen, zählen |
| `NetworkScanner` | ein Durchlauf mit begrenzter Parallelität; meldet jedes Ergebnis einzeln |
| `ScanResult` | Ergebnis je Adresse, unabhängig von der Anzeige |
| `PortList`, `PortProfileService` | Ports lesen; mitgelieferte und eigene [Portprofile](PORT_SCAN_PROFILES.md) |
| `NetBiosMessage`, `MulticastDns` | die beiden Protokolle, unabhängig von Windows |
| `DeviceActions`, `DeviceLauncher` | Aktionen des Kontextmenüs, Start anderer Programme |
| `ScanConfiguration` | alles, was für einen Scan gewählt wird; Teil von Scanprofil und Verlauf |
| `ScanHistoryService`, `ScanComparer` | gespeicherte Scans, bekannte Geräte, Vergleich |
| `TableExport`, `ScanExport` | CSV und HTML, JSON |
| `ScannerActions` | öffnet den Scanner von anderen Seiten aus |
| `VendorService` | Hersteller zu einer MAC-Adresse, Aktualisierung der Daten |

## Begrenzungen

- Höchstens so viele Adressen gleichzeitig wie eingestellt (Standard 64, höchstens 128).
- Höchstens so viele neue Adressen pro Sekunde wie eingestellt (Standard 200).
- Ports: höchstens 8 gleichzeitig je Gerät (einstellbar bis 64), 256 im ganzen Scan und 500 neue pro Sekunde (einstellbar).
- Blockierende Windows-Aufrufe laufen in höchstens 256 eigenen Threads. Ein abgebrochener Aufruf belegt seinen Platz, bis
  Windows ihn beendet. Auch schnelles Neustarten erzeugt deshalb keine unbegrenzte Zahl.
- Verliert das Interface während des Scans Verbindung oder Quelladresse, endet der Scan mit einer entsprechenden Meldung.
  Er läuft nie über ein anderes Interface weiter.

## Herstellerdaten

Grundlage sind die öffentlichen Listen der IEEE für MA-L, MA-M und MA-S. Bedingungen für eine Weitergabe sind nicht
dokumentiert, deshalb liefert IPSwitcher sie **nicht** mit. Es gibt zwei Wege:

- **Herunterladen:** lädt die drei Listen von `standards-oui.ieee.org`, nur auf Knopfdruck oder, wenn eingeschaltet, höchstens
  alle 30 Tage beim Öffnen des Scanners. Übertragen wird nur die Anfrage, nie eine MAC-Adresse.
- **Aus Dateien laden:** für Rechner ohne Internet oder falls der Server die Anfrage ablehnt. Die Dateien `oui.csv`, `mam.csv`
  und `oui36.csv` lassen sich mit dem Browser laden.

Es gilt der längste passende Präfix. Lokal vergebene Adressen, etwa zufällige Adressen von Smartphones, haben keinen
Hersteller. Der Hersteller gehört zur Netzwerkkarte und beweist nicht, um welches Gerät es sich handelt.

## Daten

| Datei | Inhalt |
|---|---|
| `scanner\settings.json` | zuletzt verwendete Verfahren, Ports, Zeitlimits und Grenzen; Spalten |
| `scanner\port-profiles.json` | eigene Portprofile |
| `scanner\scan-profiles.json` | Scanprofile |
| `scanner\device-notes.json` | eigene Namen und Beschreibungen |
| `scanner\history\` | eine Datei je Scan |
| `scanner\vendor-database\vendors.json` | Herstellerdaten mit Stand und Zeitpunkt der Aktualisierung |

Verfahren, Ports, Grenzen und Spalten werden bei jeder Änderung gespeichert. Sie stehen auch in den Einstellungen unter „IP-Scanner“;
beide Stellen zeigen dieselben Werte. Die Sicherung aller Anwendungsdaten enthält den Scanner ohne Verlauf und Herstellerdaten.
