# Scanverlauf, Vergleich und Export

## Verlauf

Jeder abgeschlossene Scan wird gespeichert, solange das in den Einstellungen unter „IP-Scanner“ eingeschaltet ist. Abgebrochene
Scans werden nur auf Wunsch gespeichert. Das erneute Prüfen einer Auswahl ist kein eigener Eintrag.

Der Knopf „Scanverlauf“ im Scanner öffnet die Liste:

| Aktion | Verhalten |
|---|---|
| Ergebnisse anzeigen | zeigt den Scan in der Tabelle des Scanners, mit allen Filtern und dem Export |
| Wiederholen | übernimmt die damaligen Einstellungen und startet. Fehlt das Interface, startet nichts |
| Vergleichen | für genau zwei ausgewählte Scans |
| Löschen | endgültig, nach Rückfrage |

Beim Speichern und beim Öffnen der Liste werden Scans gelöscht, die zu alt oder zu viele sind. Standard: höchstens 100 Scans, keiner
älter als 365 Tage.

### Dateien

`scanner\history\` enthält eine Datei je Scan. Der Name beginnt mit der UTC-Zeit des Starts. Gespeichert werden nur Adressen, über
die etwas bekannt ist. Alle übrigen Adressen im Feld `checked` haben nicht geantwortet. Deshalb bleibt auch ein `/16` klein.

IPSwitcher hält nie mehr als einen gespeicherten Scan mit Ergebnissen im Speicher, beim Vergleich zwei. Eine beschädigte Datei wird
übersprungen.

## Neue und bekannte Geräte

Ein Gerät gilt als **neu**, wenn es in keinem früheren gespeicherten Scan vorkommt. „Zuerst gesehen“ und „Zuletzt gesehen“ stammen
ebenfalls aus dem Verlauf. Wer Scans löscht, setzt dieses Wissen zurück.

Erkannt wird ein Gerät an der MAC-Adresse, auch wenn es eine andere IP-Adresse bekommt. Geräte hinter einem Router haben nur ihre
IP-Adresse. Sie kann in einem anderen Netz zu einem anderen Gerät gehören.

## Eigene Namen und Beschreibungen

Ein Doppelklick auf ein Gerät öffnet die Details mit den Feldern „Eigener Name“ und „Beschreibung“. Für die Zuordnung gilt dieselbe
Regel. Das Fenster nennt, woran das Gerät erkannt wird.

## Vergleich

Zwei Geräte gelten als dasselbe, in dieser Reihenfolge:

1. gleiche IP-Adresse und kein Widerspruch bei der MAC-Adresse,
2. gleiche MAC-Adresse, sofern sie in beiden Scans nur einmal vorkommt: Die IP-Adresse hat sich geändert,
3. gleiche IP-Adresse: Die MAC-Adresse hat sich geändert, dort steht vermutlich ein anderes Gerät.

Verglichen wird nur, was beide Scans geprüft haben:

- Ein Gerät ist nur neu oder fehlt nur, wenn der andere Scan seine Adresse geprüft hat.
- Ports zählen nur, wenn beide Scans sie geprüft haben.
- Kennt nur ein Scan einen Namen oder eine MAC-Adresse, ist das keine Änderung.

Unterschieden sich Verfahren oder Adressen, weist das Fenster darauf hin. Ein Gerät, das Ping verwirft, fehlt zum Beispiel in einem
Scan ohne ARP.

## Export

Umfang: sichtbare, ausgewählte, erreichbare oder alle Zeilen.

| Format | Inhalt |
|---|---|
| CSV | sichtbare Spalten in ihrer Reihenfolge, UTF-8 mit Kennung, Trennzeichen der Windows-Region, damit Excel die Datei direkt öffnet |
| HTML | dieselben Spalten als Seite ohne Skripte und ohne nachgeladene Inhalte |
| JSON | alle Angaben mit festen englischen Feldnamen, für andere Programme |

Namen und Dienste bestimmt das gescannte Gerät, also möglicherweise ein Angreifer:

- **CSV:** Zellen, die mit `=`, `+`, `-` oder `@` beginnen, erhalten ein Hochkomma davor. Excel führt sie dann nicht als Formel aus.
- **HTML:** Aller Text wird kodiert. Zusätzlich verbietet eine Content Security Policy Skripte.

Die JSON-Datei trägt `kind: "IPSwitcher.Scan"` und `schemaVersion`. Vorhandene Felder behalten Namen und Bedeutung, damit sich später
eine Übernahme in IPAM-Systeme darauf stützen kann.
