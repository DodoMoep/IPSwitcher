# Technische Umsetzung der Netzwerkoperationen

## Datenquellen (Lesen, ohne Administratorrechte)

| Information | Quelle |
|---|---|
| Adapter, GUID, MAC, Status, Geschwindigkeit | `MSFT_NetAdapter` |
| DHCP, Interface-Metrik, automatische Metrik | `MSFT_NetIPInterface` |
| IPv4-/IPv6-Adressen, Präfix, Herkunft, Zustand | `MSFT_NetIPAddress` |
| Gateways, statische Routen | `MSFT_NetRoute` |
| Wirksame DNS-Server | `MSFT_DNSClientServerAddress` |
| *Statisch konfigurierte* DNS-Server, Suffix, Registrierung | `GetInterfaceDnsSettings` (iphlpapi) |

Alle CIM-Klassen liegen in `root/StandardCimv2`.

### Aktiver und persistenter Speicher

Windows führt zwei Speicher: den aktiven Zustand und den, der nach einem Neustart gilt. Eine normale
Abfrage liefert nur den aktiven. Bei getrenntem Kabel kann eine konfigurierte Standardroute dort fehlen.
IPSwitcher liest deshalb Adressen und Routen aus **beiden** Speichern:

- *Konfigurierte Adressen* = persistent gespeicherte und aktive mit Herkunft „Manual“.
- *Konfigurierte Gateways* = persistente Standardrouten; bei abgeschaltetem DHCP zusätzlich aktive.
- *Statische Routen* = persistente Routen außer Standardrouten.

### Deaktivierte Adapter

Sie erscheinen in `MSFT_NetAdapter`, haben aber keine aktive IP-Schicht. Sie lassen sich anzeigen, aktivieren
und umbenennen. Eine Änderung der IP-Konfiguration lehnt IPSwitcher ab, bis der Adapter aktiviert ist.

## Anwenden einer Änderung

`ConfigurationExecutor` läuft im Helper:

1. Anforderung validieren.
2. Interface über die GUID auflösen und Ist-Zustand lesen.
3. Sicherung an die App senden und auf die Bestätigung warten, dass sie gespeichert ist. Ohne Bestätigung: Abbruch, nichts verändert.
4. Plan berechnen und ausführen.
5. Zustand neu lesen und erneut planen. Bleiben Schritte übrig, kurz warten und wiederholen, bis der Plan leer ist
   oder die Zeitgrenze erreicht ist. Das fängt asynchrone Nacharbeiten des DHCP-Clients ab.
6. Bei Fehler oder Zeitüberschreitung: gesicherten Zustand auf demselben Weg wiederherstellen.
7. Fehlende statische Routen, die vorher vorhanden waren, wieder anlegen. Gelingt das nicht, gibt es eine Warnung.
8. Ist das Ziel DHCP, das Interface verbunden und noch kein Lease vorhanden: Lease ausdrücklich anfordern. Windows tut das
   nach dem Einschalten von DHCP nicht zuverlässig. In der Sandbox blieb das Interface auch mit `Set-NetIPInterface`
   auf einer 169.254-Adresse stehen. Derselbe Schritt folgt nach einem Zurücksetzen auf DHCP.

### Reihenfolge der Schritte

| Ziel statisch | Ziel DHCP |
|---|---|
| 1. DHCP abschalten | 1. Nicht gewünschte persistente Standardrouten entfernen |
| 2. Nicht gewünschte Standardrouten entfernen | 2. DHCP einschalten |
| 3. Nicht gewünschte Adressen entfernen | 3. Manuelle Adressen entfernen |
| 4. Adressen anlegen | |
| 5. Gateways anlegen | |

Danach jeweils Interface-Metrik und DNS.

Beim Wechsel von DHCP auf statisch werden alle Zieladressen neu angelegt, auch wenn die bisherige
Lease-Adresse identisch ist. Sie würde sonst mit dem Lease verschwinden.

### Verwendete Schreiboperationen

| Schritt | Aufruf | Entspricht |
|---|---|---|
| DHCP, Metrik | `ModifyInstance` auf `MSFT_NetIPInterface` (IPv4) | `Set-NetIPInterface` |
| Adresse anlegen | `MSFT_NetIPAddress.Create` | `New-NetIPAddress` |
| Adresse entfernen | `DeleteInstance` | `Remove-NetIPAddress` |
| Gateway / Route anlegen | `MSFT_NetRoute.Create` | `New-NetRoute` |
| Gateway entfernen | `DeleteInstance` | `Remove-NetRoute` |
| DNS | `SetInterfaceDnsSettings` | `Set-DnsClientServerAddress`, `Set-DnsClient` |
| Aktivieren, Deaktivieren, Umbenennen | Methoden von `MSFT_NetAdapter` | `Enable-/Disable-/Rename-NetAdapter` |
| Lease erneuern | `Win32_NetworkAdapterConfiguration.RenewDHCPLease` | `ipconfig /renew` für ein Interface |

Entfernen eines nicht vorhandenen Eintrags gilt als Erfolg. Alle Aufrufe sind auf den Interface-Index
des gewählten Adapters eingeschränkt.

## Was nie verändert wird

- andere Adapter
- IPv6-Adressen, IPv6-Gateways und die IPv6-Bindung (Konfiguration von IPv6 folgt in Phase 2)
- Routen außer Standardrouten des gewählten Interfaces

## DNS-Modi

| Modus | IPv4-DNS | IPv6-DNS |
|---|---|---|
| Unverändert | bleibt | bleibt |
| Automatisch | statische Liste leeren | statische Liste leeren |
| Manuell | Liste setzen, sofern IPv4-Server angegeben | Liste setzen, sofern IPv6-Server angegeben |

Bei „Manuell“ bleibt eine Adressfamilie ohne Angabe unverändert.

## Warnungen

| Warnung | Zeitpunkt |
|---|---|
| Gateway liegt in keinem konfigurierten Subnetz | Eingabe |
| Weiteres verbundenes Interface hat ebenfalls ein Standardgateway | vor dem Anwenden |
| Subnetz überschneidet sich mit dem eines anderen Interfaces | vor dem Anwenden |
| Adresse ist bereits einem anderen Interface zugewiesen | vor dem Anwenden |
| Aktive Remote-Desktop-Verbindung über dieses Interface möglich | vor dem Anwenden |
| Adresse wird im Netzwerk bereits benutzt (Duplicate Address Detection) | nach dem Anwenden |
| Kein DHCP-Lease erhalten | nach dem Anwenden |
| Statische Route konnte nicht erhalten werden | nach dem Anwenden |

## Testen auf einem isolierten System

Tests, die Einstellungen verändern, laufen nur, wenn **alle** Bedingungen erfüllt sind:

- `IPSWITCHER_ALLOW_NETWORK_CHANGES=1`
- `IPSWITCHER_TEST_INTERFACE=<Interface-GUID>`
- der Testprozess hat Administratorrechte

Sonst werden sie übersprungen. Für Windows Sandbox liegt eine fertige Umgebung unter `tests/sandbox/`.
