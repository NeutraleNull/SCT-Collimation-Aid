# Kollimation eines Schmidt-Cassegrains an defokussierten Sternen: Machbarkeitsstudie

[English](method.md) · **Deutsch**

Lässt sich ein Schmidt-Cassegrain-Teleskop (SCT) an defokussierten Sternen im ganzen Feld kollimieren, wie es die Kollimationshilfen für Newton und RC tun, und ist das besser als die übliche Methode, einen Donut zu zentrieren? Diese Studie beantwortet die Frage nur in der Simulation: mit einem exakten Raytracer (`core/optics.js`), der Donut-Analyse und den Feldfits des RC-Projekts (`core/analysis.js`, `core/fieldfit.js`) und dessen Seeing-Simulator (`core/render.js`, `core/turbulence.js`). Jede Zahl unten stammt aus dem Raytracer oder aus simulierten Bildern; an einem echten Teleskop ist nichts geprüft.

## Zusammenfassung

- **Antwort: ja.** Ein SCT lässt sich mit der Donut-Analyse des RC-Projekts an defokussierten Sternen im ganzen Feld kollimieren. Das Problem ist einfacher als beim RC:
  - Der Fangspiegel ist das einzige Stellglied, und er ist praktisch ein reiner **Koma**-Knopf: Eine Toleranz Koma bringt höchstens 0,15 Toleranzen feldlinearen Astigmatismus und 0,10 Bildfeldkippung mit.
  - Der Fangspiegelhalter sitzt an der Aperturblende, deshalb wandert das Loch im Donut kaum mit der Feldposition (Schattenparallaxe 0,001–0,03 gegen 0,23 beim RC). Der Lochversatz ist fast reine Koma, und **für die Koma reicht eine Fokusseite**.
- **Was gemessen wird, wie genau** (8″, APS-C, 2″ Seeing, 60 s, beide Fokusseiten, nahe der Justierung; Toleranzen für 2″ Seeing):
  - Koma in der Sensormitte: 0,08–0,13 Tol. (0,5–0,75 µm Lochversatz); von einer Seite 0,09–0,10 Tol. Beim klassischen SCT ist das der **komafreie Punkt**, gemessen auf 0,05 mm (Toleranz 0,73 mm).
  - feldlinearer Astigmatismus β (Werksfehler): 0,03–0,07 Tol.; Bildfeldkippung T: 0,03–0,11 Tol. Beide brauchen beim klassischen SCT beide Fokusseiten; eine Seite liefert T dort auf 0,5 Tol. und beim EdgeHD-Typ auf 0,2 Tol.
  - der Bildversatz zwischen den Bildern, der einen Spiegelshift zeigt.
- **Was der Fangspiegel beheben kann und was nicht.** Die Koma in der Sensormitte auf null zu bringen, ist das richtige Ziel; ein Kompromiss über das Feld bringt nichts (≤ 0,01 Tol.). Was danach bleibt, gehört nicht dem Fangspiegel: die **Bildfeldkippung** (Median 0,4–0,85 Tol. aus Kamerakippung und Werksfehlern; bei 31–43 % der 8″-Teleskope vom aplanatischen und vom EdgeHD-Typ endet T oder β über seiner Toleranz) und etwas **Werks-Astigmatismus** (0,1–0,5 Tol.). Ein Tilter behebt die Kippung in jedem Fall.
- **Lässt sich der Fangspiegel von Werksfehlern und Kamerakippung unterscheiden?** Aus dem Feld allein nicht: sechs Zahlen (Koma, β, T) gegen 8–10 unbekannte Fehlerquellen. Das ist nicht nötig: Der Fangspiegel wird aus der Koma eingestellt, und was bleibt, wird als Kippung (für den Tilter) und Werks-Astigmatismus gemeldet.
- **Sehr empfindliche Schrauben:** Eine Toleranz Koma sind etwa 3° (2,6–4,1°) Schraubendrehung bei den Schrauben M3 × 0,5 aktueller Celestron-Tuben; 1/8 Umdrehung wirft den Stern 4–8′ (3–4,5 mm) übers Feld.
- **Fokussieren mit dem Hauptspiegel** ist an sich unproblematisch. Ein **Spiegelshift** ist eine echte Änderung der Kollimation: eine Toleranz Koma pro 60–80″ Bildversatz. Den Spiegel arretieren und einen externen Fokussierer nehmen, oder auf einer Seite messen und Messposition und endgültigen Fokus aus derselben Richtung anfahren.
- **Besser als einen Donut zu zentrieren?** Beim klassischen SCT eindeutig: Wegen seiner Feldkoma (8 µm Lochversatz pro mm) muss der zentrierte Stern auf 0,2 mm genau in der Sensormitte stehen und nach jeder Drehung neu zentriert werden; ein Stern 0,5 mm daneben lässt schon 0,5–0,7 Tol. übrig. Beim aplanatischen und beim EdgeHD-Typ ist ein einzelner zentrierter, in Software vermessener Donut für die Koma etwa gleich genau (nahe der Justierung 0,11 gegen 0,08–0,09 Tol.); die Feldmessung liefert zusätzlich die Kippung, den Werks-Astigmatismus und den Spiegelshift, die der zentrierte Donut nicht sehen kann.
  - Dieser Gewinn liegt in der Sensormitte. Die eigene Feldkoma des klassischen SCT erreicht ohnehin 0,73 mm vom komafreien Punkt eine Toleranz (8″): Den komafreien Punkt genau zu setzen, ändert die rms-Koma über ein APS-C-Feld um deutlich unter 1 %. Das zählt für die Feldmitte (Planeten, kleine Sensoren) und als Bezug, auf dem der Rest des Felds aufbaut; für Deep-Sky-Aufnahmen auf einem großen Sensor braucht das klassische SCT unabhängig von der Kollimation einen Korrektor.
- **Das Plugin in der Schleife** (Abschnitt 8): Sein eigener C#-Messkern, ein simulierter Handtest und ein Nutzer, der mit Fehler dreht, bringen 102 von 104 simulierten Teleskopen (13 Typen, Anfangskoma typisch 5 Toleranzen) in zwei Runden von je etwa einer Minute unter 0,5 Tol. Koma (Median 0,19 Tol.). Die Schwachstelle ist der Handtest an einem stark dejustierten Tubus: Er sollte weit defokussiert gemacht werden.
- **Ein Plugin lohnt sich als Variante des RC-Plugins** (Abschnitt 6): Analyse, Ablauf und N.I.N.A.-Einbindung lassen sich übernehmen; das optische Modell ist neu, und der Löser ist viel einfacher (Fangspiegel für die Koma, optional ein Tilter für T).


## 1. Optik

### Raytracer (`core/optics.js`)

Exakte 3D-Strahlverfolgung durch:

- die **Schmidtplatte**: plane Vorderseite, Rückseite als gerade Asphäre `z = a₄(s² − 2r_n²s) + a₆s³` (s = r², neutrale Zone r_n = 0,866 des Öffnungsradius), N-BK7, 4–5 mm dick. Ihre Vorderseite ist die Aperturblende und die Eintrittspupille.
- den **Fangspiegelhalter** (Zentralobstruktion, 2,7″ beim 8″, 3,75″ beim 11″), einen kurzen Zylinder vor der Platte;
- den **Hauptspiegel**, sphärisch, mit seinem Mittelloch; den **Fangspiegel**, sphärisch (klassisch, EdgeHD-Typ) oder konisch (aplanatisch, Meade-ACF-Typ);
- das **Baffle-Rohr des Hauptspiegels** (außen: Obstruktion des einfallenden Lichts; innen: Vignettierung des zurücklaufenden Strahlenbündels) und die hintere Öffnung;
- beim EdgeHD-Typ einen **zweilinsigen Korrektor** (N-BK7 und F2, sphärische Flächen) im Baffle-Rohr;
- den Sensor, mit Kippung und Dezentrierung.

Dejustagen sind starre Bewegungen der Teile, so wie sie montiert sind:

| Teil | getragen von | Freiheitsgrade im Modell |
|---|---|---|
| Schmidtplatte | Frontzelle (Tubus) | Dezentrierung, Kippung; sie trägt den Fangspiegelhalter und die Fangspiegelfassung |
| Fangspiegel | Platte | Kippung um seinen Drehpunkt (die drei Kollimationsschrauben), Dezentrierung auf der Platte |
| Hauptspiegel | gleitet auf dem Baffle-Rohr | axiale Position (Fokussieren), Kippung und Dezentrierung (Spiel der Führung: Spiegelshift und Spiegelflop) |
| Linsengruppe (EdgeHD-Typ) | Baffle-Rohr | Dezentrierung, Kippung |
| Kamera | hintere Zelle / Fokussierer | Kippung (Tilter), Dezentrierung |

Eine Kugel ist allein durch ihren Krümmungsmittelpunkt festgelegt. Einen sphärischen Spiegel um irgendeinen Punkt zu kippen, ist deshalb dasselbe, wie seinen Krümmungsmittelpunkt seitlich zu verschieben; der Raytracer bestätigt das auf fünf Stellen (C8: Kippung des Fangspiegels um 1 mrad um seinen Drehpunkt und eine Dezentrierung um 0,223 mm ergeben Koma 25,284 / 25,284 µm und T −1,9620 / −1,9620 mrad; Kippung des Hauptspiegels um 1 mrad und Dezentrierung um 0,813 mm ergeben −35,279 / −35,279 µm). Mit sphärischen Spiegeln hat der Fangspiegel einen optischen Freiheitsgrad (2D), um welchen Drehpunkt die Schrauben auch kippen, und der Hauptspiegel ebenso. Nur der konische Fangspiegel des aplanatischen Typs hat eine eigene Achse: Dort ist eine Dezentrierung nicht dasselbe wie eine Kippung.

### Designs

Die optischen Daten kommerzieller Teleskope sind nicht veröffentlicht. Die Designs entstehen aus den üblichen Kenndaten: Öffnung D, Brennweite F, Brennweite des Hauptspiegels f₁ (f/2) und Backfokus b hinter dem Scheitel des Hauptspiegels. Der Design-Code (`design()` in `core/optics.js`) geht dann in diesen Schritten vor:

1. Er löst die Platte (a₄, a₆) auf null sphärische Aberration auf der Achse;
2. er löst Spiegelabstand d und Fangspiegelradius R₂ neu, sodass die Brennweite F ist und der Fokus b hinter dem Scheitel des Hauptspiegels liegt. Die neutrale Zone gibt der Platte eine schwache positive Brechkraft (f ≈ 94 m), die der Fangspiegel 25-fach vergrößert: Ohne diesen Schritt kam der C8 auf F = 1890 mm, mit dem Fokus 41 mm zu weit vorn;
3. **aplanatischer Typ:** Er löst zusätzlich die Konuskonstante des Fangspiegels auf null Koma (K₂ = −0,798);
4. **EdgeHD-Typ:** Er löst Platte, die vier Linsenradien, d und R₂ gemeinsam (Levenberg–Marquardt auf verfolgten Spots über 0–21 mm Feld auf einem ebenen Sensor, F auf seinem Nennwert gehalten).

