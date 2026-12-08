# Sicherheitskonzept

## Grundsätze

- `IPSwitcher.exe` läuft mit normalen Benutzerrechten. Alles Lesen funktioniert ohne Erhöhung.
- Nur `IPSwitcher.ElevatedHelper.exe` verlangt Administratorrechte, jeweils für **eine** Operation.
- Der Helper kennt eine feste Liste typisierter Operationen. Er startet keine Prozesse, führt keine Skripte aus
  und nimmt keine Befehle, Pfade oder Klassennamen entgegen.
- Keine Telemetrie. Netzwerkverbindungen entstehen nur durch die Werkzeuge, den IP-Scanner, den Download der
  Herstellerdaten und die Update-Suche. Automatische Downloads und die automatische Suche sind ausgeschaltet, bis der
  Benutzer sie einschaltet.

## Operationen des Helpers

| Anforderung | Parameter |
|---|---|
| `applyConfiguration` | Interface-GUID, Zielzustand (Adressen, Gateways, Metrik, DNS, anzulegende und zu entfernende Routen), Bestätigungszeit |
| `setAdapterState` | Interface-GUID, ein/aus |
| `renameAdapter` | Interface-GUID, neuer Name |
| `renewDhcpLease` | Interface-GUID |

Wiederherstellen ist `applyConfiguration` mit dem gesicherten Zustand als Ziel.

## Ablauf

```
IPSwitcher.exe                                   ElevatedHelper
  Pipe mit Zufallsnamen öffnen
  Helper über UAC starten (Pipe-Name, PID) ────►  Argumente prüfen, verbinden
  Prozess-ID des Clients prüfen                   Prozess-ID und Programmpfad des Servers prüfen
  Anforderung senden ──────────────────────────►  erneut vollständig validieren
                      ◄────────────────────────   Sicherung (Ist-Zustand)
  Sicherung auf Datenträger schreiben
  Bestätigung ─────────────────────────────────►  anwenden, prüfen, ggf. zurücksetzen
                      ◄────────────────────────   Ergebnis
                                                  Prozessende
```

Mit Bestätigungszeit wartet der Helper nach dem Anwenden auf `changeConfirmation` und setzt sonst zurück, siehe
[RECOVERY.md](RECOVERY.md). Nur in diesem Fall läuft er bis zu fünf Minuten weiter. Er nimmt dabei ausschließlich diese
eine Nachricht an.

## Maßnahmen

| Risiko | Maßnahme |
|---|---|
| Fremder Prozess gibt sich als Helper oder App aus | Zufälliger Pipe-Name, nur eine Instanz, gegenseitige Prüfung der Prozess-ID, Pfadprüfung auf `IPSwitcher.exe` im selben Verzeichnis |
| Zugriff anderer Benutzer oder über das Netzwerk | Pipe-Berechtigung nur für den Benutzer und Administratoren, Netzwerkanmeldungen ausdrücklich verweigert |
| App übernimmt die Identität des Helpers | Helper verbindet sich mit Stufe „Identification“, Impersonation ist nicht möglich |
| Manipulierte oder fehlerhafte Anforderung | Geschlossene Menge von Nachrichtentypen, unbekannte Felder werden abgelehnt, Größenlimit, vollständige Validierung im Helper |
| Einschleusen von Befehlen | Es gibt keinen Befehlstext. Werte gehen als typisierte Parameter an CIM bzw. iphlpapi |
| Erhöhter Schreibzugriff auf Benutzerverzeichnisse | Der Helper schreibt keine Dateien. In der Registrierung ändert er nur `EnableDHCP` des gewählten Interfaces; der Pfad entsteht aus der GUID |
| Manipulierte Importdatei | Reine Daten mit fester Kennung und Größenlimit; jedes Profil wird wie eine Eingabe geprüft, ungültige werden ausgelassen |
| Manipulierte DNS-Antwort | Längen und Verweise werden geprüft, Steuerzeichen ersetzt; Antworten anderer Absender verwirft Windows |
| Scan über das falsche Interface | Ping, ARP, TCP, NetBIOS, mDNS und DNS an IPv4-Server sind an die Quelladresse gebunden. Ändert sich das Interface, endet der Scan |
| Überlastung eines Netzes durch Scans | Grenzen für Parallelität, Rate und Anzahl; Rückfrage bei großen Bereichen und fremden Netzen |
| Manipulierte Antworten gescannter Geräte | Längen und Verweise werden geprüft, Steuer- und Richtungszeichen ersetzt, die Datenmenge ist begrenzt |
| Einschleusen von Befehlen über das Kontextmenü | Feste Windows-Programme; übergeben werden nur IP-Adresse, Portnummer und ein geprüfter Benutzername, nie ein Name vom Gerät |
| Formeln oder Skripte in exportierten Scans | CSV-Zellen können keine Formel sein, HTML wird kodiert und verbietet Skripte |
| Manipulierter gespeicherter Scan | Ungültige Adressen werden beim Lesen verworfen, Grenzen neu angewendet; Wiederholen fragt wie jeder Scan nach |
| Manipulierte Herstellerliste | Nur HTTPS, Größenlimit, feste Kopfzeile; Steuerzeichen werden entfernt und Namen gekürzt |
| Hängender Helper | Zeitlimits für Verbindung und jede erwartete Nachricht |

