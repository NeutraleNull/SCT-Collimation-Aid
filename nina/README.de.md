# N.I.N.A.-Plugin „SCT-Kollimation“

[English](README.md) · **Deutsch**

Kollimiert ein Schmidt-Cassegrain (klassisches SCT, Meade ACF, Celestron EdgeHD) an defokussierten Sternen im ganzen Feld, im Livebild der Astrokamera. Es zeigt die Drehungen der drei Fangspiegelschrauben in Grad, live während du drehst, und die eines Kamera-Tilters, falls einer vorhanden ist. Für **N.I.N.A. 3.2** (stabil, .NET 8). Das Plugin hat eine eigene Identität (GUID, Plugin-Ordner `SCT-Kollimation`, HTTP-Port 1892) und läuft neben dem Newton- und dem RC-Plugin.

> **Stand: Testversion.** Der Messkern ist gegen die JavaScript-Referenz der Machbarkeitsstudie getestet ([docs/methode.md](../docs/methode.md)) und lief in einer Schleife gegen den Simulator: Zwei Runden aus Empfehlung und Drehen brachten 102 von 104 simulierten Teleskopen aus 13 Typen unter eine halbe Toleranz Koma (dort Abschnitt 8). Das Plugin lief in N.I.N.A. 3.2 unter Windows mit Simulatoren (Kamera im Verzeichnismodus mit simulierten SCT-Bildern, ASCOM-Fokussierer). An einem echten Teleskop lief es noch nicht.

<p align="center">
  <img src="../docs/images/nina-panel-adjust-de.png" width="640" alt="Das Panel SCT-Kollimation in N.I.N.A. beim Justieren: gelbes Banner, Sternfeld mit Koma-Pfeil und komafreiem Punkt, die Urteile für Koma und Kippung und die Drehungen der drei Fangspiegelschrauben">
</p>

## Warum das ganze Feld

Ein SCT hat nur ein Stellglied, den Fangspiegel. Seine Kippung ist praktisch ein reiner Komaknopf: Pro Toleranz Koma verschiebt sie den Astigmatismus um höchstens 0,15 und die Bildfeldkippung um höchstens 0,1 Toleranzen. Ziel ist also einfach **keine Koma in der Sensormitte**; ein Kompromiss über das Feld bringt nichts (Studie, Abschnitt 3).

Die klassische Methode zentriert einen Stern und macht seinen Donut konzentrisch. Beim **klassischen SCT** wächst die Koma aber um 8 µm Lochversatz pro mm ins Feld. Der Stern müsste daher auf **0,2 mm** genau in der Sensormitte stehen und nach jeder Drehung neu zentriert werden. Das Plugin passt alle Donuts des Felds zugleich an und misst die Koma in der Mitte (und den komafreien Punkt) auf etwa 0,1 Toleranzen. Beim **EdgeHD und ACF** ist das Feld von Haus aus komafrei; dort ist ein einzelner, in Software vermessener Donut für die Koma etwa gleich gut. Das Feld liefert zusätzlich die Bildfeldkippung, den Werks-Astigmatismus und den Spiegelshift-Test.

## Installation

**Mit automatischen Updates** (sobald es einen Release gibt): in N.I.N.A. unter **Optionen → Allgemein → Plugin-Repositories → +** die Adresse `https://neutralenull.github.io/SCT-Collimation-Aid/nina` eintragen, dann **Plugins → Verfügbar → SCT-Kollimation → Installieren** und N.I.N.A. neu starten.

