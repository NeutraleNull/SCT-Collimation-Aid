# Collimating a Schmidt–Cassegrain from defocused stars: feasibility study

**English** · [Deutsch](methode.md)

Can a Schmidt–Cassegrain telescope (SCT) be collimated from defocused stars across the whole field, as the Newton and RC collimation aids do, and is that better than the usual method of centring one donut? This study answers that question in simulation only: an exact ray tracer (`core/optics.js`), the donut analysis and field fits of the RC project (`core/analysis.js`, `core/fieldfit.js`) and its seeing simulator (`core/render.js`, `core/turbulence.js`). Every number below comes from the ray tracer or from simulated images; nothing has been tested on a real telescope.

## Summary

- **Answer: yes.** An SCT can be collimated from defocused stars across the whole field with the donut analysis of the RC project. It is a simpler problem than an RC:
  - The secondary is the only control, and it is practically a pure **coma** knob: one tolerance of coma comes with at most 0.15 tolerances of field-linear astigmatism and 0.10 of focal-plane tilt.
  - The secondary holder sits at the aperture stop, so the hole in the donut barely moves with the field position (shadow parallax 0.001–0.03 against 0.23 in the RC). The hole offset is almost pure coma, and **one focus side is enough for the coma**.
- **What is measured, how accurately** (8″, APS-C, 2″ seeing, 60 s, both focus sides, near collimation; tolerances for 2″ seeing):
  - coma at the sensor centre: 0.08–0.13 tol (0.5–0.75 µm of hole offset); from one side 0.09–0.10 tol. On a classic SCT this is the **coma-free point**, measured to 0.05 mm (tolerance 0.73 mm).
  - field-linear astigmatism β (factory errors): 0.03–0.07 tol; focal-plane tilt T: 0.03–0.11 tol. Both need both focus sides on a classic SCT; one side gives T to 0.5 tol there and to 0.2 tol on the EdgeHD type.
  - the image shift between frames, which shows a mirror shift.
- **What the secondary can and cannot fix.** Zeroing the coma at the sensor centre is the right target; a field-wide compromise gains nothing (≤ 0.01 tol). What is left after that is not the secondary's: the **focal-plane tilt** (median 0.4–0.85 tol from camera tilt and factory errors; on 31–43 % of the 8″ aplanatic and EdgeHD-type telescopes T or β ends above its tolerance) and a little **factory astigmatism** (0.1–0.5 tol). A tilter fixes the tilt in every case.
- **Can the secondary be told apart from factory errors and camera tilt?** Not from the field alone: six numbers (coma, β, T) against 8–10 unknown error sources. It is not needed: the secondary is set from the coma, and what is left is reported as tilt (for the tilter) and factory astigmatism.
- **Very sensitive screws:** one coma tolerance is about 3° (2.6–4.1°) of screw turn with the M3 × 0.5 screws of current Celestron tubes; 1/8 turn throws the star 4–8′ (3–4.5 mm) across the field.
- **Focusing with the primary** is fine as such. A **mirror shift** is a real change of collimation: one tolerance of coma per 60–80″ of image shift. Lock the mirror and use an external focuser, or measure on one side and approach the measuring position and the final focus from the same direction.
- **Better than centring one donut?** On a classic SCT clearly: its field coma (8 µm of hole offset per mm) means the centred star must sit within 0.2 mm of the sensor centre and be re-centred after every turn; a star 0.5 mm off already leaves 0.5–0.7 tol. On the aplanatic and EdgeHD types a single centred donut measured in software is about as accurate for the coma (near collimation 0.11 against 0.08–0.09 tol); the field measurement adds the tilt, the factory astigmatism and the mirror shift, which the centred donut cannot see.
  - This gain is at the sensor centre. The classic SCT's own field coma reaches one tolerance 0.73 mm from the coma-free point (8″) anyway: placing the coma-free point exactly changes the rms coma over an APS-C field by well under 1 %. It matters for the centre of the field (planets, small sensors) and as the reference the rest of the field is built on; for deep-sky imaging over a large sensor the classic SCT needs a corrector whatever the collimation.
- **The plugin in the loop** (section 8): its own C# measurement core, a simulated hand test and a user who turns with an error bring 102 of 104 simulated telescopes (13 types, start coma typically 5 tolerances) below 0.5 tol of coma in two rounds of about a minute (median 0.19 tol). The weak point is the hand test on a strongly miscollimated tube: it should be done well defocused.
- **A plugin is worth it as a variant of the RC plugin** (section 6): the analysis, workflow and N.I.N.A. integration carry over; the optical model is new and the solver is much simpler (secondary for the coma, optionally a tilter for T).


## 1. Optics

### Ray tracer (`core/optics.js`)

Exact 3D ray tracing through:

- the **Schmidt plate**: flat front, even-asphere back `z = a₄(s² − 2r_n²s) + a₆s³` (s = r², neutral zone r_n = 0.866 of the aperture radius), N-BK7, 4–5 mm thick. Its front face is the aperture stop and the entrance pupil.
- the **secondary holder** (central obstruction, 2.7″ on the 8″, 3.75″ on the 11″), a short cylinder in front of the plate;
- the **primary**, spherical, with its central hole; the **secondary**, spherical (classic, EdgeHD type) or conic (aplanatic, Meade ACF type);
- the **primary baffle tube** (outside: obstruction of the incoming light; inside: vignetting of the returning beam) and the rear opening;
- for the EdgeHD type a **two-lens corrector** (N-BK7 and F2, spherical surfaces) in the baffle tube;
- the sensor, with tilt and decentre.

Misalignments are rigid motions of the parts as they are mounted:

| part | carried by | degrees of freedom in the model |
|---|---|---|
| Schmidt plate | front cell (tube) | decentre, tilt; it carries the secondary holder and the secondary mount |
| secondary | plate | tilt about its pivot (the three collimation screws), decentre on the plate |
| primary | slides on the baffle tube | axial position (focusing), tilt and decentre (play of the slide: mirror shift and flop) |
| lens group (EdgeHD type) | baffle tube | decentre, tilt |
| camera | rear cell / focuser | tilt (tilter), decentre |

A sphere is defined by its centre of curvature only. Tilting a spherical mirror about any point is therefore the same as moving its centre of curvature sideways; the tracer confirms it to five digits (C8: secondary tilt 1 mrad about its pivot and a decentre of 0.223 mm give coma 25.284 / 25.284 µm and T −1.9620 / −1.9620 mrad; primary tilt 1 mrad and decentre 0.813 mm give −35.279 / −35.279 µm). With spherical mirrors the secondary has one optical degree of freedom (2D), whatever pivot the screws use, and so has the primary. Only the conic secondary of the aplanatic type has an axis of its own: there a decentre is not the same as a tilt.

### Designs

Commercial optical prescriptions are not published. The designs are built from the usual numbers: aperture D, focal length F, primary focal length f₁ (f/2) and back focus b behind the primary vertex. The design code (`design()` in `core/optics.js`) then

1. solves the plate (a₄, a₆) for zero spherical aberration on axis;
2. re-solves the mirror spacing d and the secondary radius R₂ so that the focal length is F and the focus lies b behind the primary vertex. The neutral zone gives the plate a weak positive power (f ≈ 94 m) that the secondary magnifies 25-fold: without this step the C8 came out at F = 1890 mm with the focus 41 mm too far forward;
3. **aplanatic type:** also solves the conic constant of the secondary for zero coma (K₂ = −0.798);
4. **EdgeHD type:** solves plate, the four lens radii, d and R₂ together (Levenberg–Marquardt on traced spots over 0–21 mm of field on a flat sensor, F held at its nominal value).

**Check of the tracer:** a classical Cassegrain (paraboloid + hyperboloid) built with the same code has a sagittal coma of 8.88 µm at 14 mm field; third-order theory (the coma of a paraboloid of the same focal ratio, θF/16N²) gives 8.75 µm.

