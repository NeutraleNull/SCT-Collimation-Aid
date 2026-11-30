# SCT-Kollimation am Stern

[English](README.md) · **Deutsch**

Kollimiert ein **Schmidt-Cassegrain-Teleskop** (klassisches SCT, Meade ACF, Celestron EdgeHD) an den defokussierten Sternen im ganzen Feld des Live-Bilds deiner Astrokamera und sagt dir, welche Fangspiegelschraube du um wie viel Grad drehen musst (und den Kamera-Tilter, falls du einen hast). Es ist ein Plugin für [N.I.N.A.](https://nighttime-imaging.eu/) und lässt sich auch vom Tablet über [Touch 'N' Stars](https://github.com/Touch-N-Stars/Touch-N-Stars) bedienen. Schwesterprojekt der Kollimationshilfen für [Newton](https://github.com/NeutraleNull/Newton-Star-Collimation-Aid) und [RC](https://github.com/NeutraleNull/RC-Star-Collimation-Aid); alle drei Plugins lassen sich nebeneinander installieren.

<p align="center">
  <img src="docs/images/nina-panel-adjust-de.png" width="640" alt="Das Panel SCT-Kollimation in N.I.N.A. beim Justieren: gelbes Banner, Sternfeld mit Koma-Pfeil und komafreiem Punkt, die Urteile für Koma und Kippung und die Drehungen der drei Fangspiegelschrauben">
</p>

> **Stand: Testversion.** Physik, Messung und Genauigkeit sind in der Simulation untersucht, und der Messkern des Plugins ist in einer Schleife gegen den Simulator gelaufen: Er misst, der simulierte Nutzer dreht die Schrauben wie empfohlen, und so weiter. Das Plugin lief in N.I.N.A. 3.2 unter Windows mit Simulatoren (Kamera mit simulierten SCT-Bildern, ASCOM-Fokussierer). An einem **echten Teleskop lief es noch nicht**. Dafür suchen wir Tester.

## Warum das ganze Feld

- Ein SCT hat ein Justierelement, den **Fangspiegel**. Seine Kippung ist praktisch ein reiner Koma-Regler: Ziel ist null Koma in der Sensormitte, ein Kompromiss über das Feld bringt nichts.
- Beim **klassischen SCT** wächst die Koma um 8 µm Lochversatz pro mm über das Feld. Einen Stern zu zentrieren und seinen Donut konzentrisch zu machen, klappt nur, wenn der Stern auf 0,2 mm genau in der Sensormitte steht, und nach jeder Drehung springt er wieder weg. Die Feldmessung passt alle Donuts zugleich an und findet die Koma in der Mitte und den **komafreien Punkt**.
- Beim **EdgeHD oder ACF** ist das Feld von Haus aus komafrei; dort ist ein einzelner, per Software vermessener Donut für die Koma etwa gleich gut. Das Feld liefert, was ein Donut nicht sieht: die **Bildfeldkippung** (Kamera, Werk), den **Werks-Astigmatismus** und den **Spiegelshift**, wenn beim Fokussieren der Hauptspiegel wandert.

## Was gemessen wird

| Größe | Erkennbar an | Justiert mit |
|---|---|---|
| **Koma** in der Sensormitte | das Loch in jedem Donut sitzt versetzt, intra- und extrafokal gleich | den drei Fangspiegelschrauben |
| **komafreier Punkt** (klassisches SCT) | wo auf dem Sensor die Feldkoma die Koma aufhebt | dem Fangspiegel |
| **Bildfeldkippung T** | die Donuts werden zu einer Feldseite hin größer (beide Fokusseiten) | dem Kamera-Tilter |
| Astigmatismus (konstant, zum Rand), Feldkoma gegen das Modell, Spiegelshift | verspannte Optik, Werksjustierung, falscher Teleskoptyp, Hauptspiegel wandert zwischen den Fokusseiten | nicht mit dem Fangspiegel: wird gemeldet |

Bei einem 8″-SCT mit APS-C-Kamera und 2″ Seeing misst das Verfahren nahe der Justierung die Koma in einer Minute auf 0,08–0,13 Toleranzen (0,5–0,75 µm Lochversatz), die Bildfeldkippung auf 0,03–0,11 Toleranzen. Mit dem eigenen Messkern des Plugins in einer Schleife gegen den Simulator brachten zwei Runden von je etwa einer Minute 102 von 104 simulierten Teleskopen aus 13 Typen unter eine halbe Toleranz Koma (Median 0,19), obwohl der simulierte Nutzer die Schrauben mit Fehler drehte. Eine Toleranz Koma sind etwa 3° an einer Schraube (M3 × 0,5 bei aktuellen Celestron-Tuben).

- **Eine Fokusseite reicht für die Koma** (der Schatten des Fangspiegelhalters wandert kaum mit der Feldposition), daher bleibt der Fokussierer beim Drehen auf einer Seite. Kippung und Astigmatismus brauchen beide Seiten.
- **Wackelschutz:** Bilder, in denen das Teleskop wackelt, werden verworfen; ein Feldsprung nach dem Drehen startet die Messung von selbst neu.
- **Mess-Assistent:** schlägt Defokus und Belichtung vor und weist auf das hin, was Kollimation nicht beheben kann.

Methode, Physik und alle Simulationsergebnisse: **[docs/methode.md](docs/methode.md)** ([English](docs/method.md)).

## Ausprobieren

- **Web-Demo** (Simulator plus die echte Auswertung, im Browser): **https://neutralenull.github.io/SCT-Collimation-Aid/** (Quelle: `demo/`). Sie simuliert ein dejustiertes SCT und zeigt, was das Plugin messen und empfehlen würde. Lokal aus dem Repository-Hauptordner starten:

  ```bash
  python3 -m http.server 8000
  ```

  und `http://localhost:8000/demo/` öffnen.


- **N.I.N.A.-Plugin:** siehe **[nina/README.de.md](nina/README.de.md)** (Installation, Teleskopwahl, Einrichten der Schraubenlage mit dem Handtest, Bedienung, HTTP-Schnittstelle auf Port 1892).
- **Touch 'N' Stars:** eine Plugin-Seite zum Einbauen in Touch 'N' Stars: **[nina/touch-n-stars/README.de.md](nina/touch-n-stars/README.de.md)**.

## Aufbau des Repositorys

| Ordner | Inhalt |
|---|---|
| `core/` | Referenzimplementierung in JavaScript (ES-Module, ohne Abhängigkeiten, Node und Browser). **Simulator:** exakter Raytracer eines dejustierten SCT (Schmidtplatte, Fangspiegelhalter, Blenden, Korrektor nach EdgeHD-Art), die Designs und Presets, physikalisches Seeing, Bildberechnung. **Messung:** Donut-Analyse, Feldmodelle, Löser, Toleranzen |
| `demo/` | Web-Demo für GitHub Pages: Simulator plus Messung im Browser (nutzt `core/`) |
| `experiments/` | Simulationsstudien hinter den Zahlen in `docs/methode.md`, die Monte-Carlo-Schleife mit dem Plugin, Export der Testbilder für die C#-Tests, Touch-'N'-Stars-Texte |
| `nina/` | N.I.N.A.-Plugin (C#): Messkern (Port von `core/`), Plugin, Tests, der Simulationsläufer für die Monte-Carlo-Schleife, Touch-'N'-Stars-Seite |
| `docs/` | Methode und Ergebnisse, Screenshots |
| `.github/` | CI, automatische Releases, Pages-Bereitstellung |

## Entwicklung

Voraussetzungen: Node 22, .NET 10 SDK (baut auch unter Linux). Testbilder und Referenzwerte, die der C#-Kern aus der JavaScript-Referenz nachrechnen muss, erzeugen:

```bash
node experiments/export_fixtures.mjs
```

```bash
node experiments/export_optics_fixtures.mjs
```

Bauen und testen:

```bash
cd nina && dotnet build -c Release && dotnet test -c Release
```

Nach einer Änderung an den Texten des Assistenten (`AdvisorTexts` in `nina/src/CollimationSCT.Core/Advisor.cs`) die Touch-'N'-Stars-Texte aus dem Build neu erzeugen (die CI prüft, dass sie passen):

```bash
node experiments/tns_locales.mjs
```

Experimente schreiben nach `results/` (nicht versioniert), zum Beispiel:

```bash
node experiments/sensitivity.mjs scope=all
```

```bash
node experiments/plugin_mc.mjs scope=c8 trials=2
```

Welches Skript welche Tabelle erzeugt, steht am Ende von [docs/methode.md](docs/methode.md).

## Automatisierung (GitHub Actions)

| Workflow | Auslöser | Ergebnis |
|---|---|---|
| `ci.yml` | jeder Push / Pull-Request | JS-Prüfungen, Testbilder, Build, Tests, Touch-'N'-Stars-Texte; das Plugin als Build-Artefakt zum Ausprobieren |
| `release.yml` | Tag `vX.Y.Z` pushen **oder** im Actions-Reiter „Release“ mit Versionsnummer starten | Build mit Versionsnummer, Tests, GitHub-Release mit Plugin-ZIP und `manifest.json`; 0.x-Versionen als Vorabversion. Startet danach `pages.yml` |
| `pages.yml` | Änderungen an `demo/` oder `core/` auf `main`, jeder Release | Web-Demo und das N.I.N.A.-Plugin-Repository `nina/plugins/manifests` auf GitHub Pages (einmalig: Settings → Pages → Source „GitHub Actions“) |

## Offene Punkte

- Ein echtes SCT: Intra/Extra-FITS-Serien vor und nach einer gedrehten Schraube, mit arretiertem und freiem Spiegel.
- Echte Reducer (eigene Koma und Bildfeldwölbung, Maßstab) und echte EdgeHD-Korrektordaten (die Designs hier sind nachgerechnet).
- Aufnahme ins offizielle N.I.N.A.-Plugin-Repository, sobald die Tests gut aussehen.

## Lizenz

[GNU General Public License v3.0](LICENSE).
