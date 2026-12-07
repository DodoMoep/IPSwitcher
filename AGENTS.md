# Richtlinien für KI-Entwicklungsagenten

Verbindlich für alle automatisierten Beiträge. Vor Änderungen [ARCHITECTURE.md](ARCHITECTURE.md) und
[ROADMAP.md](ROADMAP.md) lesen.

## Sicherheit hat Vorrang

- **Niemals die Netzwerkkonfiguration des Entwicklungsrechners ändern.** Schreibende Tests laufen nur in einer VM oder
  Windows Sandbox, siehe [docs/NETWORK_CONFIGURATION.md](docs/NETWORK_CONFIGURATION.md). Die Schutzbedingungen dieser
  Tests nicht abschwächen.
- Der Helper bekommt keine generischen Operationen: keine Prozesse, Skripte, Dateipfade oder frei wählbaren CIM-Klassen.
- Jede neue Helper-Anforderung braucht Validierung in `HelperRequestValidator` und Tests mit ungültigen Werten.
- Der Helper schreibt keine Dateien.
- Vor jeder Konfigurationsänderung muss eine Sicherung bestätigt sein.
- Keine Netzwerkverbindung ins Internet ohne ausdrückliche Benutzeraktion oder Zustimmung, keine Telemetrie.

## Architektur

- Abhängigkeiten zeigen nur in Richtung `Core`. `Core` kennt weder Windows noch Dateisystem noch UI.
- Änderungen laufen immer über `InterfaceTarget` → `ConfigurationPlanner` → `ConfigurationExecutor`.
- Interfaces über GUID identifizieren, nie über Index oder Anzeigenamen.
- `Core` liefert Codes. Texte stehen in `Strings.resx` (Englisch) und `Strings.de.resx`; beide immer zusammen pflegen.
- Keine Auswertung lokalisierter Konsolenausgaben.
- Netzwerk- und Dateizugriffe nicht im UI-Thread.

## Code

- Bezeichner und Kommentare Englisch, Dokumentation Deutsch.
- Kommentare erklären das Warum. `.editorconfig` gilt, Warnungen sind Fehler.
- Neue Abhängigkeiten nur mit Begründung in ARCHITECTURE.md. Versionen zentral in `Directory.Packages.props`.
- Persistierte Formate nur additiv ändern oder `schemaVersion` erhöhen und Migration samt Test ergänzen.

## Ablauf

```powershell
dotnet build IPSwitcher.sln
dotnet test IPSwitcher.sln
```

- Nach jeder Aufgabe Build und Tests ausführen.
- Phasen der Reihe nach abschließen, keine Funktionen späterer Phasen vorziehen.
- Eine Aufgabe in ROADMAP.md erst abhaken, wenn sie funktioniert **und** geprüft ist. Nicht Geprüftes dort benennen.
- Benutzerrelevante Änderungen in CHANGELOG.md eintragen.
