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
- *Statische Routen* = persistente Routen außer Standardrouten, IPv4 und IPv6.
- *Temporäre Routen* = weitere aktive Routen, die Windows nicht selbst aus den Adressen ableitet (`Protocol NetMgmt`). Sie
  können von Benutzern, DHCP, Router Advertisements oder VPN stammen und dienen nur dem Abgleich.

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

Danach jeweils IPv6, Routen, Interface-Metrik und DNS.

Beim Wechsel von DHCP auf statisch werden alle Zieladressen neu angelegt, auch wenn die bisherige
Lease-Adresse identisch ist. Sie würde sonst mit dem Lease verschwinden.

### Adapter ohne Verbindung

Ohne Netzwerkkabel merkt sich Windows eine DHCP-Umschaltung über `MSFT_NetIPInterface` nur vor und führt sie erst beim
Einstecken aus. Bis dahin lehnt es ab, statische Adressen dauerhaft zu speichern („Inconsistent parameters PolicyStore
PersistentStore and Dhcp Enabled“). Sie wären nach dem Einstecken verloren. `New-NetIPAddress` hat dasselbe Problem.

Ist das Interface getrennt, setzt IPSwitcher deshalb den gespeicherten Wert `EnableDHCP` unter
`HKLM\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{GUID}`. Er wirkt sofort, und alle weiteren Schritte
laufen wie gewohnt. Ein Vergleich in der Sandbox ergab nach dem Einstecken in beide Richtungen denselben Zustand wie mit
`netsh`. Als Adapter ohne Kabel diente ein TAP-Treiber, dessen Verbindung sich per Software herstellen und trennen lässt.

### Zusätzliche Adressen

`MSFT_NetIPAddress.Create` (und damit `New-NetIPAddress`) **schaltet DHCP stillschweigend ab**, auch mit
`PolicyStore ActiveStore`. Das wurde in der Sandbox nachgewiesen. Ist DHCP aktiv, legt IPSwitcher die Adresse deshalb mit
`AddIPAddress` (iphlpapi) an. DHCP, Lease und Gateway bleiben erhalten, auch nach einem Erneuern. Die Adresse
verschwindet mit dem Neustart des Adapters oder von Windows; darauf weist der Dialog hin.

Vor der Ausführung wird „hinzufügen“ bzw. „entfernen“ in einen vollständigen Zielzustand umgerechnet
(`InterfaceTarget.Resolve`). DHCP, Gateways und vorhandene Adressen gehören damit zur Überprüfung: Ginge etwas davon
verloren, gilt die Änderung als fehlgeschlagen und wird zurückgesetzt.

### Statische Routen

Beim Wechsel eines Profils dürfen nur eigene Routen verschwinden. `ManagedRouteService` führt deshalb in
`managed-routes.json` Buch, welche Routen IPSwitcher je Interface angelegt hat:

- Der Vermerk entsteht *vor* der Änderung. Nach einem Absturz sind übrig gebliebene Routen so noch als eigene erkennbar.
- Ersetzt ein Profil, DHCP oder eine Wiederherstellung die Konfiguration, entfernt IPSwitcher vermerkte Routen, die nicht
  zum neuen Zustand gehören. Die Vorschau zeigt jede einzeln. Reine DNS-Profile und zusätzliche Adressen lassen sie bestehen.
- Gibt es bereits eine Route mit gleichem Ziel und Next Hop, bleibt sie mit ihrer Metrik unverändert und gilt weiter als fremd.
- Beim direkten Bearbeiten eines Interfaces entscheidet der Benutzer: Was er aus der Liste löscht, wird entfernt.
- Der Helper entfernt ausschließlich die in `removedRoutes` genannten Routen. Standardrouten nimmt er dort nicht an.

Lehnt Windows eine Route des Profils ab, gilt die Änderung als fehlgeschlagen und wird zurückgesetzt. Eine aus dem Verlauf
wiederhergestellte Route gilt als fremd, weil ihre Herkunft nicht mehr feststeht. Temporäre Routen stellt der Verlauf nicht wieder her.

### IPv6

Manuelle Adressen und Gateways bestehen wie in den Windows-Dialogen *neben* den automatisch bezogenen.

| Modus | Wirkung |
|---|---|
| Unverändert | nichts |
| Automatisch | manuelle Adressen und Gateways entfernen |
| Manuell | manuelle Adressen und Gateways entsprechen genau dem Profil |

DHCPv6 und Router Discovery werden nicht verändert. Ist IPv6 auf einem Interface abgeschaltet, lehnt IPSwitcher die
Änderung ab, statt es einzuschalten.

### Verwendete Schreiboperationen

