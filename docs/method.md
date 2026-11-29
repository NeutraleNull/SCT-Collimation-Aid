# Collimating a Schmidt–Cassegrain from defocused stars: feasibility study

Can a Schmidt–Cassegrain telescope (SCT) be collimated from defocused stars across the whole field, as the Newton and RC collimation aids do, and is that better than the usual method of centring one donut? This study answers that question in simulation only: an exact ray tracer (`core/optics.js`), the donut analysis and field fits of the RC project (`core/analysis.js`, `core/fieldfit.js`) and its seeing simulator (`core/render.js`, `core/turbulence.js`). Every number below comes from the ray tracer or from simulated images; nothing has been tested on a real telescope.

## Summary

- **Answer: yes.** An SCT can be collimated from defocused stars across the whole field with the donut analysis of the RC project. It is a simpler problem than an RC:
  - The secondary is the only control, and it is practically a pure **coma** knob: one tolerance of coma comes with at most 0.15 tolerances of field-linear astigmatism and 0.10 of focal-plane tilt.
  - The secondary holder sits at the aperture stop, so the hole in the donut barely moves with the field position (shadow parallax 0.001–0.03 against 0.23 in the RC). The hole offset is almost pure coma, and **one focus side is enough for the coma**.
- **What is measured, how accurately** (8″, APS-C, 2″ seeing, 60 s, both focus sides, near collimation; tolerances for 2″ seeing):
  - coma at the sensor centre: 0.10–0.15 tol (0.6–0.9 µm of hole offset); from one side 0.09–0.14 tol. On a classic SCT this is the **coma-free point**, measured to 0.12 mm (tolerance 0.73 mm).
  - field-linear astigmatism β (factory errors): 0.03–0.06 tol; focal-plane tilt T: 0.03–0.09 tol. Both need both focus sides on a classic SCT; one side gives T to 0.5 tol there and to 0.2 tol on the EdgeHD type.
  - the image shift between frames, which shows a mirror shift.
- **What the secondary can and cannot fix.** Zeroing the coma at the sensor centre is the right target; a field-wide compromise gains nothing (≤ 0.01 tol). What is left after that is not the secondary's: the **focal-plane tilt** (median 0.4–0.85 tol from camera tilt and factory errors; on 31–43 % of the 8″ aplanatic and EdgeHD-type telescopes T or β ends above its tolerance) and a little **factory astigmatism** (0.1–0.5 tol). A tilter fixes the tilt in every case.
- **Can the secondary be told apart from factory errors and camera tilt?** Not from the field alone: six numbers (coma, β, T) against 8–10 unknown error sources. It is not needed: the secondary is set from the coma, and what is left is reported as tilt (for the tilter) and factory astigmatism.
- **Very sensitive screws:** one coma tolerance is about 2° (1.7–3°) of screw turn; 1/8 turn throws the star 6–10′ (4–6 mm) across the field.
- **Focusing with the primary** is fine as such. A **mirror shift** is a real change of collimation: one tolerance of coma per 60–80″ of image shift. Lock the mirror and use an external focuser, or measure on one side and approach the measuring position and the final focus from the same direction.
- **Better than centring one donut?** On a classic SCT clearly: its field coma (8 µm of hole offset per mm) means the centred star must sit within 0.2 mm of the sensor centre and be re-centred after every turn; a star 0.5 mm off already leaves 0.5–0.7 tol. On the aplanatic and EdgeHD types a single centred donut measured in software is about as accurate for the coma (0.14 against 0.10 tol); the field measurement adds the tilt, the factory astigmatism and the mirror shift, which the centred donut cannot see.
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


- **Classic SCT:** the coma grows linearly over the field (k = hole offset per mm of field position). It is large: 13″ tangential coma in the APS-C corner of an 8″ f/10, about four times the coma of a classical Cassegrain of the same focal ratio. The reason is the spherical f/2 primary far from the aperture stop: its huge spherical aberration (≈ 50 µm of wavefront) turns into coma through the stop shift, and the plate at the stop corrects only the spherical aberration. The field is also strongly curved (0.48 mm corner defocus, ≈ 7 times the depth of focus).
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

Three screws on a circle of 13 mm (8″) / 16 mm (11″) radius, 8-32 thread (0.794 mm pitch); 1 mrad of tilt = 5.9° / 7.3° of screw turn. One screw turned by 1/8 turn (45°):