**Prüfung des Raytracers:** Ein klassischer Cassegrain (Paraboloid + Hyperboloid), mit demselben Code gebaut, hat bei 14 mm Feld eine sagittale Koma von 8,88 µm; die Theorie dritter Ordnung (die Koma eines Paraboloids gleichen Öffnungsverhältnisses, θF/16N²) ergibt 8,75 µm.

| | 8″ klassisch | 11″ klassisch | 8″ aplanatisch (ACF-Typ) | 8″ EdgeHD-Typ | 11″ EdgeHD-Typ |
|---|---|---|---|---|---|
| D / F / f₁ / b (mm) | 203,2 / 2032 / 406,4 / 160 | 279,4 / 2800 / 558,8 / 190 | wie 8″ klassisch | wie 8″ klassisch | wie 11″ klassisch |
| Spiegelabstand d; R₁ / R₂ (mm) | 310,6; 812,8 / 235,0 | 432,3; 1117,6 / 310,0 | 310,4; 812,8 / 234,9 | 289,0; 812,8 / 316,8 | 410,2; 1117,6 / 388,2 |
| Konuskonstante des Fangspiegels K₂ | 0 | 0 | −0,798 | 0 | 0 |
| Linsenradien (mm) | – | – | – | −86,5 / 291 / −550 / −43,7 | −85,9 / 500 / −416 / −48,5 |
| Obstruktion (Halter) | 34 % | 34 % | 34 % | 34 % | 34 % |
| Feldkoma k: Lochversatz pro mm Feld | 8,01 µm | 7,93 µm | 0,08 µm | 0,13 µm | 0,17 µm |
| Koma in der APS-C-Ecke (r = 14,1 mm), tangential | 13,2″ | 9,5″ | 0,1″ | 0,2″ | 0,2″ |
| Astigmatismus des Designs in der Ecke (Rand-Harmonische) | 3,5 µm | 2,8 µm | 1,4 µm | 1,3 µm | 0,6 µm |
| Bildfeldwölbung, Defokus in der Ecke | 0,48 mm | 0,36 mm | 0,67 mm | 0,06 mm | 0,05 mm |
| Schattenparallaxe G (σ-ungerader Lochversatz pro R/a pro mm) | 0,014 / 0,017 | 0,013 / 0,016 | 0,001 | 0,027 | 0,030 |


- **Klassisches SCT:** Die Koma wächst linear über das Feld (k = Lochversatz pro mm Feldposition). Sie ist groß: 13″ tangentiale Koma in der APS-C-Ecke eines 8″ f/10, etwa fünfmal so viel wie bei einem klassischen Cassegrain gleichen Öffnungsverhältnisses (Theorie dritter Ordnung 4,75×, die Koma eines Paraboloids mit f/4,6). Die Blende an die Platte zu legen, beseitigt den größten Teil der Koma der beiden sphärischen Spiegel (mit der Blende am Hauptspiegel wäre C_s in der APS-C-Ecke 112 µm statt 42 µm), aber nicht alles: Die Platte sitzt 0,4 R₁ vor dem Hauptspiegel statt in seinem Krümmungsmittelpunkt (die Schmidt-Bedingung), und der Fangspiegel ist sphärisch. Eine Rechnung dritter Ordnung der Designs (mit der schwachen Brechkraft der neutralen Zone der Platte) stimmt mit dem Raytracer überein: C_s 41,8 gegen 42,4 µm, Defokus in der Ecke 0,469 gegen 0,477 mm, aplanatisches K₂ −0,777 gegen −0,798. Das Feld ist außerdem stark gewölbt (0,48 mm Defokus in der Ecke, ≈ 7-mal die Schärfentiefe).
- **Aplanatischer Typ:** keine Feldkoma, aber dasselbe gewölbte Feld.
- **EdgeHD-Typ:** weder Feldkoma noch Bildfeldwölbung; rms-Spot ≤ 1,6 µm bis 14 mm auf einem ebenen Sensor (Airy-Radius 6,7 µm).
- **Schattenparallaxe G:** Der Halter sitzt an der Aperturblende, deshalb wandert sein Schatten im Donut kaum mit der Feldposition: G = 0,001–0,03 gegen 0,23 beim RC. Der Lochversatz eines Donuts ist fast reine Koma (Abschnitt 4).

### Messgrößen (`SCTelescope.truth()`)

Wie im RC-Projekt geometrisch berechnet, aus Strahlenringen durch den Rand der Öffnung (der Donut-Rand) und am Halter streifend (das Loch), verfolgt bei ±3 mm um den lokalen besten Fokus, auf einem 5 × 5-Raster über 80 % des Sensors:

- **Koma c₀:** der Lochversatz eines Donuts in der Sensormitte, der Anteil, der intra- und extrafokal gleich ist (σ-gerade), in µm auf dem Sensor. Bei kleiner Koma ist er das 2,66-Fache der sagittalen Koma C_s (Theorie 3(1 − ε²) = 2,66).
- **Feldkoma k** (σ-gerader Lochversatz h = k q + c₀): die Koma des Designs eines klassischen SCT. Sein **komafreier Punkt** ist q₀ = −c₀/k.
- **Astigmatismus:** die σ-ungerade m = 2-Harmonische des Rands, `A(q) = α q² + β q + γ` (komplex). α ist der Astigmatismus des Designs, β der feldlineare Astigmatismus einer Dejustage, γ ein konstanter Astigmatismus (zweiter Ordnung oder verspannte Optik). Beim EdgeHD-Typ ist α so klein, dass das „Astigmatismus-Zentrum“ −β/2α des RC bedeutungslos ist; verwendet wird β selbst.
- **T:** Kippung der Fläche besten Fokus gegen den Sensor (Ebenenfit mit Krümmung über 80 % des Felds).
- **Bildversatz:** wo der Stern auf der Achse landet; er zeigt den Spiegelshift.

## 2. Toleranzen

Dieselbe Regel wie im RC-Projekt, Auslegungs-Seeing 2″: Eine Aberration darf einen Stern um höchstens ein Drittel der FWHM verbreitern, b = 6,6 µm bei 2032 mm und 9,1 µm bei 2800 mm.

| | 8″ (alle Typen) | 11″ (alle Typen) |
|---|---|---|
| Unschärfebudget b | 6,57 µm | 9,05 µm |
| Koma (Lochversatz) | 5,84 µm = 3,9 % des Donut-Radius bei ±3 mm, 11,7 % bei ±1 mm | 8,02 µm = 5,4 % / 16 % |
| komafreier Punkt (nur klassisch) | 0,73 mm | 1,01 mm |
| feldlinearer Astigmatismus β | 232 × 10⁻⁶ | 320 × 10⁻⁶ |
| konstanter Astigmatismus γ | 3,3 µm | 4,5 µm |
| Bildfeldkippung T | 4,65 mrad | 6,42 mrad |


- Koma: tangentiale Länge 3C_s ≤ b, umgerechnet in den Lochversatz mit dem verfolgten Faktor 2,66.
- Klassisches SCT: Dieselbe Koma-Toleranz begrenzt den komafreien Punkt auf 0,73 mm (8″) / 1,01 mm (11″) von der Sensormitte, also 97 / 134 Pixel bei 7,5 µm.
- Feldlinearer Astigmatismus: |β| r_corner ≤ b/2. Bildfeldkippung: T r_corner / N ≤ b. Beide hängen vom Sensor ab (r_corner = 14,1 mm bei APS-C).
- Das klassische SCT und der aplanatische Typ liegen in den APS-C-Ecken auch perfekt kollimiert weit außerhalb dieser Werte (Bildfeldwölbung 0,48 / 0,67 mm gegen eine Schärfentiefe von ±0,066 mm; klassische Koma 13″). Die Kollimation kann dort nur verhindern, dass es schlechter wird; diese Teleskope werden zum Fotografieren normalerweise mit einem Reducer-Korrektor benutzt. Der EdgeHD-Typ ist der, bei dem die Feldtoleranzen zählen.

## 3. Was der Fangspiegel bewirkt und was er nicht kann

### Empfindlichkeiten (`experiments/sensitivity.mjs`)

Pro 1 mrad Kippung oder 1 mm Dezentrierung, APS-C, 2″. „pro Tol. Koma“ = wie viele Toleranzen β oder T mit einer Toleranz Koma einhergehen.

**SCT 8″ f/10 klassisch**

| | Koma [µm] | β [10⁻⁶] | T [mrad] | Bildversatz [″] | Koma / Tol. | β / Tol. | T / Tol. | β pro Tol. Koma | T pro Tol. Koma |
|---|---|---|---|---|---|---|---|---|---|
| Kippung des Fangspiegels (Schrauben), 1 mrad | 25,4 | 48,6 | 1,96 | 91 | 4,34 | 0,21 | 0,42 | 0,05 | 0,10 |
| Kippung des Hauptspiegels, 1 mrad | 35,5 | 106 | 5,44 | 411 | 6,08 | 0,46 | 1,17 | 0,08 | 0,19 |
| Dezentrierung der Platte (mit Fangspiegel und Halter), 1 mm | 35,4 | 231 | 9,03 | 404 | 6,07 | 0,99 | 1,94 | 0,16 | 0,32 |
| Kippung der Platte, 1 mrad | 25,3 | 46,6 | 1,95 | 90 | 4,33 | 0,20 | 0,42 | 0,05 | 0,10 |
| Kamerakippung, 1 mrad | 0 | 0 | 1,00 | 0 | 0 | 0 | 0,22 | – | – |

**SCT 8″ f/10 EdgeHD-Typ**

| | Koma [µm] | β [10⁻⁶] | T [mrad] | Bildversatz [″] | Koma / Tol. | β / Tol. | T / Tol. | β pro Tol. Koma | T pro Tol. Koma |
|---|---|---|---|---|---|---|---|---|---|
| Kippung des Fangspiegels (Schrauben), 1 mrad | 31,0 | 126 | 0,40 | 113 | 5,32 | 0,54 | 0,09 | 0,10 | 0,02 |
| Kippung des Hauptspiegels, 1 mrad | 41,0 | 157 | 3,71 | 411 | 7,05 | 0,67 | 0,80 | 0,10 | 0,11 |
| Dezentrierung der Platte (mit Fangspiegel und Halter), 1 mm | 28,4 | 417 | 1,33 | 369 | 4,88 | 1,79 | 0,29 | 0,37 | 0,06 |
| Kippung der Platte, 1 mrad | 30,9 | 123 | 0,41 | 112 | 5,31 | 0,53 | 0,09 | 0,10 | 0,02 |
| Dezentrierung der Linsengruppe, 1 mm | 21,8 | 237 | 3,75 | 36 | 3,75 | 1,02 | 0,81 | 0,27 | 0,22 |
| Kippung der Linsengruppe, 1 mrad | 1,6 | 92 | 3,81 | 3 | 0,28 | 0,40 | 0,82 | 1,4 | 3,0 |
| Kamerakippung, 1 mrad | 0 | 0 | 1,00 | 0 | 0 | 0 | 0,22 | – | – |

