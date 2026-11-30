# SCT collimation on the stars

**English** · [Deutsch](README.de.md)

Collimates a **Schmidt–Cassegrain telescope** (classic SCT, Meade ACF, Celestron EdgeHD) from the defocused stars across the whole field of your astro camera's live image, and tells you which secondary screw to turn by how many degrees (and the camera tilter, if you have one). It is a plugin for [N.I.N.A.](https://nighttime-imaging.eu/) and can also be used from a tablet via [Touch 'N' Stars](https://github.com/Touch-N-Stars/Touch-N-Stars). Sister project of the [Newton](https://github.com/NeutraleNull/Newton-Star-Collimation-Aid) and [RC](https://github.com/NeutraleNull/RC-Star-Collimation-Aid) collimation aids; all three plugins can be installed side by side.

<p align="center">
  <img src="docs/images/nina-panel-adjust.png" width="640" alt="The SCT Collimation panel in N.I.N.A. while adjusting: amber banner, star field with coma arrow and coma-free point, the verdicts for coma and tilt, and the turns of the three secondary screws">
</p>

> **Status: test version.** The physics, the measurement and its accuracy have been studied in simulation, and the plugin's own measurement core has been run in a loop against the simulator: it measures, the simulated user turns the screws as advised, and so on. The plugin has run in N.I.N.A. 3.2 on Windows with simulators (camera with simulated SCT frames, ASCOM focuser). It has **not yet run on a real telescope**. That is what we are looking for testers for.

## Why the whole field

- An SCT has one collimation control, the **secondary**. Its tilt is practically a pure coma knob: zero coma at the sensor centre is the goal, a compromise over the field gains nothing.
- On a **classic SCT** the coma grows by 8 µm of hole offset per mm across the field. Centring one star and making its donut concentric only works if the star sits within 0.2 mm of the sensor centre, and after every turn the star is thrown off again. The field measurement fits all donuts at once and finds the coma at the centre and the **coma-free point**.
- On an **EdgeHD or ACF** the field is coma-free by design; there one donut measured in software is about as good for the coma. The field adds what one donut cannot see: the **focal-plane tilt** (camera, factory), the **factory astigmatism** and the **mirror shift** when focusing moves the primary.

## What is measured

| Quantity | Seen as | Adjusted with |
|---|---|---|
| **coma** at the sensor centre | the hole in every donut sits off-centre, the same way inside and outside focus | the three secondary screws |
| **coma-free point** (classic SCT) | where on the sensor the field coma cancels the coma | the secondary |
| **focal-plane tilt T** | the donuts grow towards one side of the field (both focus sides) | camera tilter |
| astigmatism (constant, towards the edge), field coma against the model, mirror shift | pinched optics, factory alignment, wrong telescope type, primary moving between the focus sides | not by the secondary: reported |

For an 8″ SCT on APS-C in 2″ seeing, near collimation the coma is measured to 0.08–0.13 tolerances in a minute (0.5–0.75 µm of hole offset), the focal-plane tilt to 0.03–0.11 tolerances. With the plugin's own measurement core in the loop against the simulator, two rounds of about a minute each brought 102 of 104 simulated telescopes of 13 types below half a tolerance of coma (median 0.19), although the simulated user turned the screws with an error. One tolerance of coma is about 3° of a screw (M3 × 0.5 screws of current Celestron tubes).

- **One focus side is enough for the coma** (the shadow of the secondary holder hardly moves with the field position), so while you turn, the focuser stays on one side. Tilt and astigmatism need both sides.
- **Shake protection:** frames in which the telescope shakes are discarded; a field jump after a turn restarts the measurement by itself.
- **Measurement assistant:** suggests defocus and exposure, and tells you about what collimation cannot fix.

Method, physics and all simulation results: **[docs/method.md](docs/method.md)**.

## Try it

- **Web demo** (simulator plus the real analysis, in the browser): **https://neutralenull.github.io/SCT-Collimation-Aid/** (source: `demo/`). It simulates a miscollimated SCT and shows what the plugin would measure and advise. Run it locally from the repository root:

  ```bash
  python3 -m http.server 8000
  ```

  and open `http://localhost:8000/demo/`.


- **N.I.N.A. plugin:** see **[nina/README.md](nina/README.md)** (installation, telescope choice, setup of the screw positions with the hand test, operation, HTTP interface on port 1892).
- **Touch 'N' Stars:** a plugin page to build into Touch 'N' Stars: **[nina/touch-n-stars/README.md](nina/touch-n-stars/README.md)**.

## Repository layout

| Folder | Contents |
|---|---|
| `core/` | Reference implementation in JavaScript (ES modules, no dependencies, Node and browser). **Simulator:** exact ray tracer of a miscollimated SCT (Schmidt plate, secondary holder, baffles, EdgeHD-type corrector), the designs and presets, physical seeing, image rendering. **Measurement:** donut analysis, field models, solver, tolerances |
| `demo/` | Web demo for GitHub Pages: simulator plus the measurement in the browser (uses `core/`) |
| `experiments/` | Simulation studies behind the numbers in `docs/method.md`, the plugin-in-the-loop Monte Carlo, export of the test frames for the C# tests, Touch 'N' Stars texts |
| `nina/` | N.I.N.A. plugin (C#): measurement core (port of `core/`), plugin, tests, the simulation runner for the Monte Carlo, Touch 'N' Stars page |
| `docs/` | Method and results, screenshots |
| `.github/` | CI, automatic releases, Pages deployment |

## Development

Requirements: Node 22, .NET 10 SDK (also builds on Linux). Create the test frames and reference numbers that the C# core has to reproduce from the JavaScript reference:

```bash
node experiments/export_fixtures.mjs
```

```bash
node experiments/export_optics_fixtures.mjs
```

Build and test:

```bash
cd nina && dotnet build -c Release && dotnet test -c Release
```

After a change to the assistant's texts (`AdvisorTexts` in `nina/src/CollimationSCT.Core/Advisor.cs`), regenerate the Touch 'N' Stars texts from the build (CI checks that they match):

```bash
node experiments/tns_locales.mjs
```

Experiments write to `results/` (not versioned), for example:

```bash
node experiments/sensitivity.mjs scope=all
```

```bash
node experiments/plugin_mc.mjs scope=c8 trials=2
```

Which script produces which table is listed at the end of [docs/method.md](docs/method.md).

## Automation (GitHub Actions)

| Workflow | Trigger | Result |
|---|---|---|
| `ci.yml` | every push / pull request | JS checks, test frames, build, tests, Touch 'N' Stars texts; the plugin as a build artifact to try out |
| `release.yml` | push a tag `vX.Y.Z` **or** start "Release" with a version in the Actions tab | build with version number, tests, GitHub release with plugin ZIP and `manifest.json`; 0.x versions as pre-release. Then starts `pages.yml` |
| `pages.yml` | changes to `demo/` or `core/` on `main`, every release | web demo and the N.I.N.A. plugin repository `nina/plugins/manifests` on GitHub Pages (once: Settings → Pages → Source "GitHub Actions") |

## Open points

- A real SCT: intra/extra FITS series before and after a turned screw, with locked and free mirror.
- Real reducers (their own coma and curvature, scale) and real EdgeHD corrector data (the designs here are reconstructions).
- Listing in the official N.I.N.A. plugin repository once testing looks good.

## Licence

[GNU General Public License v3.0](LICENSE).