| | coma [tol] | β [tol] | T [tol] | image shift | 1 coma tolerance = |
|---|---|---|---|---|---|
| 8″ classic | 22.1 | 1.07 | 2.15 | 7.7′ | 2.0° |
| 8″ aplanatic | 15.2 | 2.20 | 0.11 | 7.7′ | 3.0° |
| 8″ EdgeHD type | 27.1 | 2.75 | 0.43 | 9.6′ | 1.7° |
| 11″ classic | 17.3 | 0.61 | 1.26 | 6.0′ | 2.6° |
| 11″ EdgeHD type | 20.2 | 1.50 | 0.22 | 7.2′ | 2.2° |

An SCT secondary is very sensitive: one tolerance is about 2° of screw turn, and every 1/8 turn throws the star 6–10′ across the field, which is why the classic procedure has to re-centre the star after each turn. The degrees scale with radius / pitch of the real screws.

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

As in the RC study: random star field (≈ 90 stars, 6.5–11.5 mag) plus one 8 mag star placed up to 0.5 mm from the sensor centre (the star of the classic method), von Kármán phase screens (2″ seeing, ground layer 3 m/s and a high layer), 2 s exposures, 1.5 s per frame for download and focuser, APS-C at bin 2 (7.5 µm, 0.76″/px), ±3 mm defocus (donut radius 20 px, hole 7 px), 40–55 usable donuts per frame. Each telescope gets random factory errors, camera tilt and a detuned secondary as in the compromise study (start coma typically 6 tolerances, up to 11). Six trials per condition (two seeds × three). Errors are median / 90th percentile against the traced truth.

The donut analysis of the RC project is used unchanged. Three things in the field fits are new for the SCT:

1. **Hole offset with quadratic field terms.** The large field coma of a classic SCT is read a little short at the field edge, and misalignment adds field-quadratic coma; with a linear model both leak into c₀. Quadratic terms halve the coma error of the classic types (refit of the same images, 60 s: 8″ 0.41 → 0.19 tol, 11″ 0.59 → 0.34 tol) and do not change the aplanatic ones (`experiments/refit.mjs`).
2. **Donut size with σ-odd terms.** The donut radius is the distance from focus times a scale that varies over the field (cone angle, and the coma itself, see below). That part flips sign with the focus side. Without fitting it, T was biased whenever the two sides covered the field differently: one example gave 2.6 mrad against a true 8.2 mrad, with the terms 9.2 mrad.
3. **One focus side:** G is fixed to the traced value (it is nearly zero) and the constant part of the hole offset is taken as the coma. No shadow calibration is needed.

**Scale of the coma.** The image analysis reads a large coma slightly short: measured / true 0.97 (8″ classic and EdgeHD type), 0.99 (aplanatic), 0.93 and 0.91 (11″ classic and EdgeHD type), the shortfall growing to about 10 % at 10 tolerances of coma (the bright side of a comatic ring moves the 50 % edge). A correction then leaves a few per cent of the start coma; the second round removes it. The RC plugin has the same kind of factor (`COMA_CAL` 0.965); an SCT plugin would calibrate it per type.

### Accuracy, both focus sides, mirror locked (60 s, APS-C, 2″)

| | coma [tol] | coma [µm] | β [tol] | T [tol] | after one correction: coma / β / T [tol] |
|---|---|---|---|---|---|
| 8″ classic | 0.19 / 0.29 | 1.1 / 1.7 | 0.05 / 0.11 | 0.17 / 0.28 | 0.21 / 0.24 / 0.61 |
| 11″ classic | 0.34 / 0.42 | 2.7 / 3.4 | 0.06 / 0.10 | 0.08 / 0.11 | 0.36 / 0.12 / 0.39 |
| 8″ aplanatic | 0.12 / 0.12 | 0.7 / 0.7 | 0.04 / 0.04 | 0.06 / 0.10 | 0.12 / 0.58 / 0.81 |
| 8″ EdgeHD type | 0.14 / 0.35 | 0.8 / 2.1 | 0.18 / 0.29 | 0.30 / 0.36 | 0.14 / 0.60 / 0.78 |
| 11″ EdgeHD type | 0.29 / 1.31 | 2.4 / 10.5 | 0.04 / 0.08 | 0.08 / 0.08 | 0.41 / 0.37 / 0.59 |

