# N.I.N.A. plugin “SCT-Kollimation”

**English** · [Deutsch](README.de.md)

Collimates a Schmidt–Cassegrain (classic SCT, Meade ACF, Celestron EdgeHD) from defocused stars across the whole field in the live image of the astro camera. It shows the turns of the three secondary screws in degrees, live while you turn, and of a camera tilter if one is fitted. For **N.I.N.A. 3.2** (stable, .NET 8). It has its own identity (GUID, plugin folder `SCT-Kollimation`, HTTP port 1892) and runs next to the Newton and RC plugins.

> **Status: test version.** The measurement core is tested against the JavaScript reference of the feasibility study ([docs/method.md](../docs/method.md)) and was run in a loop against the simulator: two rounds of advice and turning brought 102 of 104 simulated telescopes of 13 types below half a tolerance of coma (section 8 there). The plugin has run in N.I.N.A. 3.2 on Windows with simulators (camera in directory mode with simulated SCT frames, ASCOM focuser). It has not yet run on a real telescope.

<p align="center">
  <img src="../docs/images/nina-panel-adjust.png" width="640" alt="The SCT Collimation panel in N.I.N.A. while adjusting: amber banner, star field with coma arrow and coma-free point, the verdicts for coma and tilt, and the turns of the three secondary screws">
</p>

## Why the whole field

An SCT has one collimation control, the secondary. Its tilt is practically a pure coma knob: per tolerance of coma it moves the astigmatism by at most 0.15 and the focal-plane tilt by at most 0.1 tolerances. So the goal is simply **zero coma at the sensor centre**; a compromise over the field gains nothing (study, section 3).

The classic method centres one star and makes its donut concentric. On a **classic SCT** the coma grows by 8 µm of hole offset per mm across the field: the star would have to sit within **0.2 mm** of the sensor centre, and be re-centred after every turn. The plugin fits all donuts of the field at once and measures the coma at the centre (and the coma-free point) to about 0.1 tolerances. On an **EdgeHD or ACF** the field is coma-free by design; there a single donut measured in software is about as good for the coma. The field adds the focal-plane tilt, the factory astigmatism and the mirror-shift check.

## Installation

**With automatic updates** (once there is a release): in N.I.N.A. under **Options → General → Plugin Repositories → +** add `https://neutralenull.github.io/SCT-Collimation-Aid/nina`, then **Plugins → Available → SCT-Kollimation → Install** and restart N.I.N.A.

