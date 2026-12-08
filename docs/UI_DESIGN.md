# Entwurf der Benutzeroberfläche

WPF UI mit Navigationsleiste links, Mica-Hintergrund, Light/Dark nach Windows-Einstellung. Mindestgröße 900 × 600.
Im schmalen Fenster klappt die Navigation auf Symbole ein, Karten brechen um.

## Navigation

| Bereich | Phase |
|---|---|
| Übersicht | 1 |
| Netzwerkinterfaces | 1 |
| Profile | 1 |
| Kategorien | 2 |
| IP-Scanner | Nachtrag |
| Netzwerktools | 3 |
| Verlauf (in Phase 1 „Sicherungen“) | 1 / 2 |
| Einstellungen | 1 |
| Über IPSwitcher | 1 |

Bereiche erscheinen erst, wenn sie funktionieren. Es gibt keine Platzhalterseiten.

## Übersicht

```
┌────────────┬──────────────────────────────────────────────────────┐
│ Übersicht  │  Aktive Netzwerkinterfaces                           │
│ Interfaces │  ┌────────────────────────┐ ┌──────────────────────┐ │
│ Profile    │  │ Ethernet     Verbunden │ │ WLAN       Verbunden │ │
│ Sicherungen│  │ 192.168.10.50/24       │ │ 10.0.0.23/24         │ │
│            │  │ Statisch               │ │ DHCP                 │ │
│            │  │ [Profil anwenden][DHCP]│ │ [Profil anwenden]    │ │
│            │  └────────────────────────┘ └──────────────────────┘ │
│ Einstell.  │  Zuletzt verwendete Profile                          │
│ Über       │  Kunde A – Serverraum   192.168.10.50/24  [Anwenden] │
└────────────┴──────────────────────────────────────────────────────┘
```

## Netzwerkinterfaces

```
┌ Liste ───────────────┬ Details ──────────────────────────────────┐
│ ☐ Virtuelle anzeigen │ Ethernet            Verbunden · 1 Gbit/s  │
│ ☐ Inaktive anzeigen  │ [Profil anwenden] [Bearbeiten] [DHCP] [⋯] │
│ ● Ethernet           │ IPv4     192.168.10.50/24 (255.255.255.0) │
│   192.168.10.50      │ Gateway  192.168.10.1                     │
│ ○ WLAN               │ DNS      192.168.10.1 (manuell)           │
│   Getrennt           │ IPv6 · Metrik · MAC · GUID · Index        │
└──────────────────────┴───────────────────────────────────────────┘
```

Das Menü „⋯“ enthält: als Profil speichern, Lease erneuern, umbenennen, aktivieren bzw. deaktivieren.

## Profileditor

Eigenes Fenster mit Abschnitten Allgemein, IPv4, IPv6, DNS, Statische Routen, Erweitert.
Fehler erscheinen sofort während der Eingabe. Speichern ist erst möglich, wenn keine Fehler mehr vorliegen;
Warnungen blockieren nicht. Im Präfixfeld sind `24`, `/24` und `255.255.255.0` gültig.

Dasselbe Fenster dient ohne den Abschnitt „Allgemein“ zum direkten Bearbeiten eines Interfaces.

## Anwenden

```
┌ Profil anwenden ──────────────────────────────────────┐
│ Interface  [ Ethernet                             ▾ ] │
│ Änderungen                                            │
│   DHCP ausschalten                                    │
│   Adresse 192.168.10.50/24 hinzufügen                 │
│   Gateway 192.168.10.1 hinzufügen                     │
│ ⚠ WLAN hat ebenfalls ein Standardgateway.             │
│                       [Abbrechen] [Anwenden (Admin)]  │
└───────────────────────────────────────────────────────┘
```

Vorausgewählt ist das bevorzugte Interface des Profils. Ist es nicht vorhanden, muss der Benutzer wählen.
Der Dialog zeigt die Änderungen vor dem UAC-Dialog und bleibt während der Ausführung mit Fortschritt offen.

Enthält das Profil Adressen, lässt sich zwischen „Konfiguration ersetzen“, „Als zusätzliche Adressen hinzufügen“ und
„Diese Adressen wieder entfernen“ wählen. Während des Countdowns hat kein Knopf die Vorauswahl, damit ein versehentlicher
Tastendruck nichts bestätigt.

## Netzwerktools

Eine Seite mit Reitern: Ping, DNS-Lookup, Port-Test, Traceroute, Subnetzrechner, Routing-Tabelle, ARP / Nachbarn. Ein
kontinuierlicher Ping läuft beim Wechsel der Seite weiter, damit sich ein Profilwechsel beobachten lässt. „Konfiguration
kopieren“ legt alle verbundenen Interfaces als Text in die Zwischenablage.

## IP-Scanner

Oben Interface, Quelladresse und Bereich, darunter Verfahren, Ports und eingeklappte Optionen, dann Aktionen, Filter,
Fortschritt und Tabelle. Details öffnen sich per Doppelklick, alles Weitere steht im Kontextmenü der Zeile. Scanprofil und Scanverlauf stehen
rechts neben dem Titel. Adressen ohne Antwort sind zunächst ausgeblendet. Ein gefundenes Gerät, das beim erneuten Prüfen nicht antwortet,
bleibt sichtbar. Die Tabelle füllt das Fenster; reicht der Platz nicht, scrollt die ganze Seite. Ein Scan läuft beim Wechsel
der Seite weiter.

## Infobereich

Optional bleibt IPSwitcher nach dem Schließen im Infobereich. Das Menü bietet Favoriten und zuletzt verwendete Profile
jeweils mit Auswahl des Interfaces, DHCP, die Wiederherstellung der letzten Konfiguration und „Beenden“. Jede Änderung
führt über den Anwenden-Dialog mit Vorschau. Solange ein Dialog offen ist, holen die Menüpunkte ihn nach vorn.