Der aplanatische Typ verhält sich wie der EdgeHD-Typ (Fangspiegel 1 mrad: 17,4 µm Koma, β 0,43 Tol., T 0,02 Tol.); sein konischer Fangspiegel ist das einzige Teil, bei dem eine Dezentrierung nicht einer Kippung entspricht (Dezentrierung des Fangspiegels um 1 mm: 21 Tol. Koma). Der klassische und der EdgeHD-Typ mit 11″ skalieren wie die 8″-Typen (Fangspiegel 1 mrad: 33,6 / 39,0 µm Koma = 4,2 / 4,9 Tol.).

- **Der Fangspiegel ist ein Koma-Knopf.** Eine Toleranz Koma bringt 0,04–0,15 Toleranzen feldlinearen Astigmatismus und 0,01–0,10 Toleranzen Bildfeldkippung mit. Beim RC verschiebt der Fangspiegel das Astigmatismus-Zentrum fast so stark wie die Koma; hier nicht.
- **Die Kippung der Platte ist harmlos:** Die Platte trägt den Fangspiegel, also wirkt ihre Kippung wie eine Kippung des Fangspiegels und wird mit ihr wegkollimiert (Rest < 0,01 Tol.).
- **Komafreier Drehpunkt:** Ein sphärischer Fangspiegel hat keinen außer seinem eigenen Krümmungsmittelpunkt (235 mm auf der Himmelsseite des Fangspiegels des klassischen 8″), um den eine Kippung gar nichts bewirkt. Jede Kippung um die Schrauben ist eine reine seitliche Verschiebung dieses Mittelpunkts.

### Die Schrauben

Drei Schrauben auf einem Kreis mit 13 mm (8″) / 16 mm (11″) Radius (angenommen). Aktuelle Celestron-Tuben, EdgeHD eingeschlossen, haben Kollimationsschrauben M3 × 0,5 (Celestron-Wissensdatenbank): 1 mrad Kippung = 9,4° / 11,5° Schraubendrehung. Für den Meade-ACF-Typ sind 32 Gänge pro Zoll (0,794 mm) angenommen: 5,9°. Eine Schraube um 1/8 Umdrehung (45°) gedreht:

| | Koma [Tol.] | β [Tol.] | T [Tol.] | Bildversatz | 1 Toleranz Koma = |
|---|---|---|---|---|---|
| 8″ klassisch | 13,9 | 0,67 | 1,35 | 4,8′ | 3,2° |
| 8″ aplanatisch (0,794 mm) | 15,2 | 2,20 | 0,11 | 7,7′ | 3,0° |
| 8″ EdgeHD-Typ | 17,1 | 1,73 | 0,27 | 6,0′ | 2,6° |
| 11″ klassisch | 10,9 | 0,38 | 0,79 | 3,8′ | 4,1° |
| 11″ EdgeHD-Typ | 12,7 | 0,94 | 0,14 | 4,5′ | 3,5° |

Ein SCT-Fangspiegel ist sehr empfindlich: Eine Toleranz sind etwa 3° Schraubendrehung, und jede 1/8 Umdrehung wirft den Stern 4–8′ (3–4,5 mm) übers Feld. Deshalb muss das klassische Verfahren den Stern nach jeder Drehung neu zentrieren. Die Grad skalieren mit Radius / Steigung der echten Schrauben.

### Was bleibt, wenn die Koma auf null ist

Jeder Werksfehler allein, Koma mit dem Fangspiegel auf null gebracht (8″, APS-C):

| Werksfehler | Amplitude | klassisch: Koma vorher / β nachher / T nachher [Tol.] | EdgeHD-Typ: Koma vorher / β nachher / T nachher [Tol.] |
|---|---|---|---|
| Kippung des Hauptspiegels | 1 mrad | 6,1 / 0,16 / 0,58 | 7,1 / 0,04 / 0,68 |
| Dezentrierung des Hauptspiegels | 0,3 mm | 2,2 / 0,06 / 0,21 | 2,6 / 0,02 / 0,25 |
| Dezentrierung der Platte | 0,3 mm | 1,8 / 0,21 / 0,41 | 1,5 / 0,39 / 0,06 |
| Kippung der Platte | 1 mrad | 4,3 / 0,01 / 0,00 | 5,3 / 0,01 / 0,00 |
| Dezentrierung der Linsengruppe | 0,1 mm | – | 0,4 / 0,14 / 0,08 |
| Kippung der Linsengruppe | 1 mrad | – | 0,3 / 0,43 / 0,82 |
| Kamerakippung | 1 mrad | 0 / 0 / 0,22 | 0 / 0 / 0,22 |

(Aplanatischer Typ: Eine Dezentrierung des Fangspiegels um 0,3 mm lässt β 0,68 und T 0,68 Tol. übrig; eine Dezentrierung der Platte um 0,3 mm lässt T 0,72 Tol. übrig.)

### Ist ein Kompromiss besser als null Koma? (`experiments/compromise.mjs`)

200 zufällige Teleskope pro Typ: Dezentrierung von Platte und Fangspiegel ±0,3 mm, Kippung des Hauptspiegels ±1 mrad, Linsengruppe ±0,1 mm / ±1 mrad (EdgeHD-Typ), Kamerakippung ±1,5 mrad, Fangspiegel ±0,6 mrad. Der Fangspiegel wird auf drei Arten aus den verfolgten Messgrößen eingestellt und das Ergebnis erneut verfolgt (zwei lineare Schritte). Median / 90-%-Quantil, in Toleranzen, APS-C:

| | Start: Koma / β / T | Koma → 0: β / T | Feldkompromiss: Koma / β / T | Koma → 0 und Tilter: β / T | alles in Toleranz: Koma → 0 / Kompromiss / mit Tilter |
|---|---|---|---|---|---|
| 8″ klassisch | 6,3; 11,1 / 0,46; 0,82 / 1,08; 1,84 | 0,19; 0,32 / 0,60; 0,93 | 0,07; 0,10 / 0,19; 0,32 / 0,60; 0,92 | 0,19; 0,32 / 0 | 95 % / 95 % / 100 % |
| 8″ aplanatisch | 5,8; 10,4 / 0,59; 0,95 / 0,91; 1,75 | 0,53; 0,76 / 0,85; 1,67 | 0,07; 0,10 / 0,52; 0,75 / 0,85; 1,67 | 0,53; 0,76 / 0 | 57 % / 57 % / 100 % |
| 8″ EdgeHD-Typ | 7,1; 11,2 / 0,84; 1,39 / 0,84; 1,45 | 0,45; 0,73 / 0,79; 1,35 | 0,04; 0,06 / 0,44; 0,72 / 0,79; 1,35 | 0,45; 0,73 / 0 | 69 % / 69 % / 100 % |
| 11″ klassisch | 5,6; 9,6 / 0,30; 0,51 / 0,76; 1,19 | 0,12; 0,20 / 0,42; 0,64 | 0,03; 0,05 / 0,12; 0,20 / 0,42; 0,64 | 0,12; 0,20 / 0 | 100 % / 100 % / 100 % |
| 11″ EdgeHD-Typ | 6,3; 9,8 / 0,56; 0,91 / 0,65; 1,08 | 0,29; 0,48 / 0,59; 1,02 | 0,02; 0,03 / 0,29; 0,48 / 0,59; 1,02 | 0,29; 0,48 / 0 | 90 % / 90 % / 100 % |

- **Null Koma ist das richtige Ziel.** Den Fangspiegel über den ganzen Sensor Koma gegen Astigmatismus und Kippung tauschen zu lassen, bringt nichts Messbares (β und T ändern sich um ≤ 0,01 Tol.) und kostet 0,02–0,07 Tol. Koma.
- Nach dem Nullen der Koma **bleibt die Bildfeldkippung**: Median 0,4–0,85 Tol. Bei 31 % (8″ EdgeHD-Typ) und 43 % (8″ aplanatisch) der Teleskope endet T oder β über seiner Toleranz, bei 10 % des 11″ EdgeHD-Typs. Ein Tilter bringt jedes davon in Toleranz; der Werks-Astigmatismus β bleibt (Median 0,1–0,5 Tol., in > 90 % unter der Toleranz).
- Die klassischen Typen sehen hier nur besser aus, weil ihre Toleranzen an einem Feld gemessen werden, das ohnehin schon weit schlechter ist (Abschnitt 2).


### Lassen sich die Fehlerquellen trennen? (`sensitivity.mjs`, Trennbarkeit)

Aus dem ganzen Feld bekommt die Messung sechs Zahlen: Koma (2), β (2) und T (2). Die Quellen sind der Fangspiegel, der Hauptspiegel, die Dezentrierung der Platte und die Kamerakippung (beim EdgeHD-Typ dazu die Linsengruppe), 8–10 Unbekannte. Mit den Spalten auf die typischen Amplituden und den Zeilen auf die Toleranzen skaliert, sind die Singulärwerte (8″ klassisch) 7,8; 7,8 (Koma); 0,51; 0,51; 0,10; 0,10; 0; 0. Beim EdgeHD-Typ: 9,0; 9,0; 0,48; 0,48; 0,40; 0,40, dann vier Nullen.

- Mindestens eine 2D-Kombination aller Quellen ist unsichtbar: Fangspiegel, Hauptspiegel, Platte und Kamera bewegen sich gemeinsam wie eine Kippung des ganzen Tubus gegen die Kamera. Nur die Ausrichtung ändert sich.
- Das zweitschwächste Paar (0,1–0,4 Tol. bei typischen Amplituden) mischt die Dezentrierung der Platte mit der Kamerakippung: Beide zeigen sich nur in β und T.
- **Also nein: Aus dem Feld allein lassen sich Werksfehler und Kamerakippung nicht auseinanderhalten, und auch der Anteil des Fangspiegels an β und T lässt sich nicht von ihnen trennen.** Das muss auch nicht sein. Der Fangspiegel wird allein aus der Koma eingestellt; was an β und T bleibt, gehört dem Werk und der Kamera, und die Messung sagt, wie groß es ist. Ein β über einem Bruchteil seiner Toleranz ist ein Werksfehler (eine Kamerakippung erzeugt keinen). T korrigiert ein Tilter, egal woher es kommt; ohne Tilter ist der Anteil des Fangspiegels an T (≤ 0,1 Tol. pro Tol. Koma) zu klein, als dass es sich lohnte, Koma dafür einzutauschen.


## 4. Messung aus Donut-Bildern

### Simulation (`experiments/budget_mc.mjs`)

Wie in der RC-Studie: zufälliges Sternfeld (≈ 90 Sterne, 6,5–11,5 mag) plus ein Stern von 8 mag bis zu 0,5 mm von der Sensormitte (der Stern der klassischen Methode), von-Kármán-Phasenschirme (2″ Seeing, Bodenschicht mit 3 m/s und eine Höhenschicht), 2-s-Belichtungen, 1,5 s pro Bild für Download und Fokussierer, APS-C mit Bin 2 (7,5 µm, 0,76″/px), ±3 mm Defokus (Donut-Radius 20 px, Loch 7 px), 40–55 auswertbare Donuts pro Bild. Jedes Teleskop bekommt zufällige Werksfehler, Kamerakippung und einen verstellten Fangspiegel wie in der Kompromiss-Studie (Start-Koma typisch 6 Toleranzen, bis 11). Zwölf Läufe pro Bedingung (vier Seeds × drei). Die Fehler sind Median / 90-%-Quantil gegen die per Strahlverfolgung berechnete Wahrheit.