**By hand:**
1. Download `SCTKollimation-X.Y.Z.zip` from the [Releases](https://github.com/NeutraleNull/SCT-Collimation-Aid/releases), or the CI artifact “SCT-Kollimation-ci-…” of a build in the [Actions](https://github.com/NeutraleNull/SCT-Collimation-Aid/actions) tab, or build the plugin yourself (see Development).
2. Copy its contents (`CollimationSCT.dll`, `CollimationSCT.Core.dll` and the `.pdb` files) to `%LOCALAPPDATA%\NINA\Plugins\3.0.0\SCT-Kollimation\`.
3. Restart N.I.N.A. In the Imaging tab, the icon to the left of “Info” shows the dock panel **SCT Collimation**.

Test guide: [TESTING.md](TESTING.md).

## Setup (Plugins → SCT-Kollimation)

<img src="../docs/images/nina-options.png" width="640" alt="The plugin's options page: telescope choice with the model it stands for, optics values with their source, the secondary screws with direction and turn mode, tilter, measurement">

- **Telescope:** Celestron C6, C8, C9.25, C11, C14; EdgeHD 8″, 9.25″, 11″, 14″; Meade ACF 8″, 10″, 12″, 14″. Or a classic / aplanatic SCT built from N.I.N.A.'s aperture and focal length. “Automatic” takes the classic SCT with N.I.N.A.'s aperture. The type sets the field coma, the field curvature and the sensitivity of the secondary. The designs are reconstructions from the nominal data (aperture, focal length f/10 or f/11, obstruction; primary f/2, the 9.25″ f/2.5). Celestron's EdgeHD white paper gives native focal lengths a few per cent longer or shorter (EdgeHD 8: 2125 mm, f/10.5); that changes the tolerances and the turns by as much. A wrong type is reported by the assistant (“field coma does not match”).
- **Optics from N.I.N.A.:** focal length and f-ratio from the profile, pixel size from the camera driver; each can be overridden (0 = N.I.N.A.). With a **reducer** (e.g. f/6.3), set its factor (0.63). The plugin then maps the sensor into the telescope's own focal plane (approximation: pure scale). The field coma the reducer changes is measured, not modelled.
- **Secondary screws, as they appear in the image:** the angle of screw 1 (0° = top, clockwise), whether 2 and 3 follow clockwise, radius (0 = that of the telescope), thread pitch (0 = that of the telescope: 0.5 mm for the M3 screws of current Celestron tubes, 0.794 mm for 32 threads per inch, assumed for Meade; other screws: enter their pitch). The positions are positions in the image: after rotating the camera, do the hand test again.
  - **Tightening pulls towards the sky:** standard on Celestron, Meade and Bob's Knobs; untick for push screws.
  - **Tighten only:** two screws turn, the third stays; the secondary is never loosened. The focus moves a little.
  - **Hand test:** defocus well inwards (intrafocal, 6 mm or more, 9 mm on 11–14″ tubes: on a strongly miscollimated tube a small donut is distorted by the coma, at ±3 mm the angle can be 10–25° off), hold a hand in front of the aperture at screw 1: the shadow appears in the donuts in the direction of screw 1. Note the angle, repeat for screw 2 to see the order.
- **Camera tilter** (optional): its screws like the secondary's. Without one, the focal-plane tilt is only shown.
- **Focuser:** “increasing steps = move out”. A reversed focuser is noticed from the first both-side measurement (field curvature and holder shadow show the side) and corrected, with a note; in the simulation every time (C8, C11, ACF 8, EdgeHD 8). With a reducer factor the curvature is not used and only the weaker holder shadow remains (not tested).
- **Binning** 1×1 to 4×4 (default 2×2), **seeing** for the assistant, **design seeing** for the tolerances (default 2″), **HTTP interface** on/off and port (default **1892**).
- **Language:** follows N.I.N.A.'s language (German or English).

## Usage

1. Slew to a rich star field with stars out to the corners, focus, press **Start**. If the mount is not tracking, the plugin asks to switch tracking on. Every start begins with an empty measurement window.
2. **Automatic workflow** (needs a focuser): the focuser probes the donut size. **Phase 1** then alternates between ±defocus (default ±4 mm: on the 8″ tubes the coma error is less than half of that at ±3 mm; the assistant corrects it, on the 11–14″ tubes to 5–8 mm) until coma and tilt are known to a quarter of their tolerance, at most 12 frames per side. If 48 frames give no measurement from both sides (too few donuts, the star field does not stand still), the plugin stops, returns the focuser to focus and says why. **Phase 2** keeps the focuser on one side while you turn the secondary. One side gives the coma directly, because the holder sits at the aperture stop and its shadow hardly moves. Once the telescope is calm for 3 frames, the other side is measured again for the tilt. When both sides are complete the focuser rests; as long as nobody touches the telescope the other side is only measured anew every 30 frames. “Measure again” restarts phase 1.
3. **Manual with a focuser:** you move between the sides with “Other focus side”. **Without a focuser** (focus knob): defocus to either side; the plugin measures the coma only, which is all the secondary needs.
4. Turn the screws as listed: **↻ tighten / ↺ loosen**. One tolerance of coma is about **3° of a screw** (2.6–4.1° depending on the telescope), so the turns are small. Never loosen all three screws at once. The **shake protection** discards frames while the telescope swings and restarts the window after a field jump. A turn of more than about 1–1.5° moves the star field enough for that (a secondary screw shifts it by 4–10″ per degree); after a smaller turn or a tilter turn, click **Turned**. A field that wanders slowly (unguided mount, polar alignment error, periodic error) is followed up to about 0.75″ per second, at 3.5 s as at 8 s per frame; only sudden jumps count as a turn. A fast periodic error (period below about 5 min) is followed less well at long frame intervals. Limit: a screw turned very slowly without shaking the tube (a few degrees over a minute) looks like drift: turn briskly, or click **Turned** afterwards. **Turned** keeps the drift learnt so far as a starting point and learns it anew from the next frames, so a slow turn taken for drift is forgotten.

**Mirror shift:** if the telescope focuses by moving its primary, the mirror may tilt between the focus sides. One coma tolerance corresponds to about 60–80″ of image shift (study). The plugin compares the coma of the two sides and the image shift between them, and warns when they differ by more than 0.75 tolerances. Remedies: lock the mirror and use an external focuser, or always approach focus from the same direction (focuser overshoot).

**The panel:** step bar and banner (amber: your turn, grey: hands off, green: done), the preview (donut fits, coma arrow, coma-free point with its tolerance circle on a classic SCT, tilt arrow), the verdicts (coma in arcsec of flare length, tilt in mrad, each with ✓ or the multiple of the tolerance), the secondary (and tilter) with plate and screw list, and the tips that need action. “Details” holds:
- coma, coma-free point and tilt, with their tolerances;
- the coma difference between the focus sides;
- constant astigmatism (pinched optics) and astigmatism towards the edge (factory alignment);
- field coma measured against the model, and field curvature;
- measurement mode, optics and all tips.

## HTTP interface (tablet, browser)

Own server on port **1892** (CORS, no dependencies, can be switched off).

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/sct-collimation/info` | Name, plugin and API version (`apiVersion` 1) |
| GET | `/api/sct-collimation/status?lang=de\|en` | last result (JSON) |
| GET | `/api/sct-collimation/events?lang=de\|en` | Server-Sent Events, a `result` per frame |
| GET | `/api/sct-collimation/preview.png` | preview with donut fits |
| GET / POST | `/api/sct-collimation/settings` | `defocusMM`, `exposureSeconds`, `workflow` (0 automatic, 1 manual), `binning`, `manualDefocusMM`, `focalLengthOverride`, `fRatioOverride`, `pixelSizeOverride` (0 = N.I.N.A.), `reducerFactor` |
| POST | `/api/sct-collimation/start`, `stop`, `reset`, `flip`, `remeasure` | control |
| POST | `/api/sct-collimation/tip/{index}` | apply the assistant's suggestion |

Important fields in `status`:

| Field | Content |
|---|---|
| `comaUm {u,v,eu,ev,length}`, `comaToleranceUm`, `comaArcsec`, `comaToleranceArcsec` | coma at the sensor centre as donut hole offset (µm) and as length of the coma flare (″) |
| `comaFreePointMM {…}`, `comaFreeToleranceMM` | classic SCT: where on the sensor the coma vanishes |
| `focalPlaneTiltMrad {…}`, `toleranceMrad` | focal-plane tilt (both focus sides) |
| `diagnostics {constantAstigmatismUm, fieldAstigmatismCornerUm, fieldComaCornerUm, fieldComaModelCornerUm, sideComaDifferenceTol, sideShiftArcsec, …}` | what the secondary cannot fix, and checks of the model |
| `advice {secondary[], tilter[], target}` | `{label, deg, errDeg, turns, mm, quiet}`; positive deg = tighten; `tilter` is `null` without a tilter or with one focus side only |
| `scope {name, type}`, `measMode`, `optics`, `stats`, `stability`, `workflow`, `tips[]` | as in the RC plugin |

- **Advanced API** (ninaAPI): WebSocket event `SCT-COLLIMATION-RESULT` per frame.
- **Message broker:** topic `SctCollimation_Result`.

## Development

| Project | Contents |
|---|---|
| `src/CollimationSCT.Core` | measurement core without N.I.N.A. (net8.0): SCT ray tracer and designs (classic, ACF, EdgeHD type), donut analysis, field models, solver, shake protection, assistant (DE/EN), session, workflow, HTTP server |
| `src/CollimationSCT.Plugin` | plugin (net8.0-windows, WPF): manifest, dock panel with the measurement loop, texts DE/EN, settings per profile, HTTP binding, Advanced API bridge |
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

The tests check the ray tracer and the designs of all presets against JS, the solver (Jacobian, tolerances, screw turns), the measurement pipeline on simulated frames against the JS results and against the truth, the detection of swapped focus sides, the shake protection, the workflow, the assistant, edge cases and the HTTP server.

## Differences from the RC plugin

- **One control:** the secondary (2 × 2 solve on the coma) and optionally the tilter. There is no primary and no astigmatism centre.
- **One side is enough for the coma, without calibration.** The tilt and the astigmatism need both sides.
- **Field coma and quadratic terms** in the hole fit (classic SCT), and the coma-free point.
- **σ-odd size terms:** the cone angle varies over the field, so the tilt is fitted without leaking into it.
- **Mirror-shift check**, **telescope presets**, and screw direction plus “tighten only” for pull screws.
- **Without a focuser:** coma only. The RC plugin reads the focus side from the frames, but the holder shadow of an SCT moves too little for that.

## Open items

- **Run on a real SCT** (so far only N.I.N.A. with simulators).
- **Validation on real data:** intra/extra FITS series, before and after a turned screw, with locked and free mirror.
- Real reducers (own coma and curvature, scale), real EdgeHD corrector data (the designs here are reconstructions).
- **Security:** the HTTP interface has no authentication; switch it off when not needed.