| | 8″ classic | 11″ classic | 8″ aplanatic (ACF type) | 8″ EdgeHD type | 11″ EdgeHD type |
|---|---|---|---|---|---|
| D / F / f₁ / b (mm) | 203.2 / 2032 / 406.4 / 160 | 279.4 / 2800 / 558.8 / 190 | as 8″ classic | as 8″ classic | as 11″ classic |
| mirror spacing d, R₁ / R₂ (mm) | 310.6, 812.8 / 235.0 | 432.3, 1117.6 / 310.0 | 310.4, 812.8 / 234.9 | 289.0, 812.8 / 316.8 | 410.2, 1117.6 / 388.2 |
| secondary conic K₂ | 0 | 0 | −0.798 | 0 | 0 |
| lens radii (mm) | – | – | – | −86.5 / 291 / −550 / −43.7 | −85.9 / 500 / −416 / −48.5 |
| obstruction (holder) | 34 % | 34 % | 34 % | 34 % | 34 % |
| field coma k: hole offset per mm of field | 8.01 µm | 7.93 µm | 0.08 µm | 0.13 µm | 0.17 µm |
| coma in the APS-C corner (r = 14.1 mm), tangential | 13.2″ | 9.5″ | 0.1″ | 0.2″ | 0.2″ |
| design astigmatism in the corner (rim harmonic) | 3.5 µm | 2.8 µm | 1.4 µm | 1.3 µm | 0.6 µm |
| field curvature, corner defocus | 0.48 mm | 0.36 mm | 0.67 mm | 0.06 mm | 0.05 mm |
| shadow parallax G (σ-odd hole offset per R/a per mm) | 0.014 / 0.017 | 0.013 / 0.016 | 0.001 | 0.027 | 0.030 |


