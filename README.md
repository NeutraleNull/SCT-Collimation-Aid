# SCT star collimation aid

Collimation of a Schmidt–Cassegrain (classic SCT, aplanatic / Meade ACF type, Celestron EdgeHD type) from defocused stars across the whole field, like the Newton and RC collimation aids.

- **Feasibility study** (simulation): results, method and limits in [docs/method.md](docs/method.md).
- **N.I.N.A. plugin “SCT-Kollimation”** (test version, simulation only): [nina/README.md](nina/README.md) · [Deutsch](nina/README.de.md).

## Contents

- `core/`: SCT ray tracer, designs and plugin presets (`optics.js`), solver and tolerances (`solver.js`), measurement (`measure.js`). Donut analysis, field fits and seeing simulator are taken over from the RC project.
- `experiments/`: the scripts behind every number in the study, and the fixture exporters for the C# tests (Node.js ≥ 20, no dependencies).
- `nina/`: the plugin (C#, .NET 8) with its measurement core and tests.

Licence: GPL-3.0.
