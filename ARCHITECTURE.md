# Architektur

Dieses Dokument beschreibt den technischen Aufbau von IPSwitcher, das Datenmodell und die
wesentlichen Entscheidungen. Details stehen in:

- [docs/NETWORK_CONFIGURATION.md](docs/NETWORK_CONFIGURATION.md): Lesen und Ändern der Netzwerkkonfiguration
- [docs/SECURITY.md](docs/SECURITY.md): Administratorrechte und Helper-Protokoll
- [docs/RECOVERY.md](docs/RECOVERY.md): Sicherung, Wiederherstellung, automatischer Rollback
- [docs/UI_DESIGN.md](docs/UI_DESIGN.md): Entwurf der Benutzeroberfläche
- [docs/IP_SCANNER.md](docs/IP_SCANNER.md): IP-Scanner
- [docs/RELEASE.md](docs/RELEASE.md): Pakete bauen und veröffentlichen

## Überblick

```
 Benutzerrechte                                    Administratorrechte (UAC)
┌───────────────────────────────┐                 ┌──────────────────────────────┐
│ IPSwitcher.exe                │  Named Pipe     │ IPSwitcher.ElevatedHelper.exe│
│                               │  typisierte     │                              │
│  Views ── ViewModels          │  Nachrichten    │  Anforderung validieren      │
│             │                 │ ──────────────► │  Ist-Zustand lesen           │
│        Core-Dienste           │ ◄────────────── │  Sicherung an App senden     │
│             │                 │                 │  Planen, anwenden, prüfen    │
│  Infrastructure               │                 │  Bei Fehler zurücksetzen     │
│   ├ JSON-Speicher             │                 │                              │
│   ├ Netzwerk lesen            │                 │  genau eine Operation,       │
│   └ Helper-Client             │                 │  danach Prozessende          │
└──────────────┬────────────────┘                 └──────────────┬───────────────┘
               │ lesen                                           │ lesen + schreiben
               ▼                                                 ▼
        CIM root/StandardCimv2 · iphlpapi (DNS-Einstellungen je Interface)
```

## Projekte und Abhängigkeiten

```
IPSwitcher.App ──► IPSwitcher.Infrastructure ──► IPSwitcher.Core
IPSwitcher.ElevatedHelper ──► IPSwitcher.Infrastructure ──► IPSwitcher.Core
```

| Projekt | Verantwortung | Darf nicht |
|---|---|---|
| `IPSwitcher.Core` | Modelle, Validierung, Planung, Ausführungslogik, Schnittstellen, Nachrichtenvertrag | Windows-APIs, Dateisystem, UI |
| `IPSwitcher.Infrastructure` | CIM-/iphlpapi-Zugriff, JSON-Speicher, Logging, Start des Helpers | UI, Geschäftsregeln |
| `IPSwitcher.ElevatedHelper` | Prüfung der Gegenstelle, Ausführung genau einer Operation | Dateien schreiben, Prozesse starten, Skripte ausführen |
| `IPSwitcher.App` | WPF-Oberfläche, ViewModels, Lokalisierung, Dialoge | direkter CIM-Zugriff |

Der App-Build kopiert den Helper in das eigene Ausgabeverzeichnis. Beide Programme liegen immer nebeneinander.

## Projektstruktur

```
IPSwitcher/
├─ .github/workflows/            CI und Release
├─ src/
│  ├─ IPSwitcher.App/            Views, ViewModels, Services, Localization
│  ├─ IPSwitcher.Core/
│  │  ├─ Abstractions/           INetworkReader, INetworkWriter, Repositories, ...
│  │  ├─ Configuration/          Zielzustand, Planer, Executor, Konfliktanalyse
│  │  ├─ Diagnostics/            Ping-Statistik, Traceroute, DNS-Protokoll
│  │  ├─ Ipc/                    Nachrichten und Framing
│  │  ├─ Models/                 Profile, Adapter, Snapshots, Sicherungen, Einstellungen
│  │  ├─ Net/                    IPv4-Rechenfunktionen
│  │  ├─ Profiles/               Profildienst, Erzeugung aus Ist-Zustand
│  │  ├─ Scanning/               IP-Scanner: Bereiche, Ablauf, Herstellerdaten
│  │  ├─ Updates/                Versionen, Namen und Prüfsummen der Release-Dateien
│  │  └─ Validation/             Regeln mit Fehlercodes
│  ├─ IPSwitcher.Infrastructure/ Network, Diagnostics, Storage, Privileged, Updates, Windows, Logging
│  └─ IPSwitcher.ElevatedHelper/
├─ tests/
│  ├─ IPSwitcher.Tests/
│  └─ IPSwitcher.IntegrationTests/
├─ docs/
├─ installer/                    Build-Skripte und Inno-Setup-Skript
└─ IPSwitcher.sln
```

