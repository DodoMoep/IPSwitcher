# Verfahren des IP-Scanners

Jedes Verfahren lässt sich einzeln abschalten. Ein Gerät gilt als erreichbar, sobald **eines** davon eine Antwort erhält.

| Verfahren | Windows-Schnittstelle | Bindung an das Interface |
|---|---|---|
| Ping | `IcmpSendEcho2Ex` | über die Quelladresse |
| ARP | `SendARP`, ergänzend `MSFT_NetNeighbor` | über die Quelladresse bzw. den Namen des Interfaces |
| TCP-Ports | normaler Verbindungsaufbau (`Socket`) | über die Quelladresse |
| NetBIOS | UDP-Anfrage an Port 137 | über die Quelladresse |
| mDNS | UDP-Multicast an 224.0.0.251, Port 5353 | über Quelladresse und Multicast-Interface |
| Reverse DNS | eigener DNS-Client | bei IPv4-Servern über die Quelladresse, bei IPv6-Servern nicht |

## Ping

Zeitlimit und Zahl der Versuche sind einstellbar. Als Treffer zählt nur eine Antwort *von der geprüften Adresse*. Meldet ein
Router „Ziel nicht erreichbar“ oder antworten andere Geräte auf eine Broadcast-Adresse, ist das kein Treffer.

Viele Firewalls verwerfen Ping. Keine Antwort bedeutet deshalb nicht, dass ein Gerät ausgeschaltet oder eine Adresse frei ist.

## ARP

Findet im lokalen Netz auch Geräte, die Ping verwerfen, und liefert die MAC-Adresse. ARP wird nur für Adressen im Subnetz der
Quelladresse benutzt. Hinter einem Router wäre die MAC-Adresse die des Routers.

Windows wartet bei `SendARP` fest etwa drei Sekunden auf eine Antwort. Ein eigenes Zeitlimit würde nichts beschleunigen,
weil der Aufruf nicht vorzeitig endet.

Antwortet ein Gerät auf Ping, aber nicht auf die ARP-Abfrage, wird die MAC-Adresse am Ende aus der Nachbartabelle ergänzt.
Ein Eintrag dort gilt nicht als Nachweis, dass ein Gerät erreichbar ist.

## TCP-Ports

IPSwitcher baut eine gewöhnliche Verbindung auf und schließt sie sofort wieder. Es werden keine Daten gesendet.

| Zustand | Bedeutung |
|---|---|
| Offen | die Verbindung kam zustande |
| Geschlossen | das Gerät oder eine Firewall hat sie abgelehnt |
| Keine Antwort | innerhalb des Zeitlimits kam nichts zurück; der Port kann trotzdem offen sein |
| Nicht geprüft | der Scan wurde abgebrochen, das Gerät nicht gefunden oder Windows ließ die Verbindung nicht zu (etwa Port 137) |

Ein offener Port gilt als Nachweis eines Geräts, ein geschlossener nicht: Manche Firewalls lehnen Verbindungen auch für Adressen
ab, die niemand benutzt.

Ports und NetBIOS werden nur bei Geräten geprüft, die Ping oder ARP gefunden hat. Für entfernte Netze, in denen Geräte Ping
verwerfen, gibt es die Option „auch bei Adressen ohne Antwort“. Passt weder Ping noch ARP, wird jede Adresse geprüft.

Die Spalte „Dienste“ nennt, was üblicherweise zu einem offenen Port gehört. Ob dort wirklich dieser Dienst läuft, prüft
IPSwitcher nicht.

## NetBIOS

Liefert Computername und Arbeitsgruppe oder Domäne, vor allem von Windows und Samba. Das Protokoll unterscheidet die beiden nicht;
nur bei einem Domänencontroller steht fest, dass es eine Domäne ist. Namen haben höchstens 15 Zeichen. Der eigene Rechner
beantwortet Anfragen an sich selbst nicht.

## mDNS und DNS-SD

Nach der Prüfung der Adressen fragt IPSwitcher einmal das lokale Netz: welche Dienste es gibt, wer sie anbietet und wie die
gefundenen Geräte heißen. Das dauert zwei bis vier Sekunden. Die Anfrage erreicht alle Geräte im lokalen Netz, angezeigt werden nur
Adressen im gewählten Bereich. Router leiten sie nicht weiter.

Ein Dienst wird der Adresse zugeordnet, die das Gerät selbst nennt, sonst dem Absender.

## Hostname

Die Spalte zeigt den ersten verfügbaren Namen aus DNS, NetBIOS und mDNS. „FQDN“ stammt immer aus dem DNS.

## Reverse DNS

Gefragt wird ein DNS-Server des gewählten Interfaces oder ein selbst angegebener. Hat das Interface keinen, entfällt die
Abfrage, statt unbemerkt über ein anderes Interface zu laufen. Abgefragt werden nur gefundene Geräte. Sind alle anderen
Verfahren abgeschaltet, wird jede Adresse abgefragt; ein Name sagt dann nichts über die Erreichbarkeit.

## Status

| Status | Bedeutung |
|---|---|
| Erreichbar | mindestens ein Verfahren bekam eine Antwort |
| Keine Antwort | kein Verfahren bekam eine Antwort |
| Nicht geprüft | kein gewähltes Verfahren passt, etwa nur ARP für eine Adresse hinter einem Router |
| Fehlgeschlagen | Windows konnte die Pakete nicht senden, zum Beispiel weil es keine Route gibt |