Die Donut-Analyse des RC-Projekts wird unverändert benutzt. In den Feldfits sind drei Dinge für das SCT neu:

1. **Lochversatz mit quadratischen Feldtermen.** Die große Feldkoma eines klassischen SCT wird am Feldrand etwas zu klein gemessen, und die Dejustage fügt feldquadratische Koma hinzu; mit einem linearen Modell fließen beide in c₀ ein. Quadratische Terme halbieren den Koma-Fehler der klassischen Typen (Neufit derselben Bilder, 60 s: 8″ 0,33 → 0,14 Tol., 11″ 0,58 → 0,34 Tol.) und ändern die aplanatischen nicht (`experiments/refit.mjs`).
2. **Donut-Größe mit σ-ungeraden Termen.** Der Donut-Radius ist der Abstand vom Fokus mal ein Maßstab, der sich über das Feld ändert (Kegelwinkel und die Koma selbst, siehe unten). Dieser Anteil wechselt mit der Fokusseite das Vorzeichen. Ohne ihn zu fitten, war T jedes Mal systematisch verfälscht, wenn die beiden Seiten das Feld unterschiedlich abdeckten: Ein Beispiel ergab 2,6 mrad gegen wahre 8,2 mrad, mit den Termen 9,2 mrad.
3. **Eine Fokusseite:** G wird auf den verfolgten Wert festgelegt (er ist fast null), und der konstante Teil des Lochversatzes gilt als Koma. Eine Schattenkalibrierung ist nicht nötig.

**Maßstab der Koma.** Die Bildauswertung misst eine große Koma etwas zu klein: gemessen / wahr 0,97 / 0,98 (8″ klassisch / EdgeHD-Typ), 0,99 (aplanatisch), 0,91 und 0,93 (11″ klassisch und EdgeHD-Typ); der Fehlbetrag wächst bei 10 Toleranzen Koma auf etwa 10 % (die helle Seite eines komatischen Rings verschiebt die 50-%-Kante). Eine Korrektur lässt dann einige Prozent der Start-Koma übrig; die zweite Runde nimmt sie weg. Das RC-Plugin hat einen Faktor derselben Art (`COMA_CAL` 0,965); das SCT-Plugin behält 1,0 und führt den Fehlbetrag als Fehlerterm (4 % der Koma), weil die zweite Runde ihn ohnehin wegnimmt.

### Genauigkeit, beide Fokusseiten, Spiegel arretiert (60 s, APS-C, 2″)

| | Koma [Tol.] | Koma [µm] | β [Tol.] | T [Tol.] | nach einer Korrektur: Koma / β / T [Tol.] |
|---|---|---|---|---|---|
| 8″ klassisch | 0,14 / 0,29 | 0,8 / 1,7 | 0,06 / 0,11 | 0,15 / 0,28 | 0,14 / 0,25 / 0,74 |
| 11″ klassisch | 0,34 / 0,50 | 2,7 / 4,0 | 0,05 / 0,08 | 0,08 / 0,11 | 0,36 / 0,15 / 0,51 |
| 8″ aplanatisch | 0,10 / 0,14 | 0,6 / 0,8 | 0,04 / 0,05 | 0,05 / 0,06 | 0,10 / 0,58 / 0,91 |
| 8″ EdgeHD-Typ | 0,06 / 0,29 | 0,4 / 1,7 | 0,13 / 0,24 | 0,24 / 0,32 | 0,05 / 0,60 / 0,78 |
| 11″ EdgeHD-Typ | 0,27 / 1,01 | 2,2 / 8,1 | 0,04 / 0,06 | 0,04 / 0,08 | 0,32 / 0,37 / 0,59 |

„Nach einer Korrektur“ dreht den Fangspiegel wie empfohlen (Koma auf null) und verfolgt das Ergebnis; β und T sind, was der Fangspiegel übrig lässt (Abschnitt 3). Die großen 90-%-Quantile des 11″ EdgeHD-Typs stammen aus den Läufen, die bei 9–10 Toleranzen Koma begannen (der Maßstabseffekt oben). Die 11″-Tuben liefen wie die 8″-Tuben bei ±3 mm: Ihre Donuts (Radius 20 px bei 0,55″/px) sind dann nur 3,6-mal so groß wie die Seeing-FWHM, unter dem 6-Fachen, das der Mess-Assistent des Plugins verlangt. Das Plugin geht dort von selbst auf etwa 5 mm (Abschnitt 8), und die Fehler der 11″-Tuben sind dann kleiner. Der Median des Koma-Fehlers fällt mit der Zeit (30 / 60 / 120 s: 8″ klassisch 0,14 / 0,14 / 0,09 Tol., 8″ EdgeHD-Typ 0,13 / 0,06 / 0,04 Tol.), das 90-%-Quantil kaum (0,40 / 0,29 / 0,28 und 0,24 / 0,29 / 0,29 Tol.): Es stammt aus den stark verstellten Starts, bei denen der Maßstabseffekt dominiert, nicht das Seeing. Nahe der Justierung bleibt das Rauschen:

| nahe der Justierung (Start ≤ 2 Tol. Koma), 60 s | Koma [Tol.] | Koma [µm] | komafreier Punkt [mm] | β [Tol.] | T [Tol.] |
|---|---|---|---|---|---|
| 8″ klassisch, beide Seiten | 0,13 / 0,15 | 0,74 / 0,90 | 0,05 / 0,13 (Tol. 0,73) | 0,07 / 0,11 | 0,11 / 0,13 |
| 8″ klassisch, beide Seiten, Fokus mit dem Hauptspiegel, 20″ Shift | 0,11 / 0,17 | 0,64 / 0,97 | 0,05 / 0,12 | 0,07 / 0,11 | 0,10 / 0,17 |
| 8″ klassisch, nur extrafokal | 0,09 / 0,17 | 0,53 / 1,00 | 0,07 / 0,14 | 0,21 / 0,38 | 0,53 / 0,92 |
| 8″ aplanatisch, beide Seiten | 0,08 / 0,11 | 0,49 / 0,65 | – | 0,03 / 0,03 | 0,03 / 0,07 |
| 8″ EdgeHD-Typ, beide Seiten | 0,09 / 0,11 | 0,52 / 0,65 | – | 0,03 / 0,05 | 0,06 / 0,11 |
| 8″ EdgeHD-Typ, nur extrafokal | 0,10 / 0,14 | 0,56 / 0,83 | – | 0,23 / 0,25 | 0,18 / 0,24 |

(30 s: Median 0,11–0,15 Tol. für die Koma.) Nahe der Justierung misst jeder Typ die Koma in einer Minute auf 0,08–0,13 Toleranzen (0,5–0,75 µm Lochversatz), β und T mit beiden Seiten auf 0,03–0,11 Tol. Das einseitige T des klassischen Typs ist hier viel besser (0,5 Tol.) als bei verstelltem Start (2,5 Tol.), wie von seiner Ursache, der Koma selbst, zu erwarten.

### Eine Fokusseite oder beide

| 60 s, Spiegel arretiert | Koma [Tol.] | β [Tol.] | T [Tol.] |
|---|---|---|---|
| 8″ klassisch, beide Seiten | 0,14 / 0,29 | 0,06 / 0,11 | 0,15 / 0,28 |
| 8″ klassisch, nur extrafokal | 0,12 / 0,24 | 0,62 / 0,83 | 2,55 / 3,55 |
| 8″ klassisch, nur intrafokal | 0,18 / 0,44 | 0,60 / 0,85 | 2,81 / 4,02 |
| 8″ aplanatisch, nur extrafokal | 0,11 / 0,15 | 0,04 / 0,07 | 0,05 / 0,09 |
| 8″ EdgeHD-Typ, nur extrafokal | 0,21 / 0,31 | 0,16 / 0,28 | 0,20 / 0,34 |

- **Koma: Eine Seite reicht** bei jedem Typ, weil der Halter an der Aperturblende sitzt (G ≈ 0). Der RC brauchte dafür die Schattenkalibrierung; hier hat eine Kalibrierung aus einem Fenster mit beiden Seiten (Neufit: eine Seite der zweiten Hälfte eines Fensters, korrigiert um den Versatz eine Seite − beide Seiten der ersten Hälfte) nichts verbessert (0,2–0,4 Tol. so oder so).
- **T und β brauchen beim klassischen SCT beide Seiten.** Ein komatischer Donut wirkt um etwa C_s²/R größer (verfolgt: C8, C_s 9,5 µm, Donut-Radius 150 µm: 0,61 µm); der Kreuzterm zwischen der konstanten Koma und der Feldkoma (2 c₀·k q) wächst linear über das Feld und wechselt mit der Fokusseite das Vorzeichen, sodass er auf einer Seite wie eine Bildfeldkippung von mehreren Toleranzen aussieht. Beim aplanatischen und beim EdgeHD-Typ (keine Feldkoma) liefert eine Seite T auf 0,06–0,3 Tol. Bei β von einer Seite sind α und die Vignettierung auf das Modell festgelegt, und β ist beim klassischen Typ systematisch verfälscht.
- Für ein Plugin: Koma, β und T einmal auf beiden Seiten messen (Phase 1), dann beim Drehen die Koma auf einer Seite verfolgen (Phase 2). Der Fangspiegel ändert T kaum (≤ 0,1 Tol. pro Tol. Koma), also bleibt T aus Phase 1 gültig.

### Fokussieren mit dem Hauptspiegel, Spiegelshift

| 60 s, 8″ klassisch, beide Seiten | Koma [Tol.] | T [Tol.] | Koma-Unterschied zwischen den beiden Fokusseiten [Tol.] |
|---|---|---|---|
| Spiegel arretiert, Kamera bewegt | 0,14 / 0,29 | 0,15 / 0,28 | 0 |
| mit dem Hauptspiegel fokussiert, kein Shift | 0,13 / 0,26 | 0,15 / 0,27 | 0 |
| mit dem Hauptspiegel fokussiert, 20″ Shift zwischen den Seiten | 0,11 / 0,28 | 0,19 / 0,28 | 0,29 |
| mit dem Hauptspiegel fokussiert, 60″ Shift zwischen den Seiten | 0,13 / 0,27 | 0,30 / 0,36 | 0,88 |
| 8″ EdgeHD-Typ, Hauptspiegel, 20″ Shift | 0,10 / 0,28 | 0,21 / 0,30 | 0,34 |
| 8″ klassisch, Hauptspiegel, nur eine Seite | 0,14 / 0,22 | 2,54 / 3,60 | – |

