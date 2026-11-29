# SCT collimation from defocused stars – feasibility study

Simulation study: can a Schmidt–Cassegrain (classic, aplanatic/ACF type, EdgeHD type) be collimated from defocused stars across the whole field, like the Newton and RC collimation aids? Results, method and limits: [docs/method.md](docs/method.md).

- `core/`: SCT ray tracer and designs (`optics.js`), solver and tolerances (`solver.js`), measurement (`measure.js`); donut analysis, field fits and seeing simulator taken over from the RC project.
- `experiments/`: the scripts behind every number in the study (Node.js ≥ 20, no dependencies).

No plugin yet. Licence: GPL-3.0.