- **Classic SCT:** the coma grows linearly over the field (k = hole offset per mm of field position). It is large: 13″ tangential coma in the APS-C corner of an 8″ f/10, about five times the coma of a classical Cassegrain of the same focal ratio (third-order theory 4.75×, the coma of an f/4.6 paraboloid). Moving the stop to the plate removes most of the coma of the two spherical mirrors (with the stop at the primary, C_s in the APS-C corner would be 112 µm instead of 42 µm), but not all of it: the plate sits 0.4 R₁ in front of the primary instead of at its centre of curvature (the Schmidt condition), and the secondary is spherical. A third-order calculation of the designs (with the weak power of the plate's neutral zone) agrees with the tracer: C_s 41.8 against 42.4 µm, corner defocus 0.469 against 0.477 mm, aplanatic K₂ −0.777 against −0.798. The field is also strongly curved (0.48 mm corner defocus, ≈ 7 times the depth of focus).
- **Aplanatic type:** no field coma, but the same curved field.
- **EdgeHD type:** neither field coma nor field curvature; rms spot ≤ 1.6 µm out to 14 mm on a flat sensor (Airy radius 6.7 µm).
- **Shadow parallax G:** the holder sits at the aperture stop, so its shadow hardly moves in the donut with the field position: G = 0.001–0.03 against 0.23 in the RC. The hole offset of a donut is almost pure coma (section 4).

### Observables (`SCTelescope.truth()`)

As in the RC project, computed geometrically from rings of rays traced through the aperture edge (the rim) and grazing the holder (the hole) at ±3 mm about the local best focus, on a 5 × 5 grid over 80 % of the sensor:

- **Coma c₀:** the hole offset of a donut at the sensor centre, the part that is the same inside and outside focus (σ-even), in µm on the sensor. For small coma it is 2.66 × the sagittal coma C_s (theory 3(1 − ε²) = 2.66).
- **Field coma k** (σ-even hole offset h = k q + c₀): the design coma of a classic SCT. Its **coma-free point** is q₀ = −c₀/k.
- **Astigmatism:** the σ-odd m = 2 harmonic of the rim, `A(q) = α q² + β q + γ` (complex). α is the design astigmatism, β the field-linear astigmatism of a misalignment, γ a constant astigmatism (second order, or pinched optics). For the EdgeHD type α is so small that the RC's "astigmatism centre" −β/2α is meaningless; β itself is used.
- **T:** tilt of the best-focus surface against the sensor (plane fit with curvature over 80 % of the field).
- **Image shift:** where the axial star lands; it shows the mirror shift.

## 2. Tolerances

Same rule as in the RC project, 2″ design seeing: an aberration may broaden a star by at most a third of the FWHM, b = 6.6 µm at 2032 mm and 9.1 µm at 2800 mm.

| | 8″ (all types) | 11″ (all types) |
|---|---|---|
| blur budget b | 6.57 µm | 9.05 µm |
| coma (hole offset) | 5.84 µm = 3.9 % of the donut radius at ±3 mm, 11.7 % at ±1 mm | 8.02 µm = 5.4 % / 16 % |
| coma-free point (classic only) | 0.73 mm | 1.01 mm |
| field-linear astigmatism β | 232 × 10⁻⁶ | 320 × 10⁻⁶ |
| constant astigmatism γ | 3.3 µm | 4.5 µm |
| focal-plane tilt T | 4.65 mrad | 6.42 mrad |


- Coma: tangential length 3C_s ≤ b, converted to the hole offset with the traced factor 2.66.
- Classic SCT: the same coma tolerance limits the coma-free point to 0.73 mm (8″) / 1.01 mm (11″) from the sensor centre, i.e. 97 / 134 pixels at 7.5 µm.
- Field-linear astigmatism: |β| r_corner ≤ b/2. Focal-plane tilt: T r_corner / N ≤ b. Both depend on the sensor (r_corner = 14.1 mm for APS-C).
- The classic SCT and the aplanatic type are far outside these numbers in the APS-C corners even when perfectly collimated (field curvature 0.48 / 0.67 mm against a depth of focus of ±0.066 mm; classic coma 13″). Collimation can only stop things from getting worse there; these telescopes are normally used with a reducer-corrector for imaging. The EdgeHD type is the one where the field tolerances matter.

## 3. What the secondary does, and what it cannot do

### Sensitivities (`experiments/sensitivity.mjs`)

Per 1 mrad of tilt or 1 mm of decentre, APS-C, 2″. "per coma tol" = how many tolerances of β or T come with one tolerance of coma.

**SCT 8″ f/10 classic**

| | coma [µm] | β [10⁻⁶] | T [mrad] | image shift [″] | coma / tol | β / tol | T / tol | β per coma tol | T per coma tol |
|---|---|---|---|---|---|---|---|---|---|
| secondary tilt (screws), 1 mrad | 25.4 | 48.6 | 1.96 | 91 | 4.34 | 0.21 | 0.42 | 0.05 | 0.10 |
| primary tilt, 1 mrad | 35.5 | 106 | 5.44 | 411 | 6.08 | 0.46 | 1.17 | 0.08 | 0.19 |
| plate decentre (with secondary and holder), 1 mm | 35.4 | 231 | 9.03 | 404 | 6.07 | 0.99 | 1.94 | 0.16 | 0.32 |
| plate tilt, 1 mrad | 25.3 | 46.6 | 1.95 | 90 | 4.33 | 0.20 | 0.42 | 0.05 | 0.10 |
| camera tilt, 1 mrad | 0 | 0 | 1.00 | 0 | 0 | 0 | 0.22 | – | – |

**SCT 8″ f/10 EdgeHD type**

| | coma [µm] | β [10⁻⁶] | T [mrad] | image shift [″] | coma / tol | β / tol | T / tol | β per coma tol | T per coma tol |
|---|---|---|---|---|---|---|---|---|---|
| secondary tilt (screws), 1 mrad | 31.0 | 126 | 0.40 | 113 | 5.32 | 0.54 | 0.09 | 0.10 | 0.02 |
| primary tilt, 1 mrad | 41.0 | 157 | 3.71 | 411 | 7.05 | 0.67 | 0.80 | 0.10 | 0.11 |
| plate decentre (with secondary and holder), 1 mm | 28.4 | 417 | 1.33 | 369 | 4.88 | 1.79 | 0.29 | 0.37 | 0.06 |
| plate tilt, 1 mrad | 30.9 | 123 | 0.41 | 112 | 5.31 | 0.53 | 0.09 | 0.10 | 0.02 |
| lens group decentre, 1 mm | 21.8 | 237 | 3.75 | 36 | 3.75 | 1.02 | 0.81 | 0.27 | 0.22 |
| lens group tilt, 1 mrad | 1.6 | 92 | 3.81 | 3 | 0.28 | 0.40 | 0.82 | 1.4 | 3.0 |
| camera tilt, 1 mrad | 0 | 0 | 1.00 | 0 | 0 | 0 | 0.22 | – | – |

The aplanatic type behaves like the EdgeHD type (secondary 1 mrad: 17.4 µm coma, β 0.43 tol, T 0.02 tol); its conic secondary is the only part where a decentre is not equivalent to a tilt (secondary decentre 1 mm: 21 tol of coma). The 11″ classic and EdgeHD types scale like the 8″ ones (secondary 1 mrad: 33.6 / 39.0 µm of coma = 4.2 / 4.9 tol).

- **The secondary is a coma knob.** One tolerance of coma comes with 0.04–0.15 tolerances of field-linear astigmatism and 0.01–0.10 tolerances of focal-plane tilt. In an RC the secondary moves the astigmatism centre almost as much as the coma; here it does not.
- **The plate tilt is harmless:** the plate carries the secondary, so its tilt acts like a secondary tilt and is collimated away with it (residual < 0.01 tol).
- **Coma-free pivot:** a spherical secondary has none except its own centre of curvature (235 mm on the sky side of the 8″ classic secondary), about which a tilt does nothing at all. Every tilt about the screws is a pure sideways move of that centre.

### The screws

Three screws on a circle of 13 mm (8″) / 16 mm (11″) radius (assumed). Current Celestron tubes, EdgeHD included, have M3 × 0.5 collimation screws (Celestron knowledge base): 1 mrad of tilt = 9.4° / 11.5° of screw turn. For the Meade ACF type 32 threads per inch (0.794 mm) are assumed: 5.9°. One screw turned by 1/8 turn (45°):

| | coma [tol] | β [tol] | T [tol] | image shift | 1 coma tolerance = |
|---|---|---|---|---|---|
| 8″ classic | 13.9 | 0.67 | 1.35 | 4.8′ | 3.2° |
| 8″ aplanatic (0.794 mm) | 15.2 | 2.20 | 0.11 | 7.7′ | 3.0° |
| 8″ EdgeHD type | 17.1 | 1.73 | 0.27 | 6.0′ | 2.6° |
| 11″ classic | 10.9 | 0.38 | 0.79 | 3.8′ | 4.1° |
| 11″ EdgeHD type | 12.7 | 0.94 | 0.14 | 4.5′ | 3.5° |

An SCT secondary is very sensitive: one tolerance is about 3° of screw turn, and every 1/8 turn throws the star 4–8′ (3–4.5 mm) across the field, which is why the classic procedure has to re-centre the star after each turn. The degrees scale with radius / pitch of the real screws.

### What is left when the coma is zeroed

Each factory error alone, coma zeroed with the secondary (8″, APS-C):

| factory error | amplitude | classic: coma before / β after / T after [tol] | EdgeHD type: coma before / β after / T after [tol] |
|---|---|---|---|
| primary tilt | 1 mrad | 6.1 / 0.16 / 0.58 | 7.1 / 0.04 / 0.68 |
| primary decentre | 0.3 mm | 2.2 / 0.06 / 0.21 | 2.6 / 0.02 / 0.25 |
| plate decentre | 0.3 mm | 1.8 / 0.21 / 0.41 | 1.5 / 0.39 / 0.06 |
| plate tilt | 1 mrad | 4.3 / 0.01 / 0.00 | 5.3 / 0.01 / 0.00 |
| lens group decentre | 0.1 mm | – | 0.4 / 0.14 / 0.08 |
| lens group tilt | 1 mrad | – | 0.3 / 0.43 / 0.82 |
| camera tilt | 1 mrad | 0 / 0 / 0.22 | 0 / 0 / 0.22 |

(Aplanatic type: secondary decentre 0.3 mm leaves β 0.68 and T 0.68 tol; plate decentre 0.3 mm leaves T 0.72 tol.)

### Is a compromise better than zero coma? (`experiments/compromise.mjs`)

200 random telescopes per type: plate decentre and secondary decentre ±0.3 mm, primary tilt ±1 mrad, lens group ±0.1 mm / ±1 mrad (EdgeHD type), camera tilt ±1.5 mrad, secondary ±0.6 mrad. The secondary is set from the traced observables in three ways and the result traced again (two linear steps). Median / 90th percentile, in tolerances, APS-C:

| | start: coma / β / T | coma → 0: β / T | field compromise: coma / β / T | coma → 0 and tilter: β / T | all within tolerance: coma → 0 / compromise / with tilter |
|---|---|---|---|---|---|
| 8″ classic | 6.3, 11.1 / 0.46, 0.82 / 1.08, 1.84 | 0.19, 0.32 / 0.60, 0.93 | 0.07, 0.10 / 0.19, 0.32 / 0.60, 0.92 | 0.19, 0.32 / 0 | 95 % / 95 % / 100 % |
| 8″ aplanatic | 5.8, 10.4 / 0.59, 0.95 / 0.91, 1.75 | 0.53, 0.76 / 0.85, 1.67 | 0.07, 0.10 / 0.52, 0.75 / 0.85, 1.67 | 0.53, 0.76 / 0 | 57 % / 57 % / 100 % |
| 8″ EdgeHD type | 7.1, 11.2 / 0.84, 1.39 / 0.84, 1.45 | 0.45, 0.73 / 0.79, 1.35 | 0.04, 0.06 / 0.44, 0.72 / 0.79, 1.35 | 0.45, 0.73 / 0 | 69 % / 69 % / 100 % |
| 11″ classic | 5.6, 9.6 / 0.30, 0.51 / 0.76, 1.19 | 0.12, 0.20 / 0.42, 0.64 | 0.03, 0.05 / 0.12, 0.20 / 0.42, 0.64 | 0.12, 0.20 / 0 | 100 % / 100 % / 100 % |
| 11″ EdgeHD type | 6.3, 9.8 / 0.56, 0.91 / 0.65, 1.08 | 0.29, 0.48 / 0.59, 1.02 | 0.02, 0.03 / 0.29, 0.48 / 0.59, 1.02 | 0.29, 0.48 / 0 | 90 % / 90 % / 100 % |

- **Zero coma is the right target.** Letting the secondary trade coma for astigmatism and tilt over the whole sensor gains nothing measurable (β and T change by ≤ 0.01 tol) and costs 0.02–0.07 tol of coma.
- After zeroing the coma, **the focal-plane tilt is what is left**: median 0.4–0.85 tol. In 31 % (8″ EdgeHD type) and 43 % (8″ aplanatic) of the telescopes T or β ends above its tolerance, in 10 % of the 11″ EdgeHD type. A tilter brings every one of them within tolerance; the factory astigmatism β stays (median 0.1–0.5 tol, below tolerance in > 90 %).
- The classic types look better here only because their tolerances are measured against a field that is already far worse (section 2).


### Can the error sources be told apart? (`sensitivity.mjs`, separability)

From the whole field the measurement gets six numbers: coma (2), β (2) and T (2). The sources are the secondary, the primary, the plate decentre and the camera tilt (plus the lens group for the EdgeHD type), 8–10 unknowns. With the columns scaled to the typical amplitudes and the rows to the tolerances, the singular values are (8″ classic) 7.8, 7.8 (coma), 0.51, 0.51, 0.10, 0.10, 0, 0; EdgeHD type 9.0, 9.0, 0.48, 0.48, 0.40, 0.40, then four zeros.

- At least one 2D combination of all sources is invisible: secondary, primary, plate and camera moving together like a tilt of the whole tube against the camera. Only the pointing changes.
- The second-weakest pair (0.1–0.4 tol at typical amplitudes) mixes the plate decentre with the camera tilt: both show only in β and T.
- **So no: from the field alone the factory errors and the camera tilt cannot be told apart, and the secondary's share of β and T cannot be separated from them either.** It does not have to be. The secondary is set from the coma alone; whatever β and T are left belong to the factory and the camera, and the measurement says how large they are. A β above a fraction of its tolerance is a factory error (a camera tilt produces none). T is corrected by a tilter whatever its source; without one, the share of the secondary in T (≤ 0.1 tol per coma tol) is too small to be worth trading coma for.


## 4. Measurement from donut images

### Simulation (`experiments/budget_mc.mjs`)

As in the RC study: random star field (≈ 90 stars, 6.5–11.5 mag) plus one 8 mag star placed up to 0.5 mm from the sensor centre (the star of the classic method), von Kármán phase screens (2″ seeing, ground layer 3 m/s and a high layer), 2 s exposures, 1.5 s per frame for download and focuser, APS-C at bin 2 (7.5 µm, 0.76″/px), ±3 mm defocus (donut radius 20 px, hole 7 px), 40–55 usable donuts per frame. Each telescope gets random factory errors, camera tilt and a detuned secondary as in the compromise study (start coma typically 6 tolerances, up to 11). Twelve trials per condition (four seeds × three). Errors are median / 90th percentile against the traced truth.

The donut analysis of the RC project is used unchanged. Three things in the field fits are new for the SCT:

1. **Hole offset with quadratic field terms.** The large field coma of a classic SCT is read a little short at the field edge, and misalignment adds field-quadratic coma; with a linear model both leak into c₀. Quadratic terms halve the coma error of the classic types (refit of the same images, 60 s: 8″ 0.33 → 0.14 tol, 11″ 0.58 → 0.34 tol) and do not change the aplanatic ones (`experiments/refit.mjs`).
2. **Donut size with σ-odd terms.** The donut radius is the distance from focus times a scale that varies over the field (cone angle, and the coma itself, see below). That part flips sign with the focus side. Without fitting it, T was biased whenever the two sides covered the field differently: one example gave 2.6 mrad against a true 8.2 mrad, with the terms 9.2 mrad.
3. **One focus side:** G is fixed to the traced value (it is nearly zero) and the constant part of the hole offset is taken as the coma. No shadow calibration is needed.

**Scale of the coma.** The image analysis reads a large coma slightly short: measured / true 0.97 / 0.98 (8″ classic / EdgeHD type), 0.99 (aplanatic), 0.91 and 0.93 (11″ classic and EdgeHD type), the shortfall growing to about 10 % at 10 tolerances of coma (the bright side of a comatic ring moves the 50 % edge). A correction then leaves a few per cent of the start coma; the second round removes it. The RC plugin has the same kind of factor (`COMA_CAL` 0.965); the SCT plugin keeps 1.0 and carries the shortfall as an error term (4 % of the coma), because the second round removes it anyway.

### Accuracy, both focus sides, mirror locked (60 s, APS-C, 2″)

| | coma [tol] | coma [µm] | β [tol] | T [tol] | after one correction: coma / β / T [tol] |
|---|---|---|---|---|---|
| 8″ classic | 0.14 / 0.29 | 0.8 / 1.7 | 0.06 / 0.11 | 0.15 / 0.28 | 0.14 / 0.25 / 0.74 |
| 11″ classic | 0.34 / 0.50 | 2.7 / 4.0 | 0.05 / 0.08 | 0.08 / 0.11 | 0.36 / 0.15 / 0.51 |
| 8″ aplanatic | 0.10 / 0.14 | 0.6 / 0.8 | 0.04 / 0.05 | 0.05 / 0.06 | 0.10 / 0.58 / 0.91 |
| 8″ EdgeHD type | 0.06 / 0.29 | 0.4 / 1.7 | 0.13 / 0.24 | 0.24 / 0.32 | 0.05 / 0.60 / 0.78 |
| 11″ EdgeHD type | 0.27 / 1.01 | 2.2 / 8.1 | 0.04 / 0.06 | 0.04 / 0.08 | 0.32 / 0.37 / 0.59 |

"After one correction" turns the secondary as advised (coma to zero) and traces the result; β and T are what the secondary leaves (section 3). The large 90th percentiles of the 11″ EdgeHD type come from the trials that started at 9–10 tolerances of coma (the scale effect above). The 11″ tubes ran at ±3 mm like the 8″ ones: their donuts (radius 20 px at 0.55″/px) are then only 3.6 times the seeing FWHM, below the 6 times the plugin's assistant asks for. The plugin goes to about 5 mm there by itself (section 8), and the errors of the 11″ tubes are smaller then. The median of the coma error falls with time (30 / 60 / 120 s: 8″ classic 0.14 / 0.14 / 0.09 tol, 8″ EdgeHD type 0.13 / 0.06 / 0.04 tol), the 90th percentile hardly (0.40 / 0.29 / 0.28 and 0.24 / 0.29 / 0.29 tol): it comes from the strongly detuned starts, where the scale effect, not the seeing, dominates. Near collimation the noise is what remains:

| near collimation (start ≤ 2 tol of coma), 60 s | coma [tol] | coma [µm] | coma-free point [mm] | β [tol] | T [tol] |
|---|---|---|---|---|---|
| 8″ classic, both sides | 0.13 / 0.15 | 0.74 / 0.90 | 0.05 / 0.13 (tol. 0.73) | 0.07 / 0.11 | 0.11 / 0.13 |
| 8″ classic, both sides, primary focus, 20″ shift | 0.11 / 0.17 | 0.64 / 0.97 | 0.05 / 0.12 | 0.07 / 0.11 | 0.10 / 0.17 |
| 8″ classic, extrafocal only | 0.09 / 0.17 | 0.53 / 1.00 | 0.07 / 0.14 | 0.21 / 0.38 | 0.53 / 0.92 |
| 8″ aplanatic, both sides | 0.08 / 0.11 | 0.49 / 0.65 | – | 0.03 / 0.03 | 0.03 / 0.07 |
| 8″ EdgeHD type, both sides | 0.09 / 0.11 | 0.52 / 0.65 | – | 0.03 / 0.05 | 0.06 / 0.11 |
| 8″ EdgeHD type, extrafocal only | 0.10 / 0.14 | 0.56 / 0.83 | – | 0.23 / 0.25 | 0.18 / 0.24 |

(30 s: 0.11–0.15 tol median for the coma.) Close to collimation every type measures the coma to 0.08–0.13 tolerances (0.5–0.75 µm of hole offset) in a minute, β and T to 0.03–0.11 tol with both sides. The one-side T of the classic type is much better here (0.5 tol) than with a detuned start (2.5 tol), as expected from its cause, the coma itself.

### One focus side or both

| 60 s, mirror locked | coma [tol] | β [tol] | T [tol] |
|---|---|---|---|
| 8″ classic, both sides | 0.14 / 0.29 | 0.06 / 0.11 | 0.15 / 0.28 |
| 8″ classic, extrafocal only | 0.12 / 0.24 | 0.62 / 0.83 | 2.55 / 3.55 |
| 8″ classic, intrafocal only | 0.18 / 0.44 | 0.60 / 0.85 | 2.81 / 4.02 |
| 8″ aplanatic, extrafocal only | 0.11 / 0.15 | 0.04 / 0.07 | 0.05 / 0.09 |
| 8″ EdgeHD type, extrafocal only | 0.21 / 0.31 | 0.16 / 0.28 | 0.20 / 0.34 |

- **Coma: one side is enough** on every type, because the holder sits at the aperture stop (G ≈ 0). The RC needed the shadow calibration for that; here a calibration from a both-side window (refit: one side of the second half of a window, corrected by the offset one side − both sides of the first half) did not improve anything (0.2–0.4 tol either way).
- **T and β need both sides on a classic SCT.** A comatic donut looks larger by about C_s²/R (traced: C8, C_s 9.5 µm, donut radius 150 µm: 0.61 µm); the cross term between the constant coma and the field coma (2 c₀·k q) grows linearly over the field and flips sign with the focus side, so on one side it looks like a focal-plane tilt of several tolerances. On the aplanatic and EdgeHD types (no field coma) one side gives T to 0.06–0.3 tol. β from one side has α and the vignetting fixed to the model and is biased on the classic type.
- For a plugin: measure coma, β and T on both sides once (phase 1), then follow the coma on one side while turning (phase 2). The secondary hardly changes T (≤ 0.1 tol per coma tol), so T from phase 1 stays valid.

### Focusing with the primary, mirror shift

| 60 s, 8″ classic, both sides | coma [tol] | T [tol] | coma difference between the two focus sides [tol] |
|---|---|---|---|
| mirror locked, camera moved | 0.14 / 0.29 | 0.15 / 0.28 | 0 |
| focused with the primary, no shift | 0.13 / 0.26 | 0.15 / 0.27 | 0 |
| focused with the primary, 20″ shift between the sides | 0.11 / 0.28 | 0.19 / 0.28 | 0.29 |
| focused with the primary, 60″ shift between the sides | 0.13 / 0.27 | 0.30 / 0.36 | 0.88 |
| 8″ EdgeHD type, primary, 20″ shift | 0.10 / 0.28 | 0.21 / 0.30 | 0.34 |
| 8″ classic, primary, one side only | 0.14 / 0.22 | 2.54 / 3.60 | – |

- Moving the primary by ±0.12 mm for ±3 mm of defocus (25 × magnification) changes nothing by itself.
- **A mirror shift is a real change of the collimation**, not a measurement error: 1 coma tolerance per 68″ of image shift on the 8″ classic (58″ EdgeHD type, 83″ aplanatic, 70″ / 62″ on the 11″), because the shift is a sideways move of the primary's centre of curvature. A both-side measurement then reports the mean of two states that differ by 0.3 tol (20″) or 0.88 tol (60″); which of them the telescope has when it is focused for imaging depends on how the primary was moved last.
- So with primary focusing: lock the mirror and use an external focuser; or measure on one side only and always approach both the measuring position and the final focus from the same direction (N.I.N.A.'s backlash compensation "overshoot" does this). The image shift between frames is visible in the star positions; a plugin can show it and warn above ≈ 20″.

### Other conditions (both sides, mirror locked, 60 s)

| | coma [tol] | β [tol] | T [tol] |
|---|---|---|---|
| 8″ classic, 3.5″ seeing, wind 5 m/s | 0.30 / 0.60 | 0.10 / 0.17 | 0.16 / 0.28 |
| 8″ EdgeHD type, 3.5″ seeing, wind 5 m/s | 0.34 / 1.13 | 0.09 / 0.21 | 0.22 / 0.30 |
| 8″ classic, ±4 mm (radius 28 px) | 0.09 / 0.17 | 0.07 / 0.12 | 0.11 / 0.18 |
| 8″ EdgeHD type, full frame, bin 3, ±4.5 mm (tol. β 152 × 10⁻⁶, T 3.03 mrad) | 0.09 / 0.29 | 0.27 / 0.58 | 0.59 / 1.04 |

- The classic SCT gains from a larger defocus (±4 mm): its field coma is then smaller compared with the donut.
- On full frame the EdgeHD type is at the limit for T and β: the tolerances are tighter (corner radius 21.6 mm instead of 14.1 mm), and the baffle takes 7 % of the light of a star at 0.9 of the half diagonal (2.5 % on APS-C), which clips the corner donuts.


## 5. Compared with centring one donut

The classic method: put a bright star in the middle of the field, defocus, turn the secondary until the shadow sits in the centre of the donut, re-centre the star after every turn, repeat, and finish in focus at high magnification. Compared with the field measurement:

![Simulated extrafocal donuts](images/donuts.png)

*Simulated donuts, +3 mm, 0.8″ seeing, at the sensor centre, half way out and near the APS-C corner. Rows: 8″ classic aligned; 8″ classic collimated on a star 1 mm from the centre (the centre donut then has 1.4 tolerances of coma, which is not visible); 8″ EdgeHD type aligned; 8″ EdgeHD type with 1 tolerance of coma (`experiments/figures.mjs`).*

**1. Where does the classic method put the coma?** At the star. On the aplanatic and EdgeHD types that is the same everywhere (k ≈ 0.1 µm/mm: the star may sit 11–17 mm off centre for 0.25 tol). On a classic SCT it is not (`compromise.mjs`):

| coma left at the sensor centre [tol] when the donut of a star r from the centre is made concentric | r = 0.25 mm | 0.5 mm | 1 mm | 2 mm | r for 0.25 tol |
|---|---|---|---|---|---|
| 8″ classic (k = 8.0 µm/mm) | 0.34 | 0.69 | 1.37 | 2.75 | 0.18 mm |
| 11″ classic (k = 7.9 µm/mm) | 0.25 | 0.49 | 0.99 | 1.98 | 0.25 mm |

The star has to sit within 0.2 mm (25 pixels at 7.5 µm) of the sensor centre, and every 1/8 turn of a screw throws it 4–6 mm away again. The field measurement fits k and gives the coma at the centre whatever star is where. Image Monte Carlo, 8″ classic, 60 s: one donut (star ≤ 0.5 mm off) 0.60 / 0.91 tol, the whole field 0.14 / 0.29 tol; star ≤ 2 mm off: 1.83 / 2.44 tol against 0.13 / 0.26 tol. Removing k q from the single donut with the model value helps (0.15 / 0.60 and 0.16 / 0.26 tol), but needs the position of the star and the field coma, i.e. the field model.

**2. How accurate is one donut, measured in software?** On the aplanatic and EdgeHD types about as accurate as the whole field: 60 s, both sides, 0.15 / 0.21 tol against 0.10 / 0.14 tol (aplanatic), 0.09 / 0.51 against 0.06 / 0.29 tol (EdgeHD type). Near collimation (start ≤ 2 tol): 0.11 / 0.17 against 0.08 / 0.11 tol (aplanatic), 0.11 / 0.27 against 0.09 / 0.11 tol (EdgeHD type); on the 8″ classic the single donut stays at 0.57 / 0.82 tol because of k q, 0.10 / 0.17 tol once k q is removed with the model. As in the RC study, the ground-layer seeing moves the holes of all donuts of a frame together, so more donuts help less than more frames.

**3. By eye.** One coma tolerance is a shadow offset of 3.9 % of the donut radius at ±3 mm and 12 % at ±1 mm on the 8″ (5.4 % / 16 % on the 11″). That is why the classic procedure ends close to focus or in focus, where it needs good seeing. The eye was not simulated.

**4. What the centred donut cannot see:** the focal-plane tilt (camera tilt and factory errors; the largest error left on the aplanatic and EdgeHD types after collimation, section 3), the factory astigmatism β, and a mirror shift between measuring and imaging. The field measurement reports all three from the same frames.

**Verdict.** On a classic SCT the field measurement is clearly better than centring one donut unless the star is placed and re-centred to about 0.2 mm in software. The gain is at the sensor centre: the design coma of a classic SCT reaches one tolerance 0.73 mm (8″) from the coma-free point, so where exactly that point lies changes the rms coma over an APS-C field by well under 1 % (0.5 mm off: +0.2 %, at most 4 % in a corner). On the aplanatic and EdgeHD types it is no better for the coma itself, but it is better as a whole: it measures what the centred donut cannot see, and it does not need a centred star.


## 6. Would a plugin be worth it, and how would it differ from the RC plugin?

**Worth it, as a variant of the RC plugin, with a narrower promise than the RC plugin.** The reasons:

- The expensive parts exist and carry over unchanged: donut analysis, field fits, seeing-robust windows, shake protection and field-jump detection, the two-phase workflow, the N.I.N.A. integration and the C# port. An SCT version needs a new optical model (this tracer, ported) and a much simpler solver.
- What it adds over a careful centred-donut collimation is real but specific: on a classic SCT the coma-free point lands on the sensor centre without placing and re-centring a star; on every SCT it measures the camera tilt (the largest remaining error of an EdgeHD type after collimation) and reports factory astigmatism and mirror shift, which the centred donut cannot see.
- It cannot do more than the secondary allows. On an SCT that is the coma; anything else needs a tilter or the factory.

**How it would differ from the RC plugin:**

| | RC plugin | SCT version |
|---|---|---|
| controls | primary (3 push-pull pairs), secondary, tilter | secondary only (2 tilt axes via 3 screws), optional tilter |
| solver target | coma, astigmatism centre and T to zero, 6 × 6 | coma to zero (2 × 2), T with the tilter (2 × 2); β and γ only reported |
| hole-offset model | parallax G large, field coma k ≈ 0 | G ≈ 0; classic SCT: field coma k large (8 µm/mm), quadratic terms, coma-free point shown |
| one focus side | needs the shadow calibration for the coma | coma from one side without calibration (or with a constant offset); T only from both sides |
| donut size fit | per-frame focus, tilt, curvature | plus σ-odd terms (the donut scale varies over the field), else T is biased when the two sides cover the field differently |
| screws | 1 tolerance = several degrees at the primary | 1 tolerance ≈ 3° of a secondary screw (M3 × 0.5), 1/8 turn moves the image by 4–8′: advice in degrees, field jumps after every turn |
| focusing | focuser | often the primary: mirror shift. Recommend the mirror lock and an external focuser, or one focus side with N.I.N.A.'s backlash overshoot (always the same approach direction); show the image shift between frames as a warning (1 tolerance of coma per ≈ 60–80″) |
| telescope data | D, F, f₁, b, screw circle | type (classic / aplanatic / Edge), D, F, b, screw circle and pitch; reducers change k and the curvature, which the field fit measures |
| extra diagnostics | astigmatism nodes, pinched mirror | factory astigmatism β (corrector decentre, lens group), pinched corrector/mirror γ, mirror shift |


## 7. Limits

1. **No real data.** The next step would be intra/extra series (FITS) of a real C8/EdgeHD before and after a deliberate 1/16 turn of one secondary screw.
2. **Designs are reconstructions.** SCT prescriptions are not published. The classic and aplanatic layouts follow from the nominal F (f/10, f/11), an f/2 primary and the back focus; the EdgeHD lens group is a two-lens design of this study that reaches the same kind of flat, coma-free field. Real field coma, curvature and lens-group sensitivities will differ in detail. The method does not depend on them: k, α and the curvature are fitted from the field.
   - The reconstructed EdgeHD type has a much weaker secondary than the classic (R₂ 317 against 235 mm, spacing 289 against 311 mm); its lens group works as a ≈ 1.3× negative group. Its secondary sensitivities (31 µm of coma and 113″ of image shift per mrad against 25 µm and 91″) follow from that and need not hold for the real EdgeHD.
   - Celestron's EdgeHD white paper gives native focal lengths of 2125, 2321, 2788 and 3857 mm (EdgeHD 8, 9.25, 11, 14) and a 92.3 mm secondary on the 11″; this study uses the nominal 2032, 2350, 2800 and 3910 mm and 95.3 mm. Meade gives 76 mm (37 %) of obstruction for the 8″ ACF, here 68.6 mm. The tolerances and the turns change by as much (≤ 5 %); the conclusions do not.
   - The corrector plate is N-BK7 here; Celestron uses soda-lime float glass (white paper). The difference in index (1.52 against 1.517) is absorbed by the design solve.
3. **Factory errors** were drawn uniformly within ±0.3 mm (plate and secondary decentre), ±1 mrad (primary tilt, lens group tilt), ±0.1 mm (lens group decentre) and ±1.5 mrad (camera tilt). Measured values for production tubes were not available.
4. **Screw geometry:** the circle radius (13/16 mm) is assumed, the pitch is Celestron's (M3 × 0.5) and for Meade assumed (0.794 mm); the degrees scale with radius/pitch. The pivot of the secondary does not matter for a spherical secondary.
5. **Mirror flop** with pointing (the primary moving when the tube changes altitude) is not modelled: collimate near the altitude you image at, with the mirror locked if possible.
6. **Reducers** (f/6.3, 0.7× EdgeHD) are not modelled. They change the field coma and curvature and need their own model data.
7. **Tube currents** were not simulated here (the RC study found them harmless with both focus sides).
8. **Baffle check:** the beam going up from the primary to the secondary is not checked against the outside of the primary baffle tube. On the 8″ tubes it clears it by 1.2 mm on axis, 0.4 mm at the APS-C corner and about 0 in the full-frame corner (C6 1.6 mm, larger tubes 4–6 mm): only the hole edge of full-frame corner donuts can be clipped a little more than modelled.


## 8. The plugin, and the plugin in the loop

The N.I.N.A. plugin built on this study is described in [nina/README.md](../nina/README.md). It follows section 6. For the plugin, `core/optics.js` gained presets for further tubes (`PRESETS`: C6, C9.25, C14, EdgeHD 9.25″ and 14″, ACF 10″, 12″, 14″), built like the study's tubes from the nominal aperture, focal length and obstruction with scaled mechanics (see limit 2 for the published values). The C# port of the ray tracer, the field fits and the solver is checked against the JS code with `experiments/export_optics_fixtures.mjs` and `experiments/export_fixtures.mjs` (the designs of all 13 presets agree to the last digit). The coma error floor of the plugin (0.4 µm per component plus 4 % of the coma) comes from the image Monte Carlo of section 4.

### Monte Carlo with the plugin in the loop (`experiments/plugin_mc.mjs`)

The JS simulator renders the frames as in section 4 (APS-C at bin 2, 2″ seeing, 2 s exposures, random factory errors, camera tilt and a detuned secondary). The plugin's own measurement core, `CollimationSession` in C# (driven by `nina/tools/CollimationSCT.SimRunner`), measures them and gives the screw advice. A simulated user turns the three screws as advised, with an error of 5 % + 0.3° (rms) per screw, and the next round begins: two rounds of 16 frames (56 s each, the focus sides alternating), 8 trials per telescope.

- The plugin gets what a user would give it, nothing from the simulator: no truth, no camera rotation (random 0–360° per trial), and the screw positions from a traced **hand test** (±3 mm intrafocal, before the first round, on the miscollimated tube).
- The defocus follows the assistant as in the automatic workflow (start ±3 mm, changed at most twice in the first round): the 6″, 8″ tubes stay at 3 mm, the 9.25″ go to 4.1 mm, the 10–12″ to 4.3–5.3 mm, the 14″ to 6.2–7.5 mm.

| 2 rounds, both sides | start coma [tol] | 1st round: coma error | T error | after the 1st turn | 2nd round: coma error | after the 2nd turn | the same, turned exactly | final < 0.5 tol |
|---|---|---|---|---|---|---|---|---|
| C6 | 6.8 / 12.5 | 0.18 / 0.31 | 0.28 / 0.41 | 0.43 / 0.85 | 0.10 / 0.20 | 0.29 / 0.41 | 0.12 / 0.20 | 8 / 8 |
| C8 | 6.4 / 10.6 | 0.20 / 0.58 | 0.18 / 0.24 | 0.46 / 1.11 | 0.09 / 0.23 | 0.24 / 0.47 | 0.08 / 0.25 | 8 / 8 |
| C9.25 | 4.0 / 6.5 | 0.13 / 0.16 | 0.05 / 0.08 | 0.17 / 0.40 | 0.10 / 0.21 | 0.12 / 0.37 | 0.09 / 0.22 | 8 / 8 |
| C11 | 5.7 / 9.2 | 0.08 / 0.16 | 0.07 / 0.10 | 0.30 / 0.60 | 0.09 / 0.15 | 0.18 / 0.40 | 0.09 / 0.15 | 8 / 8 |
| C14 | 4.9 / 7.9 | 0.12 / 0.28 | 0.06 / 0.12 | 0.25 / 0.67 | 0.11 / 0.20 | 0.20 / 0.30 | 0.10 / 0.21 | 8 / 8 |
| EdgeHD 8 | 6.8 / 14.6 | 0.06 / 1.30 | 0.25 / 0.44 | 0.46 / 2.07 | 0.07 / 0.18 | 0.37 / 0.48 | 0.09 / 0.25 | 8 / 8 |
| EdgeHD 9.25 | 4.2 / 8.7 | 0.10 / 0.16 | 0.04 / 0.07 | 0.27 / 0.75 | 0.09 / 0.17 | 0.19 / 0.30 | 0.14 / 0.18 | 8 / 8 |
| EdgeHD 11 | 5.9 / 12.5 | 0.12 / 0.19 | 0.04 / 0.14 | 0.47 / 1.92 | 0.09 / 0.11 | 0.25 / 0.49 | 0.09 / 0.42 | 8 / 8 |
| EdgeHD 14 | 5.2 / 10.6 | 0.12 / 0.51 | 0.07 / 0.16 | 0.65 / 5.52 | 0.09 / 0.17 | 0.19 / 2.78 | 0.09 / 2.70 | 6 / 8 |
| ACF 8 | 5.1 / 9.9 | 0.06 / 0.10 | 0.05 / 0.06 | 0.28 / 0.76 | 0.05 / 0.19 | 0.21 / 0.38 | 0.05 / 0.19 | 8 / 8 |
| ACF 10 | 4.8 / 8.7 | 0.09 / 0.17 | 0.05 / 0.07 | 0.22 / 0.64 | 0.09 / 0.15 | 0.16 / 0.42 | 0.09 / 0.16 | 8 / 8 |
| ACF 12 | 4.5 / 7.9 | 0.09 / 0.21 | 0.05 / 0.09 | 0.21 / 0.63 | 0.09 / 0.15 | 0.18 / 0.42 | 0.09 / 0.19 | 8 / 8 |
| ACF 14 | 4.4 / 7.4 | 0.09 / 0.15 | 0.04 / 0.07 | 0.26 / 0.67 | 0.09 / 0.18 | 0.21 / 0.35 | 0.09 / 0.24 | 8 / 8 |

- **Two rounds are enough.** Over all 104 trials (start coma 4.8 / 8.7 tol, up to 14.6) the coma after the second turn is 0.19 / 0.40 tol; 102 trials end below 0.5 tol, 103 below 1 tol. Turned exactly as advised it would be 0.08 / 0.20 tol: what is left is mostly the user's turning error, not the measurement.
- **The measurement** reads the coma to 0.09 / 0.21 tol in the first round and 0.08 / 0.17 tol in the second, the focal-plane tilt to 0.05 / 0.24 tol, β to 0.03 tol. The error the plugin states covers the real one (within two times) in 97 % of the results.
- **The hand test is the weak point.** At ±3 mm on a strongly miscollimated tube the coma distorts the donut: the screw positions came out 2.4° (median), 5.5° (90th percentile) and up to 28° off. The two EdgeHD 14 trials that did not reach 0.5 tol are the ones with 16° and 28°; they converge, but more slowly (a rotated correction leaves 2 sin(θ/2) of the coma: 0.48 at 28°). Traced separately, the error falls at a larger defocus: EdgeHD 14 26° at ±3 mm, 9° at ±6 mm, 5° at ±9 mm; 8″ tubes 4–9° → 2–4° at ±6 mm. The plugin's instructions now ask for 6 mm or more (9 mm on 11–14″ tubes).
- **A larger defocus helps the 8″ tubes too:** fixed ±4 mm instead of ±3 mm gives a first-round coma error of 0.08 / 0.27 tol on the C8 (0.20 / 0.58 at ±3 mm) and 0.09 / 0.31 on the EdgeHD 8 (0.06 / 1.30). The plugin's default is therefore ±4 mm now.
- The tilt that is left after collimation (0.50 / 0.98 tol over all trials) is not the secondary's: a turned secondary would leave the same (section 3).

| special cases, 8 trials each | 1st round: coma error | after the 1st turn | after the 2nd turn | |
|---|---|---|---|---|
| C8, one side (extrafocal) | 0.14 / 0.47 | 0.41 / 1.01 | 0.18 / 0.48 | coma only, as designed |
| EdgeHD 8, one side | 0.14 / 1.22 | 0.45 / 1.85 | 0.36 / 0.43 | |
| ACF 8, one side | 0.08 / 0.17 | 0.32 / 0.80 | 0.17 / 0.39 | |
| C8, without a focuser | 0.14 / 0.51 | 0.37 / 1.56 | 0.22 / 0.29 | random side, the plugin does not know it |
| EdgeHD 8, without a focuser | 0.18 / 0.37 | 0.66 / 1.42 | 0.15 / 0.38 | |
| C8, focuser reversed | 0.20 / 0.58 | 0.46 / 1.11 | 0.24 / 0.47 | turned round in every both-side result (C11, ACF 8, EdgeHD 8 too); the same results as the right way round |
| C8, tighten only | 0.20 / 0.58 | 0.43 / 1.11 | 0.22 / 0.45 | the same as balanced |
| C8, with tilter | 0.12 / 0.27 | 0.39 / 0.58 | 0.20 / 0.33 | final T 0.07 / 0.17 tol (without: 0.75 / 0.83) |
| EdgeHD 8, with tilter | 0.11 / 0.30 | 0.72 / 1.42 | 0.17 / 0.26 | final T 0.06 / 0.07 tol (without: 0.98 / 1.28) |
| C8, 3.5″ seeing, wind 5 m/s | 0.56 / 1.36 | 0.88 / 1.75 | 0.31 / 0.44 | 8 / 8 below 0.5 tol |
| EdgeHD 8, 3.5″ seeing, wind 5 m/s | 0.35 / 2.67 | 0.78 / 3.41 | 0.33 / 0.65 | 7 / 8 below 0.5 tol |

- **Mirror shift** (C8, focused with the primary): with 60″ of image shift between the sides the coma of the two sides differs by 0.88 / 1.05 tol and the plugin warns in 75 % of the results; with 20″ (0.32 / 0.50 tol) and with a locked mirror (0.11–0.28 median, 90th percentile ≤ 0.47 over all tubes) it never warns. The threshold of 0.75 tol is therefore set for shifts of about a minute of arc and more. The collimation itself converges in both cases (0.21 / 0.45 and 0.23 / 0.45 tol after two rounds): the plugin sets the mean state, the warning tells the user that focusing in a different direction changes it.
- **Found by this test:**
  - (fixed in the plugin) the shake protection rejected every frame when the field had a steady smear from the start (an EdgeHD 8 with 15 tolerances of coma broadens all rims to one side by 0.7 px, more than the 0.05 px it assumed before the first accepted frame). It now takes the smear of the last frames as its baseline until it has one of its own;
  - the defocus: at a fixed ±3 mm the C14 read the coma 13–18 % short (errors up to 1 tol) and the C11 with 0.37 instead of 0.08 tol, because their donuts were only 2–3.6 times the seeing FWHM. The plugin's automatic workflow sets the defocus itself; the test does the same now.

### Shake protection with drift tracking (taken over from the Newton aid)

The shake protection drops frames while the telescope shakes and restarts the measurement window when the field jumps, i.e. when a screw was turned (comparison with the last frame at the same focus position). The Newton aid extended it to follow a field that wanders slowly: the drift (″/s) is the median of the recent shifts per second, capped at 0.86″/s (3″ per frame at 3.5 s), learnt with an allowance for the longer frame interval while it is being established, and once established it may change only like a mount accelerates (0.0245″/s²); the frames carry their capture time. The steady and jump thresholds stay per frame (they come from the seeing, not from the seconds). The SCT plugin and the demo use the same rule unchanged; the SCT's own additions stay (smear margin in arcsec, smear baseline from the other focus positions and, before the first accepted frame, from the last frames). "Turned" keeps the learnt drift.

- **Field shift per degree of a secondary screw** (`experiments/screw_shift.mjs`): 3.9″ (C14) to 10.3″ (ACF 8), 6.5″ on the C8; one coma tolerance is 21–33″ of field shift. The jump threshold of 6″ is thus 0.2–0.3 tolerances of coma, the steady threshold of 3″ about half of that: the thresholds fit the SCT as they are.
- **Synthetic** (`experiments/drift_stability.mjs`, C8 at 0.76″/px, 3.5 s per frame, automatic workflow, old → new): drift 0.5″/s 71 → 2.6 % of the frames dropped, 0.75″/s 100 → 2.9 %, periodic error ±20″/288 s 24 → 2.4 %; a turned screw (2°, 13″) restarts exactly once in both. A mirror flop (a creep of 0.05″/s is followed, a step of 15″ restarts) and the primary's offset between the focus sides (sides are not compared with each other) are handled. Each refocus with the primary scatters, though: at 1″ rms 9 % of the frames are dropped, at 2″ rms 43 % (old rule: 5 % and 41 %): with a focuser on the primary the mirror lock and an external focuser help here too.
- **Rendered** (`experiments/stability_stress.mjs`, C8, 16 scenarios of rough handling, both workflows, two seeds, 4234 frames): the C# plugin core and the JS port decided the same on every frame. Brisk turns with backlash, creep and slips restart as before, without stale frames in the window; fumbling, a hand on the tube, wind gusts, a seeing burst and a 0.3° turn do not restart. With drift 0.5″/s and fumbling 30 → 18 % dropped, with drift and a slow turn 79 → 2 %.
- **Limit (worse than before on the SCT):** a screw turned slowly and evenly (3° over 40 s, 5° over 60 s) moves the SCT's field at most 0.5–0.8″/s, below the cap and close to a mount's drift. The rule takes it for drift and does not restart (the old rule did, rendered: 0 instead of 1–2 restarts); the window keeps up to 52 stale frames and the coma it reports is off by up to 1.3 tolerances until they are gone (about 70 s). A smaller acceleration limit or a pause of the drift learning after a touch did not help without losing the drift tracking. So: turn the screws briskly, or click "Turned" after a slow turn.
- **"Turned"** forgets the references and learns the drift anew from the next frames, with the drift learnt so far as the start value; the smear baseline stays (SCT; the Newton aid clears it). Until three new samples are in, a shift that fits no drift at all counts as steady too, so a wrong drift (a slow turn taken for drift, a periodic error that went on) does not block the learning (the Newton aid's rule since 2026-11-30; v0.1.0 kept the drift with its acceleration limit). Synthetic (10 seeds), frames dropped in the 60 s after the press at 3.5 / 5 / 8 s per frame: with a real drift of 0.5–0.75″/s, also after a small quick turn, 0–1.2 % (forgetting the drift: 11–30 / 22–43 / 49–63 %); after a slow turn alone that was learnt as drift 0 % (v0.1.0: up to 2.4 / 24 / 34 %); a periodic error of ±20″/288 s at 8 s 15–23 % (v0.1.0: 25–63 %, forgetting: 26 %), with a 1° turn 0–29 % (v0.1.0: 29–75 %, forgetting: 15–48 %); a drift with a slow turn before the press 1–12 / 8–24 / 0–37 % (v0.1.0: 1–2 / 2–24 / 0–26 %, forgetting: 12–26 / 23–41 / 56–71 %). Without a press nothing changes. Rendered (4 scenarios with a press, both workflows, 3 seeds, 3.5 and 8 s, 2264 frames): the C# core and the JS port decided the same on every frame. On the SCT the button is mostly needed after small turns and tilter turns, while the mount goes on drifting.
- **Frame interval** (synthetic, automatic workflow): at 3.5 s per frame the rule in seconds decides every frame as the earlier rule per frame did. At 5 s a drift up to 0.75″/s drops at most 4 % of the frames (old rule: 100 %), at 8 s 0.5–0.75″/s drops 7 % (old rule and the rule per frame: 100 %); 1″/s is above the cap. A periodic error is followed worse at long intervals: ±20″/288 s drops 4 % at 5 s and 29 % at 8 s. Slow turns are seen again at 8 s (5/5 in the automatic workflow), because the field then moves further per frame than a drift may.

### Automatic workflow: phase 1 always ends, phase 2 rests (after the Newton aid)

Up to v0.1.1 the focuser never came to rest: in phase 2 it changed sides on every calm frame, and phase 1 had no limit when the frames gave no measurement (no donuts, wind, or a window of fewer than 8 frames). On an SCT every move of a moving-mirror focuser can also shift the primary.

- **Rule:** phase 1 ends after 48 frames at the latest, with what was measured or with a reason (too few donuts / restless field), and then the plugin stops and returns to focus. In phase 2 both sides are completed (10 frames each in the window of 20), then the focuser rests on the home side; the window keeps the other side, which is measured anew every 30 frames in one go. Any disturbance and "Turned" end the rest.
- **Mirror shift at rest:** the sides are then of different age. The coma of the two sides is not compared anew, and the field shift between them is taken only right after a change of sides; otherwise the drift of the mount (50″ in 30 frames at 0.5″/s) would look like a mirror shift.
- **Rendered** (`experiments/workflow_rest.mjs`, C8 and EdgeHD 8, 3 seeds each, 120 frames after phase 1, v0.1.1 → new): 90–96 → 11–13 changes of side per 100 frames; mean coma error (nothing turned, or 0.5°) 0.07–0.08 → 0.08–0.09 tol, tilt error 0.07–0.21 → 0.07–0.22 tol. After a 3° turn in 12 frames, too gentle for the shake protection, the coma stays off by more than 0.5 tol for 15–18 → 14–22 frames. The rule for old references (below) changes none of this; 0.7–2.7 % of the frames are dropped (forgetting the old references: 0.7–2.7 %, up to 0.4 points fewer in single scenarios).
- **Old references after a rest** (the Newton aid's rule): when a side was not taken for more than 6 frames (at rest up to 30 frames, the home side after a renewal 10), its references are compared along the way the field has gone meanwhile, measured from frame to frame, not along the present velocity times the time passed. The allowance of 0.5″ then counts only the steps that were not measured (changes of side, disturbed frames), and no velocity is learnt from such comparisons. An intermediate version forgot the old references instead; then a turn at a change of sides went unnoticed (a 10″ field jump missed in 7–18 of 100 runs). A shorter limit than 6 frames changed nothing.
- **Synthetic** (`experiments/workflow_drift.mjs`, 100 runs of 250 frames each, the first 31 not counted, 3.5 / 5 / 8 s per frame, v0.1.1 → new):
  - Drift up to 0.75″/s: at most 0.2 % dropped, at most 0.04 false restarts of the window per run.
  - A primary that comes back with a scatter of 1 / 2″ rms after every refocus: 6–7 / 16–17 % → 0.7–0.8 / 3 % dropped, false restarts 0.02–0.05 / 1.4 → 0–0.01 / 0.13–0.21.
  - A strong periodic error (±20″/288 s): 0–0.01 false restarts at 3.5 and 5 s per frame. At 8 s per frame with 6.5 s exposures 0.65 → 1.8: the trail then smears many frames in a row, and afterwards the reference of the same side is 10–15 frames old (the limit at long frame intervals). With 3 s exposures 0.07 → 0.13.
  - A turn with a 10″ field jump at a random moment: missed in 0 → 1–5 of 100 runs without periodic error and primary scatter. If it falls into the renewal of the other side, the reference of the home side is 6 frames old and may be off by 3″ more; v0.1.1 compared with a frame 2 frames old at every change of sides. With primary scatter 3–12 → 4–9, at ±20″/288 s and 8 s 16 → 13. A field jump of 8″, close to the jump threshold of 6″: 15–33 → 11–24 of 100 missed.
- The C# workflow and the JS port took the same decisions on 19 200 random frames, the shake protection on 7500 synthetic frames in the focus sequence of the workflow (rest, renewals, drift, periodic error, primary scatter, turns, "Turned"). In N.I.N.A. 3.2 (simulated camera and focuser) the plugin stopped after 48 empty frames with the focuser back in focus, and on good frames it rested for 32 frames, renewed the other side in 10 and rested again.

## Reproducing

| Script | Content |
|---|---|
| `experiments/sensitivity.mjs` | designs, tolerances, sensitivities, screws, sphere check, mirror shift, residuals after zeroing the coma, separability (sections 1–3) |
| `experiments/compromise.mjs` | random factory errors: coma to zero vs field compromise vs tilter; centring error of the classic method (sections 3, 5) |
| `experiments/budget_mc.mjs`, `budget_summary.mjs` | image Monte Carlo: focus sides, mirror lock / primary focus with mirror shift, seeing, sensors, single donut (section 4) |
| `experiments/refit.mjs` | offline refits of the dumped donut samples: field models, one side from both-side windows, calibration (section 4) |
| `experiments/figures.mjs` | `docs/images/donuts.png` |
| `experiments/plugin_mc.mjs`, `plugin_summary.mjs` | the plugin's C# measurement core in the loop (section 8); needs `dotnet build -c Release nina/tools/CollimationSCT.SimRunner` |
| `experiments/screw_shift.mjs` | field shift and coma per degree of a secondary screw, every preset (section 8) |
| `experiments/drift_stability.mjs` | shake protection with drift tracking on synthetic star positions: drift, periodic error, touches, slow turns, primary focusing, mirror flop (section 8) |
| `experiments/workflow_rest.mjs`, `workflow_drift.mjs` | automatic workflow after phase 1, rendered and synthetic: changes of side, accuracy, restarts and missed turns with the focuser at rest (section 8) |
| `experiments/stability_stress.mjs`, `stability_stress_summary.mjs` | shake protection on rendered frames with rough handling, JS against the C# core (section 8) |

The scripts write to `results/` (not under version control). The batches of section 4 are `experiments/batch/jobs.txt` (seeds 1, 2, 5, 6) and `jobs_near.txt` (seeds 3, 4, 7, 8), three trials per job; `experiments/batch/run_job.sh` shows how to run them (≈ 90 min on 5 cores). The runs are deterministic: a rerun of seed 1 after the changes for the plugin reproduced every number bit for bit. Then: `node experiments/budget_summary.mjs results/mc/*.jsonl budget=60`, `node experiments/refit.mjs results/dump/*.jsonl budget=60`. The batch of section 8 is `experiments/batch/plugin_jobs.txt` (seeds 1, 2, four trials per job, `run_plugin_job.sh`, ≈ 55 min on 5 cores), then `node experiments/plugin_summary.mjs results/plugin/*.jsonl`.