- Den Hauptspiegel für ±3 mm Defokus um ±0,12 mm zu verschieben (25-fache Vergrößerung), ändert für sich nichts.
- **Ein Spiegelshift ist eine echte Änderung der Kollimation**, kein Messfehler: 1 Toleranz Koma pro 68″ Bildversatz beim klassischen 8″ (58″ EdgeHD-Typ, 83″ aplanatisch, 70″ / 62″ beim 11″), weil der Shift eine seitliche Verschiebung des Krümmungsmittelpunkts des Hauptspiegels ist. Eine Messung mit beiden Seiten meldet dann den Mittelwert zweier Zustände, die sich um 0,3 Tol. (20″) oder 0,88 Tol. (60″) unterscheiden; welchen davon das Teleskop hat, wenn es für die Aufnahme fokussiert ist, hängt davon ab, wie der Hauptspiegel zuletzt bewegt wurde.
- Also beim Fokussieren mit dem Hauptspiegel: den Spiegel arretieren und einen externen Fokussierer nehmen; oder nur auf einer Seite messen und sowohl die Messposition als auch den endgültigen Fokus immer aus derselben Richtung anfahren (das macht N.I.N.A.s Backlash-Kompensation „Overshoot“). Der Bildversatz zwischen den Bildern ist an den Sternpositionen sichtbar; ein Plugin kann ihn anzeigen und über ≈ 20″ warnen.

### Weitere Bedingungen (beide Seiten, Spiegel arretiert, 60 s)

| | Koma [Tol.] | β [Tol.] | T [Tol.] |
|---|---|---|---|
| 8″ klassisch, 3,5″ Seeing, Wind 5 m/s | 0,30 / 0,60 | 0,10 / 0,17 | 0,16 / 0,28 |
| 8″ EdgeHD-Typ, 3,5″ Seeing, Wind 5 m/s | 0,34 / 1,13 | 0,09 / 0,21 | 0,22 / 0,30 |
| 8″ klassisch, ±4 mm (Radius 28 px) | 0,09 / 0,17 | 0,07 / 0,12 | 0,11 / 0,18 |
| 8″ EdgeHD-Typ, Vollformat, Bin 3, ±4,5 mm (Tol. β 152 × 10⁻⁶, T 3,03 mrad) | 0,09 / 0,29 | 0,27 / 0,58 | 0,59 / 1,04 |

- Das klassische SCT gewinnt durch einen größeren Defokus (±4 mm): Seine Feldkoma ist dann im Vergleich zum Donut kleiner.
- Bei Vollformat ist der EdgeHD-Typ für T und β an der Grenze: Die Toleranzen sind enger (Eckradius 21,6 mm statt 14,1 mm), und das Baffle nimmt einem Stern bei 0,9 der halben Diagonale 7 % seines Lichts (2,5 % bei APS-C) und beschneidet so die Eck-Donuts.


## 5. Im Vergleich mit dem Zentrieren eines Donuts

Die klassische Methode: einen hellen Stern in die Feldmitte stellen, defokussieren, den Fangspiegel drehen, bis der Schatten in der Mitte des Donuts sitzt, den Stern nach jeder Drehung neu zentrieren, wiederholen und im Fokus bei hoher Vergrößerung abschließen. Im Vergleich mit der Feldmessung:

![Simulierte extrafokale Donuts](images/donuts.png)

*Simulierte Donuts, +3 mm, 0,8″ Seeing, in der Sensormitte, auf halbem Weg nach außen und nahe der APS-C-Ecke. Zeilen: 8″ klassisch justiert; 8″ klassisch an einem Stern 1 mm neben der Mitte kollimiert (der mittlere Donut hat dann 1,4 Toleranzen Koma, die nicht zu sehen sind); 8″ EdgeHD-Typ justiert; 8″ EdgeHD-Typ mit 1 Toleranz Koma (`experiments/figures.mjs`).*

**1. Wo bringt die klassische Methode die Koma auf null?** Am Stern. Beim aplanatischen und beim EdgeHD-Typ ist das überall dasselbe (k ≈ 0,1 µm/mm: Der Stern darf für 0,25 Tol. 11–17 mm neben der Mitte stehen). Beim klassischen SCT nicht (`compromise.mjs`):

| verbleibende Koma in der Sensormitte [Tol.], wenn der Donut eines Sterns im Abstand r von der Mitte konzentrisch gemacht wird | r = 0,25 mm | 0,5 mm | 1 mm | 2 mm | r für 0,25 Tol. |
|---|---|---|---|---|---|
| 8″ klassisch (k = 8,0 µm/mm) | 0,34 | 0,69 | 1,37 | 2,75 | 0,18 mm |
| 11″ klassisch (k = 7,9 µm/mm) | 0,25 | 0,49 | 0,99 | 1,98 | 0,25 mm |

Der Stern muss auf 0,2 mm (25 Pixel bei 7,5 µm) genau in der Sensormitte stehen, und jede 1/8 Umdrehung einer Schraube wirft ihn wieder 4–6 mm weg. Die Feldmessung fittet k und liefert die Koma in der Mitte, egal welcher Stern wo steht. Bild-Monte-Carlo, 8″ klassisch, 60 s: ein Donut (Stern ≤ 0,5 mm daneben) 0,60 / 0,91 Tol., das ganze Feld 0,14 / 0,29 Tol.; Stern ≤ 2 mm daneben: 1,83 / 2,44 Tol. gegen 0,13 / 0,26 Tol. k q mit dem Modellwert aus dem einzelnen Donut herauszurechnen, hilft (0,15 / 0,60 und 0,16 / 0,26 Tol.), braucht aber die Position des Sterns und die Feldkoma, also das Feldmodell.

**2. Wie genau ist ein Donut, in Software vermessen?** Beim aplanatischen und beim EdgeHD-Typ etwa so genau wie das ganze Feld: 60 s, beide Seiten, 0,15 / 0,21 Tol. gegen 0,10 / 0,14 Tol. (aplanatisch), 0,09 / 0,51 gegen 0,06 / 0,29 Tol. (EdgeHD-Typ). Nahe der Justierung (Start ≤ 2 Tol.): 0,11 / 0,17 gegen 0,08 / 0,11 Tol. (aplanatisch), 0,11 / 0,27 gegen 0,09 / 0,11 Tol. (EdgeHD-Typ); beim klassischen 8″ bleibt der einzelne Donut wegen k q bei 0,57 / 0,82 Tol., bei 0,10 / 0,17 Tol., sobald k q mit dem Modell herausgerechnet ist. Wie in der RC-Studie bewegt das bodennahe Seeing die Löcher aller Donuts eines Bildes gemeinsam, daher helfen mehr Donuts weniger als mehr Bilder.

**3. Mit dem Auge.** Eine Toleranz Koma ist beim 8″ ein Schattenversatz von 3,9 % des Donut-Radius bei ±3 mm und 12 % bei ±1 mm (5,4 % / 16 % beim 11″). Deshalb endet das klassische Verfahren nahe am Fokus oder im Fokus, wo es gutes Seeing braucht. Das Auge wurde nicht simuliert.

**4. Was der zentrierte Donut nicht sehen kann:** die Bildfeldkippung (Kamerakippung und Werksfehler; der größte Fehler, der beim aplanatischen und beim EdgeHD-Typ nach der Kollimation bleibt, Abschnitt 3), den Werks-Astigmatismus β und einen Spiegelshift zwischen Messen und Fotografieren. Die Feldmessung meldet alle drei aus denselben Bildern.

**Fazit.** Beim klassischen SCT ist die Feldmessung deutlich besser als das Zentrieren eines Donuts, es sei denn, der Stern wird in Software auf etwa 0,2 mm genau gesetzt und neu zentriert. Der Gewinn liegt in der Sensormitte: Die Koma des Designs eines klassischen SCT erreicht 0,73 mm (8″) vom komafreien Punkt eine Toleranz, daher ändert die genaue Lage dieses Punkts die rms-Koma über ein APS-C-Feld um deutlich unter 1 % (0,5 mm daneben: +0,2 %, höchstens 4 % in einer Ecke). Beim aplanatischen und beim EdgeHD-Typ ist sie für die Koma selbst nicht besser, aber insgesamt besser: Sie misst, was der zentrierte Donut nicht sehen kann, und sie braucht keinen zentrierten Stern.


## 6. Würde sich ein Plugin lohnen, und wie würde es sich vom RC-Plugin unterscheiden?

**Es lohnt sich, als Variante des RC-Plugins, mit einem engeren Versprechen als das RC-Plugin.** Die Gründe:

- Die aufwendigen Teile gibt es schon, und sie lassen sich unverändert übernehmen: Donut-Analyse, Feldfits, seeingrobuste Fenster, Wackelschutz und Erkennung von Feldsprüngen, der Zwei-Phasen-Ablauf, die N.I.N.A.-Einbindung und der C#-Port. Eine SCT-Version braucht ein neues optisches Modell (diesen Raytracer, portiert) und einen viel einfacheren Löser.
- Was es gegenüber einer sorgfältigen Kollimation am zentrierten Donut bringt, ist echt, aber speziell: Beim klassischen SCT landet der komafreie Punkt in der Sensormitte, ohne dass ein Stern gesetzt und neu zentriert werden muss; bei jedem SCT misst es die Kamerakippung (den größten verbleibenden Fehler eines EdgeHD-Typs nach der Kollimation) und meldet Werks-Astigmatismus und Spiegelshift, die der zentrierte Donut nicht sehen kann.
- Es kann nicht mehr, als der Fangspiegel zulässt. Beim SCT ist das die Koma; alles andere braucht einen Tilter oder das Werk.

**Wie es sich vom RC-Plugin unterscheiden würde:**

| | RC-Plugin | SCT-Version |
|---|---|---|
| Stellglieder | Hauptspiegel (3 Zug-Druck-Paare), Fangspiegel, Tilter | nur der Fangspiegel (2 Kippachsen über 3 Schrauben), optional ein Tilter |
| Ziel des Lösers | Koma, Astigmatismus-Zentrum und T auf null, 6 × 6 | Koma auf null (2 × 2), T mit dem Tilter (2 × 2); β und γ nur gemeldet |
| Lochversatz-Modell | Parallaxe G groß, Feldkoma k ≈ 0 | G ≈ 0; klassisches SCT: Feldkoma k groß (8 µm/mm), quadratische Terme, komafreier Punkt angezeigt |
| eine Fokusseite | braucht für die Koma die Schattenkalibrierung | Koma von einer Seite ohne Kalibrierung (oder mit konstantem Versatz); T nur aus beiden Seiten |
| Fit der Donut-Größe | Fokus pro Bild, Kippung, Krümmung | dazu σ-ungerade Terme (der Donut-Maßstab ändert sich über das Feld), sonst ist T verfälscht, wenn die beiden Seiten das Feld unterschiedlich abdecken |
| Schrauben | 1 Toleranz = mehrere Grad am Hauptspiegel | 1 Toleranz ≈ 3° an einer Fangspiegelschraube (M3 × 0,5), 1/8 Umdrehung verschiebt das Bild um 4–8′: Empfehlung in Grad, Feldsprünge nach jeder Drehung |
| Fokussieren | Fokussierer | oft der Hauptspiegel: Spiegelshift. Spiegelarretierung und externen Fokussierer empfehlen, oder eine Fokusseite mit N.I.N.A.s Backlash-Overshoot (immer dieselbe Anfahrrichtung); den Bildversatz zwischen den Bildern als Warnung anzeigen (1 Toleranz Koma pro ≈ 60–80″) |
| Teleskopdaten | D, F, f₁, b, Schraubenkreis | Typ (klassisch / aplanatisch / Edge), D, F, b, Schraubenkreis und Steigung; Reducer ändern k und die Wölbung, die der Feldfit misst |
| zusätzliche Diagnosen | Astigmatismus-Nullstellen, verspannter Spiegel | Werks-Astigmatismus β (Dezentrierung der Schmidtplatte, Linsengruppe), verspannte Schmidtplatte / verspannter Spiegel γ, Spiegelshift |