## Zentrales Konzept: Zielzustand statt Befehlsfolge

Jede Änderung (Profil, manuelle Bearbeitung, DHCP, Wiederherstellung) wird zuerst in ein
`InterfaceTarget` übersetzt. Es beschreibt, *wie das Interface danach aussehen soll*, und lässt
Bereiche, die nicht angefasst werden sollen, auf `null` bzw. `Unchanged`.

`ConfigurationPlanner` vergleicht Ist- und Zielzustand und liefert die nötigen Schritte. Daraus folgt:

- **Prüfung:** Eine Änderung ist erfolgreich, wenn der Planer danach *keine* Schritte mehr findet.
- **Wiederherstellung:** Eine Sicherung ist nur ein weiterer Zielzustand, es gibt keinen Sonderweg.
- **Vorschau:** Die Oberfläche zeigt vor dem UAC-Dialog denselben Plan, den der Helper ausführen wird.
- **Testbarkeit:** Planung und Fehlerbehandlung laufen in Unit-Tests ohne Windows-Netzwerkzugriff.

## Datenmodell

### Profil

Spalte „Phase“: ab wann das Feld im Code existiert. Spätere Felder sind additiv.

| Feld | Typ | Phase |
|---|---|---|
| `id` | GUID | 1 |
| `name`, `description` | Text | 1 |
| `preferredInterface` | Interface-Identität oder leer | 1 |
| `createdAt`, `modifiedAt`, `lastUsedAt` | Zeitpunkt (UTC) | 1 |
| `ipv4.mode` | `unchanged` · `dhcp` · `static` | 1 |
| `ipv4.addresses[]` | Adresse + Präfixlänge | 1 |
| `ipv4.gateway`, `ipv4.gatewayMetric` | optional | 1 |
| `ipv4.interfaceMetric` | `unchanged` · `automatic` · `manual` + Wert | 1 |
| `dns.mode` | `unchanged` · `automatic` · `manual` | 1 |
| `dns.servers[]` | IPv4- und IPv6-Adressen | 1 |
| `dns.suffix` | leer = unverändert | 1 |
| `dns.registerAddresses` | leer = unverändert | 1 |
| `categoryId`, `color`, `icon`, `isFavorite` | | 2 |
| `ipv6.mode`, `ipv6.addresses[]`, `ipv6.gateway` | `unchanged` · `automatic` · `static` | 2 |
| `confirmation` | `default` · `always` · `never` | 2 |
| `routes[]` | `destinationPrefix`, `nextHop`, `metric`, `persistent` | 3 |

DNS ist bewusst ein eigener Bereich und unabhängig von der IPv4-Konfiguration.

### Dateiformat

```json
{
  "schemaVersion": 1,
  "data": [
    {
      "id": "0b7c...",
      "name": "Kunde A – Serverraum",
      "ipv4": {
        "mode": "static",
        "addresses": [ { "address": "192.168.10.50", "prefixLength": 24 } ],
        "gateway": "192.168.10.1"
      },
      "dns": { "mode": "manual", "servers": [ "192.168.10.1" ] }
    }
  ]
}
```

- `schemaVersion` steht in jeder Datei. Ältere Versionen werden beim Laden schrittweise migriert.
- Eine *neuere* Version wird nicht geöffnet und nie überschrieben.
- Unlesbare Dateien werden als `*.corrupt-<Zeit>` aufbewahrt, nicht gelöscht.
- Geschrieben wird atomar: temporäre Datei im selben Verzeichnis, Flush auf Datenträger, Umbenennen.

Dieses Format haben auch Exportdateien. Ihre Daten tragen zusätzlich die Kennung `IPSwitcher.Export`.

