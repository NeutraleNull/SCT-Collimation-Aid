# SCT-Kollimation testen (Beta)

[English](TESTING.md) · **Deutsch**

Danke fürs Ausprobieren! Das Plugin ist ein **früher Testbuild**. Die Messung ist in der Simulation geprüft und der Messkern gegen die JavaScript-Referenz. Das Plugin lief in N.I.N.A. 3.2 unter Windows mit Simulatoren (Kamera mit simulierten SCT-Bildern, ASCOM-Fokussierer), aber **noch nie mit echter Kamera, Fokussierer und Montierung an einem echten SCT**. Genau das sollst du prüfen.

## Voraussetzungen
- N.I.N.A. **3.2** unter Windows
- Ein Schmidt-Cassegrain: klassisch (Celestron C6–C14, ältere Meade), Meade ACF oder Celestron EdgeHD. Ein Reducer wird nur genähert.
- Am besten ein motorisierter Fokussierer. Ohne misst das Plugin nur die Koma, das reicht für den Fangspiegel.
- Es lässt sich neben dem Newton- und dem RC-Kollimations-Plugin installieren (eigener Ordner, eigener Port 1892).

## Installation
N.I.N.A. schließen, die Build-Dateien (`CollimationSCT.dll`, `CollimationSCT.Core.dll`, `.pdb`) nach `%LOCALAPPDATA%\NINA\Plugins\3.0.0\SCT-Kollimation\` kopieren (Ordner anlegen), N.I.N.A. starten.

## Schritt 1: Startet alles? (ohne Teleskop, 5 Minuten)
Bitte jeden Punkt kurz mit „ok“ oder „Problem“ melden:

- [ ] N.I.N.A. startet ohne Fehlermeldung, auch zusammen mit dem Newton- und RC-Plugin.
- [ ] Unter **Plugins → Installiert** steht „SCT-Kollimation“; die Optionsseite öffnet sich (Teleskop, Optik, Schrauben).
- [ ] Im Reiter **Bildaufnahme** zeigt das Symbol links neben „Info“ das Panel „SCT-Kollimation“ mit der Fangspiegelplatte (und dem Tilter, falls angehakt).
- [ ] Mit der **Simulator-Kamera** von N.I.N.A.: **Start** nimmt Bilder auf, **Stopp** beendet. N.I.N.A. bleibt bedienbar.
- [ ] Das Panel folgt der Sprache von N.I.N.A.
- [ ] Optional: `http://localhost:1892/api/sct-collimation/status` im Browser liefert JSON.

Stürzt N.I.N.A. ab oder hängt es, ist das der wichtigste Befund. Bitte mit Log melden.

## Schritt 2: Teleskop und Schraubenlage (5 Minuten, am Teleskop)
1. In den Optionen dein Teleskop wählen; die Zeile darunter zeigt das Modell und warnt, wenn die Brennweite aus N.I.N.A. nicht passt. Mit Reducer dessen Faktor eintragen.
2. An einem hellen Stern weit nach innen defokussieren (intrafokal): 6 mm oder mehr, bei 11–14″-Tuben 9 mm (eine starke Koma verzerrt einen kleinen Donut und damit den Winkel).
3. Eine Hand an Fangspiegelschraube 1 vor die Öffnung halten: Der Schatten im Donut zeigt, wo Schraube 1 im Bild liegt. Winkel notieren (0° = oben, im Uhrzeigersinn) und in den Optionen eintragen. Mit Schraube 2 wiederholen: Folgt sie im Uhrzeigersinn?
4. Die Richtung einmal prüfen, mit „nur festziehen“ aus (ausgeglichene Drehungen): Die Empfehlung notieren, Schraube 1 um etwa 10° festziehen, **Gedreht** klicken und die neue Empfehlung abwarten. Gegenüber vorher sollte sie Schraube 1 um etwa 2/3 davon mehr lösen (etwa 7°) und die beiden anderen um je etwa 1/3 mehr festziehen (etwa 3°): Ausgeglichene Drehungen heben eine Kippung auf, ohne den Fokus zu verschieben. Rät es, Schraube 1 weiter festzuziehen, dann „Festziehen zieht ihn zum Himmel“ abwählen.
5. Die Schraubenlagen sind Lagen im Bild: Wenn du die Kamera drehst, den Handtest wiederholen.

## Schritt 3: Unter dem Himmel
1. Sternreiches Feld mit Sternen bis in die Ecken, scharfstellen, **Start**.
   - Mit Fokussierer läuft es **automatisch**: Abtasten, dann wechselt Phase 1 intra/extra, bis Koma und Kippung genau genug bekannt sind (1–2 Minuten, höchstens 12 Bilder je Seite), dann bleibt der Fokussierer zum Justieren auf einer Seite. Lässt man das Teleskop in Ruhe, sollte er in 100 Bildern nur etwa 10-mal fahren.
   - Ohne Fokussierer selbst etwa 4 mm auf eine beliebige Seite defokussieren.
2. Der Schraubenliste folgen. **↻ festziehen / ↺ lösen**; die Drehungen sind klein (eine Toleranz ≈ 3°). Das Plugin verwirft wackelnde Bilder, und eine größere Drehung versetzt das Sternfeld, worauf die Messung von selbst neu beginnt; nach einer kleinen Drehung oder am Tilter **Gedreht** klicken. Ziel: Die Koma zeigt „✓ In Toleranz“, das Banner wird grün.
3. Uns interessiert:
   - Konvergiert die Anzeige, wenn du den Empfehlungen folgst? Wie viele Runden?
   - Stimmen die Richtungen (wird die Koma kleiner)?
   - **Spiegelshift:** Warnt das Plugin bei Fokussierung über den Hauptspiegel, dass sich die Fokusseiten unterscheiden? Hilft Arretieren?
   - Feldkoma (Details): Passt „gemessen“ zum „Modell“ deines Teleskoptyps?
   - Konstanter Astigmatismus und Astigmatismus zum Rand (Details): Was zeigen sie?
   - Mit Tilter: Geht die Bildfeldkippung auf ✓?
   - Wie sehen Sterne in den Ecken danach aus?

## Was zurückschicken
- Die Ergebnisse von Schritt 1 bis 3
- **N.I.N.A.-Log** der Sitzung: `%LOCALAPPDATA%\NINA\Logs\` (neueste Datei)
- Screenshots des Panels (bei Problemen auch der Optionsseite)
- Teleskop (Typ, Öffnung, Brennweite, Reducer), Kamera und Binning, Fokussierer (am Fokusknopf oder extern), Tilter
- Optional, für die Auswertung: ein paar intra- und extrafokale FITS-Bilder (je 2–4 s, ±4 mm), vor und nach einer gedrehten Schraube

## Bekannte Grenzen
- Nur in der Simulation geprüft; echte Daten sind der nächste Schritt.
- Die Teleskopdesigns sind aus veröffentlichten Daten nachgerechnet; die Empfindlichkeit der Schrauben deines Tubus kann etwas vom Modell abweichen, das kostet eine Runde mehr.
- Die Schnittstelle auf Port 1892 hat keine Anmeldung; bei Bedarf in den Optionen abschalten.