## 7. Grenzen

1. **Keine echten Daten.** Der nächste Schritt wären Intra/Extra-Serien (FITS) eines echten C8/EdgeHD vor und nach einer bewussten 1/16 Umdrehung einer Fangspiegelschraube.
2. **Die Designs sind Rekonstruktionen.** Die optischen Daten von SCTs sind nicht veröffentlicht. Die klassischen und aplanatischen Auslegungen folgen aus dem nominalen F (f/10, f/11), einem f/2-Hauptspiegel und dem Backfokus; die EdgeHD-Linsengruppe ist ein zweilinsiges Design dieser Studie, das dieselbe Art von ebenem, komafreiem Feld erreicht. Echte Feldkoma, Wölbung und Empfindlichkeiten der Linsengruppe weichen im Detail ab. Die Methode hängt nicht davon ab: k, α und die Wölbung werden aus dem Feld gefittet.
   - Der rekonstruierte EdgeHD-Typ hat einen viel schwächeren Fangspiegel als der klassische (R₂ 317 gegen 235 mm, Abstand 289 gegen 311 mm); seine Linsengruppe wirkt als negative Gruppe von ≈ 1,3×. Seine Empfindlichkeiten am Fangspiegel (31 µm Koma und 113″ Bildversatz pro mrad gegen 25 µm und 91″) folgen daraus und müssen für das echte EdgeHD nicht gelten.
   - Das EdgeHD-Whitepaper von Celestron nennt native Brennweiten von 2125, 2321, 2788 und 3857 mm (EdgeHD 8, 9.25, 11, 14) und einen Fangspiegel von 92,3 mm beim 11″; diese Studie nimmt die Nennwerte 2032, 2350, 2800 und 3910 mm und 95,3 mm. Meade nennt für das 8″ ACF 76 mm (37 %) Obstruktion, hier 68,6 mm. Toleranzen und Drehungen ändern sich um ebenso viel (≤ 5 %), die Schlüsse nicht.
   - Die Schmidtplatte ist hier aus N-BK7; Celestron verwendet Kalk-Natron-Floatglas (Whitepaper). Den Unterschied im Brechungsindex (1,52 gegen 1,517) fängt die Design-Rechnung auf.
3. **Werksfehler** wurden gleichverteilt gezogen, innerhalb ±0,3 mm (Dezentrierung von Platte und Fangspiegel), ±1 mrad (Kippung des Hauptspiegels, Kippung der Linsengruppe), ±0,1 mm (Dezentrierung der Linsengruppe) und ±1,5 mrad (Kamerakippung). Gemessene Werte für Serientuben lagen nicht vor.
4. **Schraubengeometrie:** Der Kreisradius (13/16 mm) ist angenommen, die Steigung ist die von Celestron (M3 × 0,5) und für Meade angenommen (0,794 mm); die Grad skalieren mit Radius/Steigung. Der Drehpunkt des Fangspiegels spielt bei einem sphärischen Fangspiegel keine Rolle.
5. **Spiegelflop** beim Schwenken (der Hauptspiegel bewegt sich, wenn der Tubus die Höhe ändert) ist nicht modelliert: nahe der Höhe kollimieren, in der fotografiert wird, wenn möglich mit arretiertem Spiegel.
6. **Reducer** (f/6,3, 0,7× EdgeHD) sind nicht modelliert. Sie ändern Feldkoma und Wölbung und brauchen eigene Modelldaten.
7. **Tubusseeing** wurde hier nicht simuliert (die RC-Studie fand es mit beiden Fokusseiten harmlos).
8. **Baffle-Prüfung:** Das Strahlenbündel, das vom Hauptspiegel zum Fangspiegel hinaufläuft, wird nicht gegen die Außenseite des Baffle-Rohrs des Hauptspiegels geprüft. Bei den 8″-Tuben geht es auf der Achse mit 1,2 mm Abstand vorbei, in der APS-C-Ecke mit 0,4 mm und in der Vollformat-Ecke mit etwa 0 (C6 1,6 mm, größere Tuben 4–6 mm): Nur der Lochrand der Eck-Donuts bei Vollformat kann etwas stärker beschnitten werden als modelliert.


## 8. Das Plugin, und das Plugin in der Schleife

Das N.I.N.A.-Plugin, das auf dieser Studie aufbaut, ist in [nina/README.de.md](../nina/README.de.md) beschrieben. Es folgt Abschnitt 6. Für das Plugin bekam `core/optics.js` Presets für weitere Tuben (`PRESETS`: C6, C9.25, C14, EdgeHD 9.25″ und 14″, ACF 10″, 12″, 14″), gebaut wie die Tuben der Studie aus Nennöffnung, Nennbrennweite und Obstruktion mit skalierter Mechanik (die veröffentlichten Werte siehe Grenze 2). Der C#-Port des Raytracers, der Feldfits und des Lösers wird mit `experiments/export_optics_fixtures.mjs` und `experiments/export_fixtures.mjs` gegen den JS-Code geprüft (die Designs aller 13 Presets stimmen bis zur letzten Stelle überein). Die Untergrenze des Komafehlers im Plugin (0,4 µm je Komponente plus 4 % der Koma) stammt aus der Bild-Monte-Carlo-Rechnung von Abschnitt 4.

### Monte-Carlo-Rechnung mit dem Plugin in der Schleife (`experiments/plugin_mc.mjs`)

Der JS-Simulator berechnet die Bilder wie in Abschnitt 4 (APS-C mit Binning 2, 2″ Seeing, 2 s Belichtung, zufällige Werksfehler, Kamerakippung und verstellter Fangspiegel). Der eigene Messkern des Plugins, `CollimationSession` in C# (gesteuert von `nina/tools/CollimationSCT.SimRunner`), misst sie und gibt die Schraubenempfehlung. Ein simulierter Nutzer dreht die drei Schrauben wie empfohlen, mit einem Fehler von 5 % + 0,3° (rms) je Schraube, dann beginnt die nächste Runde: zwei Runden mit je 16 Bildern (je 56 s, die Fokusseiten im Wechsel), 8 Läufe je Teleskop.

- Das Plugin bekommt, was ein Nutzer ihm geben würde, nichts vom Simulator: keine Wahrheit, keine Kameradrehung (zufällig 0–360° je Lauf), und die Schraubenlagen aus einem durchgerechneten **Handtest** (±3 mm intrafokal, vor der ersten Runde, am dejustierten Tubus).
- Der Defokus folgt dem Assistenten wie im automatischen Ablauf (Start ±3 mm, höchstens zweimal in der ersten Runde geändert): Die 6″- und 8″-Tuben bleiben bei 3 mm, die 9.25″ gehen auf 4,1 mm, die 10–12″ auf 4,3–5,3 mm, die 14″ auf 6,2–7,5 mm.

| 2 Runden, beide Seiten | Anfangskoma [Tol.] | 1. Runde: Komafehler | T-Fehler | nach der 1. Drehung | 2. Runde: Komafehler | nach der 2. Drehung | dasselbe, exakt gedreht | am Ende < 0,5 Tol. |
|---|---|---|---|---|---|---|---|---|
| C6 | 6,8 / 12,5 | 0,18 / 0,31 | 0,28 / 0,41 | 0,43 / 0,85 | 0,10 / 0,20 | 0,29 / 0,41 | 0,12 / 0,20 | 8 / 8 |
| C8 | 6,4 / 10,6 | 0,20 / 0,58 | 0,18 / 0,24 | 0,46 / 1,11 | 0,09 / 0,23 | 0,24 / 0,47 | 0,08 / 0,25 | 8 / 8 |
| C9.25 | 4,0 / 6,5 | 0,13 / 0,16 | 0,05 / 0,08 | 0,17 / 0,40 | 0,10 / 0,21 | 0,12 / 0,37 | 0,09 / 0,22 | 8 / 8 |
| C11 | 5,7 / 9,2 | 0,08 / 0,16 | 0,07 / 0,10 | 0,30 / 0,60 | 0,09 / 0,15 | 0,18 / 0,40 | 0,09 / 0,15 | 8 / 8 |
| C14 | 4,9 / 7,9 | 0,12 / 0,28 | 0,06 / 0,12 | 0,25 / 0,67 | 0,11 / 0,20 | 0,20 / 0,30 | 0,10 / 0,21 | 8 / 8 |
| EdgeHD 8 | 6,8 / 14,6 | 0,06 / 1,30 | 0,25 / 0,44 | 0,46 / 2,07 | 0,07 / 0,18 | 0,37 / 0,48 | 0,09 / 0,25 | 8 / 8 |
| EdgeHD 9.25 | 4,2 / 8,7 | 0,10 / 0,16 | 0,04 / 0,07 | 0,27 / 0,75 | 0,09 / 0,17 | 0,19 / 0,30 | 0,14 / 0,18 | 8 / 8 |
| EdgeHD 11 | 5,9 / 12,5 | 0,12 / 0,19 | 0,04 / 0,14 | 0,47 / 1,92 | 0,09 / 0,11 | 0,25 / 0,49 | 0,09 / 0,42 | 8 / 8 |
| EdgeHD 14 | 5,2 / 10,6 | 0,12 / 0,51 | 0,07 / 0,16 | 0,65 / 5,52 | 0,09 / 0,17 | 0,19 / 2,78 | 0,09 / 2,70 | 6 / 8 |
| ACF 8 | 5,1 / 9,9 | 0,06 / 0,10 | 0,05 / 0,06 | 0,28 / 0,76 | 0,05 / 0,19 | 0,21 / 0,38 | 0,05 / 0,19 | 8 / 8 |
| ACF 10 | 4,8 / 8,7 | 0,09 / 0,17 | 0,05 / 0,07 | 0,22 / 0,64 | 0,09 / 0,15 | 0,16 / 0,42 | 0,09 / 0,16 | 8 / 8 |
| ACF 12 | 4,5 / 7,9 | 0,09 / 0,21 | 0,05 / 0,09 | 0,21 / 0,63 | 0,09 / 0,15 | 0,18 / 0,42 | 0,09 / 0,19 | 8 / 8 |
| ACF 14 | 4,4 / 7,4 | 0,09 / 0,15 | 0,04 / 0,07 | 0,26 / 0,67 | 0,09 / 0,18 | 0,21 / 0,35 | 0,09 / 0,24 | 8 / 8 |