| Datei | Inhalt |
|---|---|
| `profiles.json`, `categories.json`, `settings.json` | Benutzerdaten |
| `managed-routes.json` | von IPSwitcher angelegte Routen |
| `pending.json` | Vermerk über eine unbestätigte Änderung |
| `scanner\` | Einstellungen des IP-Scanners, Port- und Scanprofile, Gerätenotizen, Scanverlauf, Herstellerdaten |
| `backups\`, `history\` | je Sicherung bzw. Änderung eine Datei |

Alle Dateien liegen unter `%LOCALAPPDATA%\IPSwitcher\`. Befindet sich `portable.txt` neben dem Programm, liegen sie
stattdessen im Unterordner `data` des Programmverzeichnisses.

### Identität eines Netzwerkinterfaces

Gespeichert werden Interface-GUID, permanente MAC-Adresse, Beschreibung und Anzeigename. Beim Auflösen gilt:

1. Treffer über die **Interface-GUID**. Sie übersteht Neustart und Umbenennung.
2. Sonst *eindeutiger* Treffer über die **permanente MAC-Adresse**, etwa bei einem USB-Adapter an einem
   anderen Port, der eine neue GUID bekommt.
3. Sonst kein Treffer. Name und Index werden nie zur Identifikation benutzt.

Der Interface-Index wird erst unmittelbar vor einer Operation aus der GUID ermittelt.

## Technische Entscheidungen

| Nr. | Entscheidung | Begründung |
|---|---|---|
| E1 | CIM-Klassen direkt über `System.Management`, kein PowerShell-Prozess | Dieselben Klassen, die die NetTCPIP-Cmdlets benutzen. Typisierte Werte, keine lokalisierte Ausgabe, kein Befehlstext, in den Eingaben eingeschleust werden könnten. `Microsoft.Management.Infrastructure` scheidet aus, weil seine Windows-Laufzeit nicht weitergegeben werden darf. |
| E2 | DNS über `Get-/SetInterfaceDnsSettings` (iphlpapi) | `Get-DnsClientServerAddress` unterscheidet nicht zwischen statisch und per DHCP bezogen. Die API trennt das und setzt IPv4 und IPv6 unabhängig voneinander. |
| E3 | Helper je Operation, kein Dienst | Keine dauerhaft laufende privilegierte Komponente. Preis: ein UAC-Dialog je Änderung. |
| E4 | Helper schreibt keine Dateien | Ein erhöhter Prozess, der in benutzerbeschreibbare Verzeichnisse schreibt, wäre über Verknüpfungen angreifbar. Sicherungen schreibt die App. |
| E5 | Core liefert Codes, keine Texte | Oberfläche ist zweisprachig; Texte liegen nur in `IPSwitcher.App`. |
| E6 | Adressen sind von Anfang an Listen | Ein Adapter kann bereits mehrere Adressen haben. Sicherung und „als Profil speichern“ dürfen keine verlieren. |
| E7 | Sprachwechsel wirkt nach Neustart | Spart einen eigenen Mechanismus für Live-Umschaltung. |
| E8 | `AddIPAddress` für IPv4-Adressen neben DHCP | `New-NetIPAddress` schaltet DHCP ab, siehe [NETWORK_CONFIGURATION.md](docs/NETWORK_CONFIGURATION.md). |
| E9 | Tray-Symbol über Windows Forms | WPF bietet keines. Windows Forms gehört zur .NET-Desktop-Laufzeit, es kommt kein Paket hinzu. |
| E10 | SDK über `global.json` auf .NET 10 festgelegt | Sonst würde stillschweigend ein neueres installiertes SDK benutzt. |
| E11 | Eigener DNS-Client statt eines Pakets | Windows bietet keine API, die einen bestimmten Server nach einem bestimmten Typ fragt und strukturierte Daten liefert. Der benötigte Teil des Protokolls ist klein und vollständig getestet. |
| E12 | ARP über `SendARP` statt Rohpaketen | Funktioniert ohne Administratorrechte und ohne Treiber wie Npcap. Preis: Windows legt das Zeitlimit von etwa drei Sekunden fest. |
| E13 | Eigene Threads für blockierende Aufrufe des Scanners | `IcmpSendEcho2Ex` und `SendARP` blockieren. Im Thread-Pool würde ein Scan den Rest der App ausbremsen. Die Zahl ist auf 256 begrenzt. |
| E14 | Herstellerdaten der IEEE werden nicht mitgeliefert | Bedingungen für die Weitergabe sind nicht dokumentiert. Der Benutzer lädt sie selbst herunter oder aus Dateien. |
| E15 | Ports über normale Verbindungen statt halboffener (SYN-Scan) | Braucht weder Administratorrechte noch einen Treiber und verhält sich wie jedes andere Programm. |
| E16 | NetBIOS und mDNS selbst umgesetzt | Je ein kleiner Nachrichtentyp, mDNS nutzt den vorhandenen DNS-Decoder. Eine Bibliothek ließe sich nicht an das Interface binden, ohne sie zu prüfen und zu pflegen. |
| E17 | Scanverlauf als eine Datei je Scan, ohne Adressen ohne Antwort | Kommt ohne Datenbank aus und bleibt auch bei großen Netzen klein. Was geprüft wurde, steht als Bereich dabei; der Vergleich braucht genau das. |
| E18 | Zielplattform `net10.0-windows` ohne SDK-Version | Mit SDK-Version käme `Microsoft.Windows.SDK.NET.dll` ins Paket: 25 MB unter eigener Lizenz, die nicht gebraucht werden. Windows 11 verlangt weiterhin der Installer. |