| Schritt | Aufruf | Entspricht |
|---|---|---|
| DHCP, Metrik | `ModifyInstance` auf `MSFT_NetIPInterface` (IPv4) | `Set-NetIPInterface` |
| DHCP ohne Verbindung | Registrierungswert `EnableDHCP` des Interfaces | `netsh interface ipv4 set address` |
| Adresse anlegen | `MSFT_NetIPAddress.Create` | `New-NetIPAddress` |
| IPv4-Adresse neben DHCP anlegen | `AddIPAddress` (iphlpapi) | – |
| Adresse entfernen | `DeleteInstance` | `Remove-NetIPAddress` |
| Gateway / Route anlegen | `MSFT_NetRoute.Create` | `New-NetRoute` |
| Gateway / Route entfernen | `DeleteInstance` | `Remove-NetRoute` |
| DNS | `SetInterfaceDnsSettings` | `Set-DnsClientServerAddress`, `Set-DnsClient` |
| Aktivieren, Deaktivieren, Umbenennen | Methoden von `MSFT_NetAdapter` | `Enable-/Disable-/Rename-NetAdapter` |
| Lease erneuern | `Win32_NetworkAdapterConfiguration.RenewDHCPLease` | `ipconfig /renew` für ein Interface |

Entfernen eines nicht vorhandenen Eintrags gilt als Erfolg. Alle Aufrufe sind auf den Interface-Index
des gewählten Adapters eingeschränkt.

## Was nie verändert wird

- andere Adapter
- die IPv6-Bindung, DHCPv6, Router Discovery und automatisch bezogene IPv6-Adressen
- Routen, die IPSwitcher nicht selbst angelegt hat, außer den Standardrouten des gewählten Interfaces

## DNS-Modi

| Modus | IPv4-DNS | IPv6-DNS |
|---|---|---|
| Unverändert | bleibt | bleibt |
| Automatisch | statische Liste leeren | statische Liste leeren |
| Manuell | Liste setzen, sofern IPv4-Server angegeben | Liste setzen, sofern IPv6-Server angegeben |

Bei „Manuell“ bleibt eine Adressfamilie ohne Angabe unverändert.

## Netzwerktools

Sie laufen ohne Administratorrechte und nur auf Anforderung.

| Werkzeug | Umsetzung |
|---|---|
| Ping, Traceroute | `System.Net.NetworkInformation.Ping`; mit Quelladresse `IcmpSendEcho2Ex` (nur IPv4) |
| Port-Test | TCP-Verbindung ohne die eingebauten Wiederholungen (`SIO_TCP_INITIAL_RTO`) |
| DNS-Lookup | eigener Client über UDP, bei gekürzter Antwort TCP |
| DNS-Cache leeren | `MSFT_DNSClientCache.Clear` |
| Tabellen | `MSFT_NetRoute`, `MSFT_NetNeighbor` |

Windows wiederholt einen abgelehnten Verbindungsaufbau zwei Sekunden lang. Ohne die Einstellung sähe ein geschlossener Port
bei kurzem Zeitlimit wie ein gefilterter aus.

Der DNS-Lookup fragt den gewählten Server direkt. Cache, `hosts`-Datei und Suchsuffixe von Windows bleiben außen vor. Das ist
Absicht: Geprüft wird der Server, nicht der Rechner.

## Warnungen

| Warnung | Zeitpunkt |
|---|---|
| Gateway oder Next Hop liegt in keinem konfigurierten Subnetz | Eingabe |
| Weiteres verbundenes Interface hat ebenfalls ein Standardgateway | vor dem Anwenden |
| Subnetz überschneidet sich mit dem eines anderen Interfaces | vor dem Anwenden |
| Adresse ist bereits einem anderen Interface zugewiesen | vor dem Anwenden |
| Aktive Remote-Desktop-Verbindung über dieses Interface möglich | vor dem Anwenden |
| Adresse wird im Netzwerk bereits benutzt (Duplicate Address Detection) | nach dem Anwenden |
| Zusätzliche Adresse gilt neben DHCP nur vorübergehend | vor dem Anwenden |
| Kein DHCP-Lease erhalten | nach dem Anwenden |
| Statische Route konnte nicht erhalten werden | nach dem Anwenden |

## Testen auf einem isolierten System

Tests, die Einstellungen verändern, laufen nur, wenn **alle** Bedingungen erfüllt sind:

- `IPSWITCHER_ALLOW_NETWORK_CHANGES=1`
- `IPSWITCHER_TEST_INTERFACE=<Interface-GUID>`
- der Testprozess hat Administratorrechte

Sonst werden sie übersprungen. Für Windows Sandbox liegt eine fertige Umgebung unter `tests/sandbox/`.