"After one correction" turns the secondary as advised (coma to zero) and traces the result; β and T are what the secondary leaves (section 3). The large 90th percentiles of the 11″ EdgeHD type come from the trials that started at 9–10 tolerances of coma (the scale effect above). The coma error hardly falls between 30, 60 and 120 s (8″ classic 0.14 / 0.19 / 0.17 tol, 8″ EdgeHD type 0.13 / 0.14 / 0.12 tol): with a strongly detuned start the scale effect, not the seeing, dominates. Near collimation the noise is what remains:

| near collimation (start ≤ 2 tol of coma), 60 s | coma [tol] | coma [µm] | coma-free point [mm] | β [tol] | T [tol] |
|---|---|---|---|---|---|
| 8″ classic, both sides | 0.15 / 0.16 | 0.86 / 0.96 | 0.12 / 0.14 (tol. 0.73) | 0.06 / 0.11 | 0.09 / 0.17 |
| 8″ classic, both sides, primary focus, 20″ shift | 0.16 / 0.18 | 0.92 / 1.05 | 0.11 / 0.14 | 0.09 / 0.12 | 0.10 / 0.21 |
| 8″ classic, extrafocal only | 0.14 / 0.24 | 0.83 / 1.41 | 0.07 / 0.19 | 0.27 / 0.39 | 0.53 / 1.03 |
| 8″ aplanatic, both sides | 0.11 / 0.12 | 0.62 / 0.70 | – | 0.03 / 0.03 | 0.03 / 0.08 |
| 8″ EdgeHD type, both sides | 0.10 / 0.16 | 0.60 / 0.93 | – | 0.04 / 0.06 | 0.08 / 0.12 |
| 8″ EdgeHD type, extrafocal only | 0.09 / 0.21 | 0.55 / 1.23 | – | 0.22 / 0.32 | 0.18 / 0.24 |

(30 s: 0.14–0.20 tol median for the coma.) Close to collimation every type measures the coma to 0.1–0.15 tolerances (0.6–0.9 µm of hole offset) in a minute, β and T to 0.03–0.1 tol with both sides. The one-side T of the classic type is much better here (0.5 tol) than with a detuned start (2.5 tol), as expected from its cause, the coma itself.

### One focus side or both

| 60 s, mirror locked | coma [tol] | β [tol] | T [tol] |
|---|---|---|---|
| 8″ classic, both sides | 0.19 / 0.29 | 0.05 / 0.11 | 0.17 / 0.28 |
| 8″ classic, extrafocal only | 0.11 / 0.24 | 0.80 / 0.83 | 2.55 / 3.55 |
| 8″ classic, intrafocal only | 0.20 / 0.44 | 0.61 / 0.85 | 2.81 / 4.02 |
| 8″ aplanatic, extrafocal only | 0.11 / 0.12 | 0.04 / 0.05 | 0.06 / 0.09 |
| 8″ EdgeHD type, extrafocal only | 0.23 / 0.34 | 0.18 / 0.38 | 0.28 / 0.44 |

- **Coma: one side is enough** on every type, because the holder sits at the aperture stop (G ≈ 0). The RC needed the shadow calibration for that; here a calibration from a both-side window (refit: one side of the second half of a window, corrected by the offset one side − both sides of the first half) did not improve anything (0.2–0.4 tol either way).
- **T and β need both sides on a classic SCT.** A comatic donut looks larger by about C_s²/4R; the cross term between the constant coma and the field coma (2 c₀·k q) grows linearly over the field and flips sign with the focus side, so on one side it looks like a focal-plane tilt of several tolerances. On the aplanatic and EdgeHD types (no field coma) one side gives T to 0.06–0.3 tol. β from one side has α and the vignetting fixed to the model and is biased on the classic type.
- For a plugin: measure coma, β and T on both sides once (phase 1), then follow the coma on one side while turning (phase 2). The secondary hardly changes T (≤ 0.1 tol per coma tol), so T from phase 1 stays valid.

### Focusing with the primary, mirror shift