**Von Hand:**
1. `SCTKollimation-X.Y.Z.zip` aus den [Releases](https://github.com/NeutraleNull/SCT-Collimation-Aid/releases) laden, oder das CI-Artefakt „SCT-Kollimation-ci-…“ eines Builds im Reiter [Actions](https://github.com/NeutraleNull/SCT-Collimation-Aid/actions), oder das Plugin selbst bauen (siehe Entwicklung).
2. Den Inhalt (`CollimationSCT.dll`, `CollimationSCT.Core.dll` und die `.pdb`-Dateien) nach `%LOCALAPPDATA%\NINA\Plugins\3.0.0\SCT-Kollimation\` kopieren.
3. N.I.N.A. neu starten. Im Reiter „Bildaufnahme“ öffnet das Symbol links neben „Info“ das Panel **SCT-Kollimation**.

Testanleitung: [TESTEN.md](TESTEN.md).

## Einrichtung (Plugins → SCT-Kollimation)

<img src="../docs/images/nina-options-de.png" width="640" alt="Die Optionsseite des Plugins: Teleskopauswahl mit dem Modell, für das sie steht, Optikwerte mit ihrer Quelle, die Fangspiegelschrauben mit Richtung und Drehart, Tilter, Messung">

- **Teleskop:** Celestron C6, C8, C9.25, C11, C14; EdgeHD 8″, 9.25″, 11″, 14″; Meade ACF 8″, 10″, 12″, 14″. Oder ein klassisches bzw. aplanatisches SCT aus Öffnung und Brennweite in N.I.N.A. „Automatisch“ nimmt das klassische SCT mit N.I.N.A.s Öffnung. Der Typ bestimmt Feldkoma, Bildfeldwölbung und Empfindlichkeit des Fangspiegels. Die Designs sind aus den Nenndaten nachgerechnet (Öffnung, Brennweite f/10 bzw. f/11, Obstruktion; Hauptspiegel f/2, beim 9.25″ f/2,5). Das EdgeHD-Whitepaper von Celestron nennt native Brennweiten, die einige Prozent abweichen (EdgeHD 8: 2125 mm, f/10,5); um so viel ändern sich Toleranzen und Drehungen. Einen falschen Typ meldet der Assistent („Feldkoma passt nicht“).
- **Optik aus N.I.N.A.:** Brennweite und Öffnungsverhältnis aus dem Profil, Pixelgröße aus dem Kameratreiber; jeder Wert ist überschreibbar (0 = N.I.N.A.). Mit **Reducer** (z. B. f/6,3) dessen Faktor eintragen (0,63). Das Plugin bildet den Sensor dann in die Brennebene des Teleskops ab (Näherung: reiner Maßstab). Die Feldkoma, die der Reducer ändert, wird gemessen, nicht modelliert.
- **Fangspiegelschrauben, so wie sie im Bild liegen:** Lage von Schraube 1 (0° = oben, im Uhrzeigersinn), ob 2 und 3 im Uhrzeigersinn folgen, Radius (0 = Wert des Teleskops), Gewindesteigung (0 = Wert des Teleskops: 0,5 mm für die M3-Schrauben aktueller Celestron-Tuben, 0,794 mm für 32 Gänge pro Zoll, bei Meade angenommen; andere Schrauben: deren Steigung eintragen). Die Lagen sind Lagen im Bild: Nach dem Drehen der Kamera den Handtest wiederholen.
  - **Festziehen zieht zum Himmel:** Standard bei Celestron, Meade und Bob's Knobs; für Druckschrauben abwählen.
  - **Nur festziehen:** Zwei Schrauben drehen, die dritte bleibt; der Fangspiegel wird nie gelockert. Der Fokus verschiebt sich dabei etwas.
  - **Handtest:** Weit nach innen defokussieren (intrafokal, 6 mm oder mehr, bei 11–14″-Tuben 9 mm: Bei einem stark dejustierten Tubus verzerrt die Koma einen kleinen Donut, bei ±3 mm kann der Winkel 10–25° danebenliegen) und eine Hand an Schraube 1 vor die Öffnung halten: Der Schatten erscheint in den Donuts in Richtung von Schraube 1. Winkel notieren, mit Schraube 2 wiederholen, um die Reihenfolge zu sehen.
- **Kamera-Tilter** (optional): Schrauben wie beim Fangspiegel. Ohne Tilter wird die Bildfeldkippung nur angezeigt.
- **Fokussierer:** „steigende Schritte = rausfahren“. Ein umgekehrt laufender Fokussierer wird ab der ersten Messung mit beiden Seiten erkannt (Bildfeldwölbung und Halterschatten zeigen die Seite) und korrigiert, mit Hinweis; in der Simulation jedes Mal (C8, C11, ACF 8, EdgeHD 8). Mit Reducer-Faktor wird die Wölbung nicht verwendet, dann bleibt nur der schwächere Halterschatten (nicht getestet).
- **Binning** 1×1 bis 4×4 (Standard 2×2), **Seeing** für den Assistenten, **Auslegungs-Seeing** für die Toleranzen (Standard 2″), **HTTP-Schnittstelle** an/aus und Port (Standard **1892**).
- **Sprache:** folgt der Sprache von N.I.N.A. (Deutsch oder Englisch).

## Bedienung

1. Ein sternreiches Feld mit Sternen bis in die Ecken anfahren, scharfstellen, **Start** drücken. Führt die Montierung nicht nach, fragt das Plugin, ob es die Nachführung einschalten soll. Jeder Start beginnt mit einem leeren Messfenster.
2. **Automatischer Ablauf** (braucht einen Fokussierer): Der Fokussierer tastet die Donutgröße ab. **Phase 1** wechselt dann zwischen ±Defokus (Standard ±4 mm: bei den 8″-Tuben ist der Komafehler weniger als halb so groß wie bei ±3 mm; der Assistent korrigiert ihn, bei den 11–14″-Tuben auf 5–8 mm), bis Koma und Kippung auf ein Viertel ihrer Toleranz bekannt sind, höchstens 12 Bilder je Seite. Ergeben 48 Bilder keine Messung von beiden Seiten (zu wenige Donuts, unruhiges Sternfeld), hält das Plugin an, fährt den Fokussierer zurück in den Fokus und nennt den Grund. **Phase 2** hält den Fokussierer auf einer Seite, während du den Fangspiegel drehst. Eine Seite liefert die Koma direkt, denn der Halter sitzt an der Aperturblende und sein Schatten wandert kaum. Ist das Teleskop 3 Bilder lang ruhig, wird die andere Seite für die Kippung nachgemessen. Sind beide Seiten vollständig, ruht der Fokussierer; solange niemand das Teleskop berührt, wird die andere Seite nur alle 30 Bilder erneuert. „Neu vermessen“ startet Phase 1 neu.
3. **Manuell mit Fokussierer:** Mit „Andere Fokusseite“ wechselst du zwischen den Seiten. **Ohne Fokussierer** (Fokusknopf): auf eine beliebige Seite defokussieren; das Plugin misst dann nur die Koma, und mehr braucht der Fangspiegel nicht.
4. Die Schrauben nach der Liste drehen: **↻ festziehen / ↺ lösen**. Eine Toleranz Koma sind etwa **3° an einer Schraube** (2,6–4,1° je nach Teleskop), die Drehungen sind also klein. Nie alle drei Schrauben gleichzeitig lösen. Der **Wackelschutz** verwirft Bilder, solange das Teleskop schwingt, und startet das Fenster nach einem Feldsprung neu. Eine Drehung über etwa 1–1,5° versetzt das Sternfeld weit genug (eine Fangspiegelschraube verschiebt es um 4–10″ je Grad); nach einer kleineren Drehung oder am Tilter **Gedreht** klicken. Ein langsam wanderndes Feld (ungeführte Montierung, ungenaue Polausrichtung, periodischer Fehler) verfolgt der Wackelschutz bis etwa 0,75″ pro Sekunde, bei 3,5 wie bei 8 s je Bild; nur plötzliche Sprünge gelten als Drehung. Einem schnellen periodischen Fehler (Periode unter etwa 5 min) folgt er bei langem Bildtakt schlechter. Grenze: Eine sehr langsam gedrehte Schraube, die den Tubus nicht wackeln lässt (einige Grad über eine Minute), sieht wie Drift aus: zügig drehen oder danach **Gedreht** klicken. **Gedreht** behält die bisher gelernte Drift als Startwert und lernt sie aus den nächsten Bildern neu; eine für Drift gehaltene langsame Drehung ist damit vergessen.

**Spiegelshift:** Fokussiert das Teleskop durch Verschieben des Hauptspiegels, kann der Spiegel zwischen den Fokusseiten kippen. Eine Toleranz Koma entspricht etwa 60–80″ Bildversatz (Studie). Das Plugin vergleicht die Koma der beiden Seiten und den Bildversatz zwischen ihnen und warnt bei mehr als 0,75 Toleranzen Unterschied. Abhilfe: Spiegel arretieren und mit einem externen Fokussierer arbeiten, oder den Fokus immer aus derselben Richtung anfahren (Overshoot im Fokussierer).

**Das Panel:** Schrittleiste und Banner (gelb: du bist dran, grau: nicht anfassen, grün: fertig), die Vorschau (Donut-Fits, Koma-Pfeil, beim klassischen SCT der komafreie Punkt mit Toleranzkreis, Kippungspfeil), die Urteile (Koma in Bogensekunden Schweiflänge, Kippung in mrad, jeweils ✓ oder das Vielfache der Toleranz), der Fangspiegel (und Tilter) mit Platte und Schraubenliste und die Hinweise, bei denen du etwas tun musst. Unter „Details“ stehen:
- Koma, komafreier Punkt und Kippung mit ihren Toleranzen;
- der Koma-Unterschied zwischen den Fokusseiten;
- konstanter Astigmatismus (verspannte Optik) und Astigmatismus zum Rand (Werksjustierung);
- Feldkoma gemessen gegen das Modell, Bildfeldwölbung;
- Messart, Optik und alle Hinweise.

## HTTP-Schnittstelle (Tablet, Browser)

Eigener Server auf Port **1892** (CORS, keine Abhängigkeiten, abschaltbar). Endpunkte und Felder wie in der [englischen Fassung](README.md#http-interface-tablet-browser) beschrieben, Präfix `/api/sct-collimation/`. Positive Grad bedeuten Festziehen.

## Entwicklung

| Projekt | Inhalt |
|---|---|
| `src/CollimationSCT.Core` | Messkern ohne N.I.N.A. (net8.0): SCT-Raytracer und Designs (klassisch, ACF, EdgeHD-Typ), Donut-Analyse, Feldmodelle, Löser, Wackelschutz, Assistent (DE/EN), Sitzung, Ablauf, HTTP-Server |
| `src/CollimationSCT.Plugin` | Plugin (net8.0-windows, WPF): Manifest, Panel mit Messschleife, Texte DE/EN, Einstellungen pro Profil, HTTP-Anbindung, Advanced-API-Brücke |
| `tests/CollimationSCT.Core.Tests` | xUnit |

```bash
node ../experiments/export_fixtures.mjs
```

```bash
node ../experiments/export_optics_fixtures.mjs
```

```bash
dotnet build -c Release
```

```bash
dotnet test -c Release
```

Die Tests prüfen:
- Raytracer und Designs aller Presets gegen JS;
- den Löser (Jacobi-Matrix, Toleranzen, Schraubendrehungen);
- die Messkette auf simulierten Bildern gegen die JS-Ergebnisse und gegen die Wahrheit;
- die Erkennung vertauschter Fokusseiten, den Wackelschutz und den Ablauf;
- den Assistenten, Grenzfälle und den HTTP-Server.

## Unterschiede zum RC-Plugin

- **Ein Stellglied:** der Fangspiegel (2×2-Lösung auf der Koma), optional der Tilter. Es gibt keinen Hauptspiegel und kein Astigmatismus-Zentrum.
- **Eine Fokusseite reicht für die Koma, ohne Kalibrierung.** Kippung und Astigmatismus brauchen beide Seiten.
- **Feldkoma und quadratische Terme** im Lochversatz-Fit (klassisches SCT) und der komafreie Punkt.
- **σ-ungerade Größenterme:** Der Kegelwinkel ändert sich über das Feld; die Kippung wird so angepasst, dass er nicht in sie einfließt.
- **Spiegelshift-Test**, **Teleskop-Presets**, Schraubenrichtung und „nur festziehen“ für Zugschrauben.
- **Ohne Fokussierer:** nur Koma. Das RC-Plugin liest die Fokusseite aus den Bildern ab, aber dafür wandert der Halterschatten eines SCT zu wenig.

## Offene Punkte

- **Lauf an einem echten SCT** (bisher nur N.I.N.A. mit Simulatoren).
- **Prüfung an echten Daten:** Intra-/Extra-FITS-Serien, vor und nach einer gedrehten Schraube, mit arretiertem und freiem Spiegel.
- Echte Reducer (eigene Koma und Wölbung, Maßstab), echte EdgeHD-Korrektordaten (die Designs hier sind nachgerechnet).
- **Sicherheit:** Die HTTP-Schnittstelle hat keine Anmeldung; abschalten, wenn sie nicht gebraucht wird.