- **Zwei Runden reichen.** Über alle 104 Läufe (Anfangskoma 4,8 / 8,7 Tol., bis 14,6) bleiben nach der zweiten Drehung 0,19 / 0,40 Tol. Koma; 102 Läufe enden unter 0,5 Tol., 103 unter 1 Tol. Exakt wie empfohlen gedreht wären es 0,08 / 0,20 Tol.: Was bleibt, ist vor allem der Drehfehler des Nutzers, nicht die Messung.
- **Die Messung** liest die Koma in der ersten Runde auf 0,09 / 0,21 Tol. und in der zweiten auf 0,08 / 0,17 Tol., die Bildfeldkippung auf 0,05 / 0,24 Tol., β auf 0,03 Tol. Der Fehler, den das Plugin angibt, deckt den echten (bis zum Zweifachen) in 97 % der Ergebnisse.
- **Der Handtest ist die Schwachstelle.** Bei ±3 mm verzerrt die Koma eines stark dejustierten Tubus den Donut: Die Schraubenlagen lagen 2,4° (Median), 5,5° (90. Perzentil) und bis zu 28° daneben. Die beiden EdgeHD-14-Läufe, die 0,5 Tol. nicht erreichten, sind die mit 16° und 28°; sie konvergieren, aber langsamer (eine verdrehte Korrektur lässt 2 sin(θ/2) der Koma übrig: 0,48 bei 28°). Getrennt durchgerechnet sinkt der Fehler mit größerem Defokus: EdgeHD 14 26° bei ±3 mm, 9° bei ±6 mm, 5° bei ±9 mm; 8″-Tuben 4–9° → 2–4° bei ±6 mm. Die Anleitungen des Plugins verlangen jetzt 6 mm oder mehr (9 mm bei 11–14″-Tuben).
- **Mehr Defokus hilft auch den 8″-Tuben:** fest ±4 mm statt ±3 mm ergibt in der ersten Runde einen Komafehler von 0,08 / 0,27 Tol. beim C8 (0,20 / 0,58 bei ±3 mm) und 0,09 / 0,31 beim EdgeHD 8 (0,06 / 1,30). Der Standard des Plugins ist deshalb jetzt ±4 mm.
- Die Kippung, die nach der Kollimation bleibt (0,50 / 0,98 Tol. über alle Läufe), gehört nicht dem Fangspiegel: Ein gedrehter Fangspiegel ließe dieselbe übrig (Abschnitt 3).

| Sonderfälle, je 8 Läufe | 1. Runde: Komafehler | nach der 1. Drehung | nach der 2. Drehung | |
|---|---|---|---|---|
| C8, eine Seite (extrafokal) | 0,14 / 0,47 | 0,41 / 1,01 | 0,18 / 0,48 | nur Koma, wie vorgesehen |
| EdgeHD 8, eine Seite | 0,14 / 1,22 | 0,45 / 1,85 | 0,36 / 0,43 | |
| ACF 8, eine Seite | 0,08 / 0,17 | 0,32 / 0,80 | 0,17 / 0,39 | |
| C8, ohne Fokussierer | 0,14 / 0,51 | 0,37 / 1,56 | 0,22 / 0,29 | zufällige Seite, das Plugin kennt sie nicht |
| EdgeHD 8, ohne Fokussierer | 0,18 / 0,37 | 0,66 / 1,42 | 0,15 / 0,38 | |
| C8, Fokussierer umgekehrt | 0,20 / 0,58 | 0,46 / 1,11 | 0,24 / 0,47 | in jedem Ergebnis mit beiden Seiten umgedreht (auch C11, ACF 8, EdgeHD 8); dieselben Ergebnisse wie richtig herum |
| C8, nur festziehen | 0,20 / 0,58 | 0,43 / 1,11 | 0,22 / 0,45 | wie ausgeglichen |
| C8, mit Tilter | 0,12 / 0,27 | 0,39 / 0,58 | 0,20 / 0,33 | T am Ende 0,07 / 0,17 Tol. (ohne: 0,75 / 0,83) |
| EdgeHD 8, mit Tilter | 0,11 / 0,30 | 0,72 / 1,42 | 0,17 / 0,26 | T am Ende 0,06 / 0,07 Tol. (ohne: 0,98 / 1,28) |
| C8, 3,5″ Seeing, Wind 5 m/s | 0,56 / 1,36 | 0,88 / 1,75 | 0,31 / 0,44 | 8 / 8 unter 0,5 Tol. |
| EdgeHD 8, 3,5″ Seeing, Wind 5 m/s | 0,35 / 2,67 | 0,78 / 3,41 | 0,33 / 0,65 | 7 / 8 unter 0,5 Tol. |

- **Spiegelshift** (C8, Fokus mit dem Hauptspiegel): Bei 60″ Bildversatz zwischen den Seiten unterscheidet sich die Koma der beiden Seiten um 0,88 / 1,05 Tol., und das Plugin warnt in 75 % der Ergebnisse; bei 20″ (0,32 / 0,50 Tol.) und mit arretiertem Spiegel (Median 0,11–0,28, 90. Perzentil ≤ 0,47 über alle Tuben) warnt es nie. Die Schwelle von 0,75 Tol. ist also auf Versätze ab etwa einer Bogenminute eingestellt. Die Kollimation selbst konvergiert in beiden Fällen (0,21 / 0,45 und 0,23 / 0,45 Tol. nach zwei Runden): Das Plugin stellt den mittleren Zustand ein; die Warnung sagt dem Nutzer, dass Fokussieren aus der anderen Richtung ihn ändert.
- **Gefunden mit diesem Test:**
  - (im Plugin behoben) Die Wackelsperre verwarf jedes Bild, wenn das Feld von Anfang an gleichmäßig verschmiert war (ein EdgeHD 8 mit 15 Toleranzen Koma verbreitert alle Ränder um 0,7 px zu einer Seite, mehr als die 0,05 px, die es vor dem ersten angenommenen Bild annahm). Jetzt nimmt es die Verschmierung der letzten Bilder als Basis, bis es eine eigene hat.
  - der Defokus: Bei fest ±3 mm las der C14 die Koma 13–18 % zu kurz (Fehler bis 1 Tol.) und der C11 mit 0,37 statt 0,08 Tol., weil ihre Donuts nur das 2- bis 3,6-Fache der Seeing-Halbwertsbreite hatten. Der automatische Ablauf des Plugins stellt den Defokus selbst ein; der Test macht es jetzt genauso.

### Wackelschutz mit Driftverfolgung (aus der Newton-Kollimationshilfe übernommen)

Der Wackelschutz verwirft Bilder, solange das Teleskop wackelt, und startet das Messfenster neu, wenn das Feld springt, also eine Schraube gedreht wurde (Vergleich mit dem letzten Bild derselben Fokusposition). Die Newton-Kollimationshilfe hat ihn erweitert, damit er einem langsam wandernden Feld folgt: Die Drift (″/s) ist der Median der letzten Versätze je Sekunde, gekappt bei 0,86″/s (3″ je Bild bei 3,5 s), wird in der Anlaufphase mit einem Zuschlag für einen längeren Bildtakt gelernt und ändert sich, sobald sie feststeht, nur so schnell, wie eine Montierung beschleunigt (0,0245″/s²); die Bilder tragen ihre Aufnahmezeit. Ruhe- und Sprungschwelle bleiben je Bild (sie kommen vom Seeing, nicht von den Sekunden). SCT-Plugin und Demo nutzen dieselbe Regel unverändert; die SCT-eigenen Ergänzungen bleiben (Verschmierungsschwelle auch in Bogensekunden, Verschmierungsbasis aus den anderen Fokuspositionen und vor dem ersten angenommenen Bild aus den letzten Bildern). „Gedreht“ behält die gelernte Drift.

- **Feldversatz je Grad einer Fangspiegelschraube** (`experiments/screw_shift.mjs`): 3,9″ (C14) bis 10,3″ (ACF 8), 6,5″ beim C8; eine Toleranz Koma sind 21–33″ Feldversatz. Die Sprungschwelle von 6″ entspricht damit 0,2–0,3 Toleranzen Koma, die Ruheschwelle von 3″ etwa der Hälfte: Die Schwellen passen so, wie sie sind, auch für das SCT.
- **Synthetisch** (`experiments/drift_stability.mjs`, C8 bei 0,76″/px, 3,5 s je Bild, automatischer Ablauf, alt → neu): Drift 0,5″/s 71 → 2,6 % verworfene Bilder, 0,75″/s 100 → 2,9 %, periodischer Fehler ±20″/288 s 24 → 2,4 %; eine gedrehte Schraube (2°, 13″) startet in beiden genau einmal neu. Spiegelkippen (ein Kriechen von 0,05″/s wird verfolgt, ein Sprung von 15″ startet neu) und der Versatz des Hauptspiegels zwischen den Fokusseiten (die Seiten werden nicht miteinander verglichen) werden richtig behandelt. Jede Fokusfahrt mit dem Hauptspiegel streut allerdings: Bei 1″ rms werden 9 % der Bilder verworfen, bei 2″ rms 43 % (alte Regel: 5 % und 41 %): Auch hier helfen bei Fokus über den Hauptspiegel Spiegelarretierung und externer Fokussierer.
- **Gerendert** (`experiments/stability_stress.mjs`, C8, 16 Szenarien grober Handhabung, beide Abläufe, zwei Seeds, 4234 Bilder): C#-Plugin-Kern und JS-Port entschieden in jedem Bild gleich. Zügige Drehungen mit Spiel, Nachkriechen und Nachrutschen starten wie vorher neu, ohne veraltete Bilder im Fenster; Gefummel, eine Hand am Tubus, Windböen, ein Seeing-Schub und eine Drehung um 0,3° starten nicht neu. Mit Drift 0,5″/s und Gefummel 30 → 18 % verworfen, mit Drift und langsamer Drehung 79 → 2 %.
- **Grenze (beim SCT schlechter als vorher):** Eine langsam und gleichmäßig gedrehte Schraube (3° über 40 s, 5° über 60 s) bewegt das Feld des SCT höchstens mit 0,5–0,8″/s, unter der Kappe und nahe an der Drift einer Montierung. Die Regel hält das für Drift und startet nicht neu (die alte Regel tat es, gerendert: 0 statt 1–2 Neustarts); das Fenster behält bis zu 52 veraltete Bilder, und die gemeldete Koma liegt bis zu 1,3 Toleranzen daneben, bis sie herausgefallen sind (etwa 70 s). Eine kleinere Beschleunigungsgrenze oder eine Lernpause nach einer Berührung half nicht, ohne die Driftverfolgung zu verlieren. Deshalb: Schrauben zügig drehen oder nach einer langsamen Drehung „Gedreht“ klicken.
- **„Gedreht“** vergisst die Vergleichsbilder und lernt die Drift aus den nächsten Bildern neu, mit der bisher gelernten Drift als Startwert; die Verschmierungsbasis bleibt (SCT; die Newton-Kollimationshilfe leert sie). Bis drei neue Stichproben da sind, gilt auch ein Versatz als ruhig, der zu gar keiner Drift passt; so blockiert eine falsche Drift (eine für Drift gehaltene langsame Drehung, ein weiterlaufender periodischer Fehler) das Lernen nicht (Regel der Newton-Kollimationshilfe seit 2026-11-30; v0.1.0 behielt die Drift samt Beschleunigungsgrenze). Synthetisch (10 Seeds), verworfene Bilder in den 60 s nach dem Klick bei 3,5 / 5 / 8 s je Bild: bei echter Drift von 0,5–0,75″/s, auch nach einer kleinen zügigen Drehung, 0–1,2 % (Drift vergessen: 11–30 / 22–43 / 49–63 %); nach einer langsamen Drehung allein, die als Drift gelernt wurde, 0 % (v0.1.0: bis 2,4 / 24 / 34 %); ein periodischer Fehler von ±20″/288 s bei 8 s 15–23 % (v0.1.0: 25–63 %, vergessen: 26 %), mit einer Drehung um 1° 0–29 % (v0.1.0: 29–75 %, vergessen: 15–48 %); Drift mit langsamer Drehung vor dem Klick 1–12 / 8–24 / 0–37 % (v0.1.0: 1–2 / 2–24 / 0–26 %, vergessen: 12–26 / 23–41 / 56–71 %). Ohne Klick ändert sich nichts. Gerendert (4 Szenarien mit Klick, beide Abläufe, 3 Seeds, 3,5 und 8 s, 2264 Bilder): C#-Kern und JS-Port entschieden bei jedem Bild gleich. Beim SCT braucht man den Knopf vor allem nach kleinen Drehungen und am Tilter, während die Montierung weiter driftet.
- **Bildtakt** (synthetisch, automatischer Ablauf): Bei 3,5 s je Bild entscheidet die Regel in Sekunden jedes Bild wie die frühere Regel je Bild. Bei 5 s verwirft eine Drift bis 0,75″/s höchstens 4 % der Bilder (alte Regel: 100 %), bei 8 s 0,5–0,75″/s 7 % (alte Regel und Regel je Bild: 100 %); 1″/s liegt über der Kappe. Einem periodischen Fehler folgt sie bei langem Takt schlechter: ±20″/288 s verwirft 4 % bei 5 s und 29 % bei 8 s. Langsame Drehungen werden bei 8 s wieder erkannt (5/5 im automatischen Ablauf), weil sich das Feld dann je Bild weiter bewegt, als eine Drift darf.

