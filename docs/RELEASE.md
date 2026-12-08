# Veröffentlichung

## Einmalig einrichten

1. Repository `IPSwitcher` auf GitHub anlegen und `main` übertragen. Die Update-Suche der App liest ohne Anmeldung und
   funktioniert deshalb nur bei einem **öffentlichen** Repository.
2. Lizenzen neuer Abhängigkeiten prüfen: Sie müssen die Weitergabe erlauben und zur [GPL 3.0](../LICENSE) passen.
3. Optional die Codesignierung einrichten, siehe unten.

## Version veröffentlichen

Nächste Version ist **1.1.0**, weil der IP-Scanner eine neue Funktion ist. Eine einmal veröffentlichte Nummer wird nie
wiederverwendet. Vor der endgültigen Version empfiehlt sich eine Vorabversion `v1.1.0-rc.1`; sie übernimmt den Abschnitt
„Unveröffentlicht“ aus dem Changelog, Schritt 2 entfällt dann.

> Version 1.0.0-rc.1 startet nicht, wenn das helle oder dunkle Design fest gewählt ist. Abhilfe: 1.1.0 darüber installieren.

1. Offene Freigabekriterien in [ROADMAP.md](../ROADMAP.md) prüfen.
2. In [CHANGELOG.md](../CHANGELOG.md) den Abschnitt „Unveröffentlicht“ in `## [1.0.0] – JJJJ-MM-TT` umbenennen und darüber
   einen neuen leeren anlegen. Ohne eigenen Abschnitt bricht der Workflow ab.
3. Änderung committen und übertragen, dann den Tag setzen:

```powershell
git tag v1.0.0
```

```powershell
git push origin v1.0.0
```

Der Workflow `release.yml` testet, baut die Pakete für x64 und ARM64 und veröffentlicht sie. Ein Tag mit Zusatz wie
`v1.1.0-rc.1` wird als Vorabversion veröffentlicht. Die App bietet
Vorabversionen nur an, wenn unter „Über IPSwitcher“ der Haken „Vorabversionen einbeziehen“ gesetzt ist. Ohne eigene Entscheidung ist
er bei einer installierten Vorabversion gesetzt, bei einer endgültigen nicht. 1.0.0-rc.1 und 1.1.0-rc.1 kennen den Haken noch nicht
und finden nur endgültige Versionen.

| Datei | Inhalt |
|---|---|
| `IPSwitcher-Setup-v1.0.0-x64.exe`, `-arm64.exe` | Installationsprogramm |
| `IPSwitcher-Portable-v1.0.0-x64.zip`, `-arm64.zip` | Portable Version |
| `SHA256SUMS.txt` | Prüfsummen; ohne diese Datei lehnt die App ein Update ab |

## Pakete lokal bauen

```powershell
./installer/Build-Release.ps1 -Version 1.0.0 -Repository <Besitzer>/IPSwitcher
```

Für den Installer wird [Inno Setup 6](https://jrsoftware.org/isinfo.php) benötigt. Mit `-SkipInstaller` entsteht nur das
ZIP-Paket, mit `-Architecture arm64` die ARM64-Version. Ohne `-Repository` ist die Update-Funktion ausgeblendet.

## Codesignierung

Ohne Signatur warnt Windows SmartScreen vor dem Installer, und die UAC-Abfrage zeigt „Unbekannter Herausgeber“.

- **GitHub:** Zertifikat als Secrets `SIGN_CERTIFICATE_BASE64` (PFX, Base64) und `SIGN_CERTIFICATE_PASSWORD` hinterlegen.
- **Lokal:** `IPSWITCHER_SIGN_THUMBPRINT` auf den Fingerabdruck eines Zertifikats im eigenen Zertifikatspeicher setzen. Das
  geht auch mit Hardware-Token.

Neue Zertifikate werden meist nur noch auf Hardware oder als Cloud-Dienst ausgegeben. Für einen Cloud-Dienst muss
`Add-Signature` in `Build-Release.ps1` angepasst werden.

Ist die laufende App signiert, nimmt sie nur noch Updates desselben Herausgebers an. Ändert sich der Name im Zertifikat,
müssen Benutzer einmal von Hand aktualisieren.
