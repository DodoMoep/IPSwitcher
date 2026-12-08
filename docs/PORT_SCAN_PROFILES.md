# Portprofile

Ein Portprofil ist eine benannte Auswahl von TCP-Ports für den [IP-Scanner](IP_SCANNER.md).

| Mitgeliefert | Ports |
|---|---|
| Standard | 22, 80, 443, 445, 3389 |
| Webserver | 80, 443, 8080, 8443 |
| Windows Server | 135, 139, 445, 3389, 5985, 5986 |
| Linux Server | 22, 80, 443 |
| VoIP | 5060, 5061 |
| Datenbanken | 1433, 3306, 5432, 6379 |
| IP-Kameras | 80, 443, 554, 8000, 8080 |
| Netzwerkmanagement | 22, 23, 80, 443, 830 |

Mitgelieferte Profile lassen sich nicht ändern, aber duplizieren. „Benutzerdefiniert“ steht für frei eingegebene Ports. Wer die
Ports eines gewählten Profils im Scanner ändert, wechselt dorthin; das Profil bleibt, wie es ist.

## Eingabe

Einzelne Ports und Bereiche, getrennt durch Komma, Semikolon oder Leerzeichen: `22, 80, 443, 8000-8100`. Erlaubt sind 1 bis
65535. Doppelte Angaben entfallen, gespeichert wird die kürzeste Schreibweise.

## Eigene Profile

Das Zahnrad neben der Portauswahl öffnet die Verwaltung: anlegen, bearbeiten, duplizieren, löschen, als Favorit markieren,
importieren, exportieren. Favoriten stehen in der Auswahl oben. Das Diskettensymbol speichert die aktuelle Eingabe als Profil.

Eine Exportdatei hat das Format der übrigen Exporte (`IPSwitcher.Export`, Feld `portProfiles`). Der Import ändert nie ein
vorhandenes Profil:

- Gleicher Name und gleiche Ports: wird übersprungen.
- Gleicher Name, andere Ports: wird mit einer Nummer im Namen ergänzt.
- Ungültige Einträge werden übersprungen.

Gespeichert wird in `scanner\port-profiles.json`. Die IDs der mitgelieferten Profile stehen in den Einstellungen der Benutzer und
dürfen sich nicht ändern.