### Automatischer Ablauf: Phase 1 endet immer, Phase 2 ruht (nach der Newton-Kollimationshilfe)

Bis v0.1.1 kam der Fokussierer nie zur Ruhe: In Phase 2 wechselte er bei jedem ruhigen Bild die Seite, und Phase 1 hatte keine Grenze, wenn die Bilder keine Messung ergaben (keine Donuts, Wind oder ein Fenster unter 8 Bildern). Beim SCT kann jede Fahrt eines Hauptspiegelfokussierers außerdem den Hauptspiegel versetzen.

- **Regel:** Phase 1 endet spätestens nach 48 Bildern, mit dem, was gemessen wurde, oder mit einem Grund (zu wenige Donuts / unruhiges Feld); dann hält das Plugin an und fährt in den Fokus zurück. In Phase 2 werden beide Seiten vollständig (je 10 Bilder im Fenster von 20), dann ruht der Fokussierer auf der Ausgangsseite; das Fenster behält die andere Seite, und alle 30 Bilder wird sie in einem Zug erneuert. Jede Störung und „Gedreht“ beenden die Ruhe.
- **Spiegelshift in Ruhe:** Die Seiten sind dann verschieden alt. Die Koma der beiden Seiten wird nicht neu verglichen, und der Feldversatz zwischen ihnen wird nur direkt nach einem Seitenwechsel gemessen; sonst sähe die Drift der Montierung (50″ in 30 Bildern bei 0,5″/s) wie Spiegelshifting aus.
- **Gerendert** (`experiments/workflow_rest.mjs`, C8 und EdgeHD 8, je 3 Seeds, 120 Bilder nach Phase 1, v0.1.1 → neu): 90–96 → 11–13 Seitenwechsel je 100 Bilder; mittlerer Komafehler (nichts oder 0,5° gedreht) 0,07–0,08 → 0,08–0,09 Tol., Kippungsfehler 0,07–0,21 → 0,07–0,22 Tol. Nach einer Drehung um 3° in 12 Bildern, zu sanft für den Wackelschutz, liegt die Koma 15–18 → 14–22 Bilder lang um mehr als 0,5 Tol. daneben. Die Regel für alte Referenzen (unten) ändert daran nichts; verworfen werden 0,7–2,7 % der Bilder (mit Vergessen der alten Referenzen 0,7–2,7 %, einzeln bis 0,4 Punkte weniger).
- **Alte Referenzen nach einer Ruhe** (Regel der Newton-Kollimationshilfe): War eine Seite mehr als 6 Bilder lang nicht dran (in Ruhe bis zu 30 Bilder, die Ausgangsseite nach einer Erneuerung 10), werden ihre Referenzen entlang des Weges verglichen, den das Feld inzwischen von Bild zu Bild gemessen zurückgelegt hat, nicht entlang der jetzigen Geschwindigkeit mal der vergangenen Zeit. Die Altersreserve von 0,5″ zählt dann nur die Schritte, die nicht gemessen wurden (Seitenwechsel, gestörte Bilder), und aus solchen Vergleichen wird keine Geschwindigkeit gelernt. Eine Zwischenfassung vergaß die alten Referenzen stattdessen; dann blieb eine Drehung beim Seitenwechsel unbemerkt (10″ Feldsprung in 7–18 von 100 Läufen übersehen). Eine kürzere Grenze als 6 Bilder änderte nichts.
- **Synthetisch** (`experiments/workflow_drift.mjs`, je 100 Läufe à 250 Bilder, die ersten 31 nicht gezählt, 3,5 / 5 / 8 s je Bild, v0.1.1 → neu):
  - Drift bis 0,75″/s: höchstens 0,2 % verworfen, höchstens 0,04 falsche Neustarts des Fensters je Lauf.
  - Ein Hauptspiegel, der nach jedem Umfokussieren mit 1 / 2″ rms Streuung zurückkommt: 6–7 / 16–17 % → 0,7–0,8 / 3 % verworfen, falsche Neustarts 0,02–0,05 / 1,4 → 0–0,01 / 0,13–0,21.
  - Starker periodischer Fehler (±20″/288 s): bei 3,5 und 5 s je Bild 0–0,01 falsche Neustarts. Bei 8 s je Bild und 6,5 s Belichtung 0,65 → 1,8: Die Spur verschmiert dann viele Bilder hintereinander, und die Referenz derselben Seite ist danach 10–15 Bilder alt (die Grenze bei langem Bildtakt). Mit 3 s Belichtung 0,07 → 0,13.
  - Eine Drehung mit 10″ Feldsprung zu einem zufälligen Zeitpunkt: ohne periodischen Fehler und Spiegelstreuung in 0 → 1–5 von 100 Läufen übersehen. Fällt sie in die Erneuerung der anderen Seite, ist die Referenz der Ausgangsseite 6 Bilder alt und darf 3″ mehr abweichen; v0.1.1 verglich bei jedem Seitenwechsel mit einem 2 Bilder alten Bild. Mit Spiegelstreuung 3–12 → 4–9, bei ±20″/288 s und 8 s 16 → 13. Ein Feldsprung von 8″, nahe der Sprungschwelle von 6″: 15–33 → 11–24 von 100 übersehen.
- Der Ablauf in C# und der JS-Port entschieden auf 19 200 Zufallsbildern gleich, der Wackelschutz auf 7500 synthetischen Bildern in der Fokusfolge des Ablaufs (Ruhe, Erneuerungen, Drift, periodischer Fehler, Spiegelstreuung, Drehungen, „Gedreht“). In N.I.N.A. 3.2 (simulierte Kamera und Fokussierer) hielt das Plugin nach 48 leeren Bildern an, der Fokussierer stand wieder im Fokus; auf guten Bildern ruhte es 32 Bilder, erneuerte die andere Seite in 10 und ruhte wieder.

## Nachrechnen

| Skript | Inhalt |
|---|---|
| `experiments/sensitivity.mjs` | Designs, Toleranzen, Empfindlichkeiten, Schrauben, Kugel-Prüfung, Spiegelshift, Reste nach dem Nullen der Koma, Trennbarkeit (Abschnitte 1–3) |
| `experiments/compromise.mjs` | zufällige Werksfehler: Koma auf null gegen Feldkompromiss gegen Tilter; Zentrierfehler der klassischen Methode (Abschnitte 3, 5) |
| `experiments/budget_mc.mjs`, `budget_summary.mjs` | Bild-Monte-Carlo: Fokusseiten, Spiegelarretierung / Fokus mit dem Hauptspiegel mit Spiegelshift, Seeing, Sensoren, einzelner Donut (Abschnitt 4) |
| `experiments/refit.mjs` | Offline-Neufits der gespeicherten Donut-Stichproben: Feldmodelle, eine Seite aus Fenstern mit beiden Seiten, Kalibrierung (Abschnitt 4) |
| `experiments/figures.mjs` | `docs/images/donuts.png` |
| `experiments/plugin_mc.mjs`, `plugin_summary.mjs` | der C#-Messkern des Plugins in der Schleife (Abschnitt 8); braucht `dotnet build -c Release nina/tools/CollimationSCT.SimRunner` |
| `experiments/screw_shift.mjs` | Feldversatz und Koma je Grad einer Fangspiegelschraube, alle Presets (Abschnitt 8) |
| `experiments/drift_stability.mjs` | Wackelschutz mit Driftverfolgung an synthetischen Sternpositionen: Drift, periodischer Fehler, Berührungen, langsame Drehungen, Fokus mit dem Hauptspiegel, Spiegelkippen (Abschnitt 8) |
| `experiments/workflow_rest.mjs`, `workflow_drift.mjs` | automatischer Ablauf nach Phase 1, gerendert und synthetisch: Seitenwechsel, Genauigkeit, Neustarts und übersehene Drehungen mit ruhendem Fokussierer (Abschnitt 8) |
| `experiments/stability_stress.mjs`, `stability_stress_summary.mjs` | Wackelschutz an gerenderten Bildern mit grober Handhabung, JS gegen den C#-Kern (Abschnitt 8) |

Die Skripte schreiben nach `results/` (nicht versioniert). Die Batches von Abschnitt 4 sind `experiments/batch/jobs.txt` (Seeds 1, 2, 5, 6) und `jobs_near.txt` (Seeds 3, 4, 7, 8), drei Läufe pro Job; `experiments/batch/run_job.sh` zeigt, wie sie gestartet werden (≈ 90 min auf 5 Kernen). Die Läufe sind deterministisch: Ein erneuter Lauf von Seed 1 nach den Änderungen für das Plugin hat jede Zahl bitgenau reproduziert. Danach: `node experiments/budget_summary.mjs results/mc/*.jsonl budget=60`, `node experiments/refit.mjs results/dump/*.jsonl budget=60`. Der Batch von Abschnitt 8 ist `experiments/batch/plugin_jobs.txt` (Seeds 1, 2, vier Läufe pro Job, `run_plugin_job.sh`, ≈ 55 min auf 5 Kernen), danach `node experiments/plugin_summary.mjs results/plugin/*.jsonl`.