Die Pipe-Berechtigung schließt Administratoren ein, weil in Firmenumgebungen oft ein *anderes*
Administratorkonto im UAC-Dialog angegeben wird. Der Helper läuft dann unter diesem Konto.

## Updates

1. Die App fragt die neueste Version des fest eingebauten GitHub-Repositorys ab, Vorabversionen nur mit gesetztem Haken. Übertragen wird nur die Anfrage mit der
   installierten Version in der Kennung.
2. Heruntergeladen wird erst nach einem Klick, nur über HTTPS und nur von Adressen dieses Repositorys.
3. Die Datei muss zur Prüfsumme in `SHA256SUMS.txt` passen, sonst wird sie gelöscht.
4. Der Installer startet erst nach einer weiteren Bestätigung und mit sichtbarer Oberfläche. Unmittelbar davor wird die
   Prüfsumme erneut geprüft, während die Datei gegen Änderungen gesperrt ist.
5. Ist die laufende App signiert, muss der Installer eine gültige Signatur desselben Herausgebers tragen.

Prüfsumme und Datei stammen aus derselben Quelle. Sie schützt vor beschädigten und unterwegs veränderten Dateien, aber nicht
vor einer Übernahme des GitHub-Kontos. Dagegen hilft erst die Signatur.

Der Workflow für Releases bindet fremde Actions über ihren Commit ein. Nur der letzte Schritt hat Schreibrechte.

## Grenzen

- Schadsoftware, die bereits unter demselben Benutzer läuft, kann die App selbst manipulieren. Der UAC-Dialog und
  die Validierung begrenzen den Schaden auf Netzwerkeinstellungen.
- Die Pfadprüfung ist nur so stark wie der Schutz des Installationsverzeichnisses. Unter `C:\Program Files` ist er
  gegeben. Ein benutzerbeschreibbares Verzeichnis (portabler Modus) schützt nicht vor dem Austausch der Dateien.
- Ohne Codesignatur zeigt UAC „Unbekannter Herausgeber“. Die Signierung ist vorbereitet, siehe [RELEASE.md](RELEASE.md).

## IP-Scanner

Der Scanner läuft mit normalen Benutzerrechten und ohne den Helper. Er startet nur auf Knopfdruck, meldet sich an keinem Gerät
an und sucht keine Schwachstellen. Ergebnisse verlassen den Rechner nicht; Hersteller werden lokal nachgeschlagen.

„Öffnen“ im Kontextmenü startet ein anderes Programm und damit dessen eigene Anmeldung. Beim Öffnen von Freigaben (SMB) meldet
sich Windows automatisch mit dem aktuellen Konto an. Ein bösartiges Gerät könnte diese Anmeldung mitschneiden; der Menüeintrag
weist darauf hin.

## Gespeicherte Daten

Profile, Sicherungen und Protokolle liegen unverschlüsselt unter `%LOCALAPPDATA%\IPSwitcher\`. Sie enthalten IP- und
MAC-Adressen und damit gegebenenfalls Informationen über Kundennetze, aber keine Zugangsdaten. Exportdateien enthalten dieselben Angaben, einschließlich des bevorzugten Interfaces.

Der Scanverlauf enthält Listen der Geräte in gescannten Netzen mit Namen und offenen Ports. Wer das nicht auf dem Rechner haben möchte,
schaltet das Speichern in den Einstellungen aus und löscht vorhandene Scans im Scanverlauf.

Der Autostart ist ein Eintrag unter `HKEY_CURRENT_USER\...\Run` und startet die App ohne Administratorrechte.
