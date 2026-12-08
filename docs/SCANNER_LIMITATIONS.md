# Grenzen des IP-Scanners

- Nur IPv4. Ein IPv6-Subnetz hat 2⁶⁴ Adressen und lässt sich nicht der Reihe nach prüfen.
- Keine Antwort heißt nicht „frei“. Firewalls, Energiesparmodus und WLAN-Isolation verbergen Geräte.
- Manche Router beantworten ARP stellvertretend für andere (Proxy-ARP). Dann erscheint dieselbe MAC-Adresse bei vielen Adressen.
- Auf VPN-Verbindungen und anderen Interfaces ohne Ethernet gibt es kein ARP und keine MAC-Adressen.
- Höchstens 262.144 Adressen je Scan. Gemessen mit einem simulierten `/16` und 6.500 Geräten: Die Oberfläche bleibt bedienbar, die
  Ergebnisse belegen rund 70 MB. Mit 100 gespeicherten Scans dieser Größe dauert das Lesen des Verlaufs vor dem Start einige Sekunden.
- Das Zeitlimit von ARP legt Windows fest. Ein leeres `/16` dauert damit bei 64 gleichzeitigen Adressen knapp eine Stunde.
- Der Hersteller ergibt sich aus der MAC-Adresse. Diese lässt sich ändern und ist bei vielen Mobilgeräten zufällig.
- Namen aus dem DNS können veraltet sein. Namen aus NetBIOS und mDNS vergibt das Gerät selbst; sie beweisen nichts.
- Nur TCP. Dienste, die allein über UDP laufen, erscheinen nicht, zum Beispiel viele SIP-Telefone trotz des Profils „VoIP“.
- Dienste zu offenen Ports sind aus der Portnummer abgeleitet, nicht geprüft.
- Viele offene Ports können auch von einer Firewall stammen, die jede Verbindung annimmt.
- NetBIOS ist in vielen Netzen abgeschaltet oder durch die Windows-Firewall gesperrt.
- „Freigaben (SMB)“ kann bei einem Gerät ohne Freigaben bis zu einer Minute warten, bevor Windows einen Fehler meldet.
- Geräte ohne bekannte MAC-Adresse werden an der IP-Adresse wiedererkannt. Eigene Namen können deshalb in einem anderen Netz beim
  falschen Gerät erscheinen.
- Geräte mit wechselnder zufälliger MAC-Adresse erscheinen immer wieder als neu.
- mDNS endet am Router. Blockiert eine Firewall auf diesem Rechner die Antworten, bleiben Namen und Dienste leer.