| 60 s, 8″ classic, both sides | coma [tol] | T [tol] | coma difference between the two focus sides [tol] |
|---|---|---|---|
| mirror locked, camera moved | 0.19 / 0.29 | 0.17 / 0.28 | 0 |
| focused with the primary, no shift | 0.20 / 0.26 | 0.18 / 0.27 | 0 |
| focused with the primary, 20″ shift between the sides | 0.20 / 0.28 | 0.20 / 0.28 | 0.33 |
| focused with the primary, 60″ shift between the sides | 0.18 / 0.27 | 0.32 / 0.42 | 0.88 |
| 8″ EdgeHD type, primary, 20″ shift | 0.14 / 0.42 | 0.23 / 0.38 | 0.33 |
| 8″ classic, primary, one side only | 0.15 / 0.22 | 2.54 / 3.60 | – |

- Moving the primary by ±0.12 mm for ±3 mm of defocus (25 × magnification) changes nothing by itself.
- **A mirror shift is a real change of the collimation**, not a measurement error: 1 coma tolerance per 68″ of image shift on the 8″ classic (58″ EdgeHD type, 83″ aplanatic, 70″ / 62″ on the 11″), because the shift is a sideways move of the primary's centre of curvature. A both-side measurement then reports the mean of two states that differ by 0.33 tol (20″) or 0.88 tol (60″); which of them the telescope has when it is focused for imaging depends on how the primary was moved last.
- So with primary focusing: lock the mirror and use an external focuser; or measure on one side only and always approach both the measuring position and the final focus from the same direction (N.I.N.A.'s backlash compensation "overshoot" does this). The image shift between frames is visible in the star positions; a plugin can show it and warn above ≈ 20″.

### Other conditions (both sides, mirror locked, 60 s)

| | coma [tol] | β [tol] | T [tol] |
|---|---|---|---|
| 8″ classic, 3.5″ seeing, wind 5 m/s | 0.30 / 0.50 | 0.07 / 0.10 | 0.16 / 0.28 |
| 8″ EdgeHD type, 3.5″ seeing, wind 5 m/s | 0.50 / 1.19 | 0.11 / 0.23 | 0.25 / 0.33 |
| 8″ classic, ±4 mm (radius 28 px) | 0.09 / 0.11 | 0.03 / 0.14 | 0.12 / 0.18 |
| 8″ EdgeHD type, full frame, bin 3, ±4.5 mm (tol. β 152 × 10⁻⁶, T 3.03 mrad) | 0.17 / 0.40 | 0.46 / 0.70 | 0.76 / 1.13 |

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

The star has to sit within 0.2 mm (25 pixels at 7.5 µm) of the sensor centre, and every 1/8 turn of a screw throws it 4–6 mm away again. The field measurement fits k and gives the coma at the centre whatever star is where. Image Monte Carlo, 8″ classic, 60 s: one donut (star ≤ 0.5 mm off) 0.43 / 0.91 tol, the whole field 0.19 / 0.29 tol; star ≤ 2 mm off: 1.72 / 2.23 tol against 0.20 / 0.26 tol. Removing k q from the single donut with the model value helps (0.17 / 0.80 and 0.23 / 0.29 tol), but needs the position of the star and the field coma, i.e. the field model.

**2. How accurate is one donut, measured in software?** On the aplanatic and EdgeHD types about as accurate as the whole field: 60 s, both sides, 0.15 / 0.17 tol against 0.12 / 0.12 tol (aplanatic), 0.20 / 0.58 against 0.14 / 0.35 tol (EdgeHD type). Near collimation (start ≤ 2 tol): 0.15 / 0.19 against 0.11 / 0.12 tol (aplanatic), 0.14 / 0.27 against 0.10 / 0.16 tol (EdgeHD type); on the 8″ classic the single donut stays at 0.57 / 0.82 tol because of k q, 0.13 / 0.18 tol once k q is removed with the model. As in the RC study, the ground-layer seeing moves the holes of all donuts of a frame together, so more donuts help less than more frames.

**3. By eye.** One coma tolerance is a shadow offset of 3.9 % of the donut radius at ±3 mm and 12 % at ±1 mm on the 8″ (5.4 % / 16 % on the 11″). That is why the classic procedure ends close to focus or in focus, where it needs good seeing. The eye was not simulated.

**4. What the centred donut cannot see:** the focal-plane tilt (camera tilt and factory errors; the largest error left on the aplanatic and EdgeHD types after collimation, section 3), the factory astigmatism β, and a mirror shift between measuring and imaging. The field measurement reports all three from the same frames.

**Verdict.** On a classic SCT the field measurement is clearly better than centring one donut unless the star is placed and re-centred to about 0.2 mm in software. On the aplanatic and EdgeHD types it is no better for the coma itself, but it is better as a whole: it measures what the centred donut cannot see, and it does not need a centred star.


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
| screws | 1 tolerance = several degrees at the primary | 1 tolerance ≈ 2° of a secondary screw, 1/8 turn moves the image by 6–10′: advice in degrees, field jumps after every turn |
| focusing | focuser | often the primary: mirror shift. Recommend the mirror lock and an external focuser, or one focus side with N.I.N.A.'s backlash overshoot (always the same approach direction); show the image shift between frames as a warning (1 tolerance of coma per ≈ 60–80″) |
| telescope data | D, F, f₁, b, screw circle | type (classic / aplanatic / Edge), D, F, b, screw circle and pitch; reducers change k and the curvature, which the field fit measures |
| extra diagnostics | astigmatism nodes, pinched mirror | factory astigmatism β (corrector decentre, lens group), pinched corrector/mirror γ, mirror shift |


## 7. Limits

1. **No real data.** The next step would be intra/extra series (FITS) of a real C8/EdgeHD before and after a deliberate 1/16 turn of one secondary screw.
2. **Designs are reconstructions.** SCT prescriptions are not published. The classic and aplanatic layouts follow from the published F, f/2 primary and back focus; the EdgeHD lens group is a two-lens design of this study that reaches the same kind of flat, coma-free field. Real field coma, curvature and lens-group sensitivities will differ in detail. The method does not depend on them: k, α and the curvature are fitted from the field.
3. **Factory errors** were drawn uniformly within ±0.3 mm (plate and secondary decentre), ±1 mrad (primary tilt, lens group tilt), ±0.1 mm (lens group decentre) and ±1.5 mrad (camera tilt). Measured values for production tubes were not available.
4. **Screw geometry** (circle radius 13/16 mm, pitch 0.794 mm) is assumed; the degrees scale with radius/pitch. The pivot of the secondary does not matter for a spherical secondary.
5. **Mirror flop** with pointing (the primary moving when the tube changes altitude) is not modelled: collimate near the altitude you image at, with the mirror locked if possible.
6. **Reducers** (f/6.3, 0.7× EdgeHD) are not modelled. They change the field coma and curvature and need their own model data.
7. **Tube currents** were not simulated here (the RC study found them harmless with both focus sides).


## 8. The plugin

The N.I.N.A. plugin built on this study is described in [nina/README.md](../nina/README.md). It follows section 6. For the plugin, `core/optics.js` gained presets for further tubes (`PRESETS`: C6, C9.25, C14, EdgeHD 9.25″ and 14″, ACF 10″, 12″, 14″), built like the study's tubes from the published aperture, focal length and obstruction with scaled mechanics. The C# port of the ray tracer, the field fits and the solver is checked against the JS code with `experiments/export_optics_fixtures.mjs` and `experiments/export_fixtures.mjs`. The coma error floor of the plugin (0.4 µm per component plus 4 % of the coma) comes from the image Monte Carlo of section 4.

## Reproducing

| Script | Content |
|---|---|
| `experiments/sensitivity.mjs` | designs, tolerances, sensitivities, screws, sphere check, mirror shift, residuals after zeroing the coma, separability (sections 1–3) |
| `experiments/compromise.mjs` | random factory errors: coma to zero vs field compromise vs tilter; centring error of the classic method (sections 3, 5) |
| `experiments/budget_mc.mjs`, `budget_summary.mjs` | image Monte Carlo: focus sides, mirror lock / primary focus with mirror shift, seeing, sensors, single donut (section 4) |
| `experiments/refit.mjs` | offline refits of the dumped donut samples: field models, one side from both-side windows, calibration (section 4) |
| `experiments/figures.mjs` | `docs/images/donuts.png` |

The scripts write to `results/` (not under version control). The batches of section 4 are `experiments/batch/jobs.txt` (seeds 1, 2) and `jobs_near.txt` (seeds 3, 4), three trials per job; `experiments/batch/run_job.sh` shows how to run them (≈ 45 min on 6 cores). Then: `node experiments/budget_summary.mjs results/mc/*.jsonl budget=60`, `node experiments/refit.mjs results/dump/*.jsonl budget=60`.
