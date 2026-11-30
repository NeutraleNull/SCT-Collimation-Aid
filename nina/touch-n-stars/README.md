# Touch 'N' Stars page for SCT-Kollimation

**English** · [Deutsch](README.de.md)

Plugin page for [Touch 'N' Stars](https://github.com/Touch-N-Stars/Touch-N-Stars) (TNS) that lets you operate the collimation measurement of the N.I.N.A. plugin [SCT-Kollimation](../README.md) from a tablet or phone, at the telescope: Start/Stop, workflow (Automatic/Manual) with phase display and progress, "Measure again", shake protection ("Telescope steady" / "Telescope shaking – frame discarded"), live frame, telescope and measurement mode, coma (as the length of the coma flare, with its tolerance), focal-plane tilt, coma-free point (classic SCT), astigmatism towards the edge (factory), constant astigmatism (pinched optics), the coma difference between the focus sides (mirror shift), measurement assistant with "Apply", the turns of the three secondary screws (↻ tighten / ↺ loosen, in degrees) and of a camera tilter, capture settings (defocus, exposure, binning, workflow) and overriding the optics values.

## How the integration works

- TNS is a web app (Vue 3, Pinia, Tailwind, Capacitor), served by its own N.I.N.A. plugin on port 5000.
- TNS has **no runtime mechanism for third-party plugins**: extensions are folders under `src/plugins/<id>/` in the TNS repo that are collected at build time. Integrations of other N.I.N.A. plugins are pages in the TNS repo that call their interface.
- The model is **Perihelion**: the third-party plugin runs its own HTTP server (port 1899), TNS calls it directly. SCT-Kollimation does the same: its own server on **port 1892** with CORS, host = the computer TNS is connected to (port can be changed in the page). The Newton and RC plugins use 1890 and 1891, so all three can run side by side.
- The N.I.N.A. *Advanced API* offers no documented extension interface for third-party plugins – hence the separate port. The plugin also sends the WebSocket event `SCT-COLLIMATION-RESULT` for each frame via the Advanced API (see the plugin README). The page deliberately does **not** use it: the TNS WebSocket service (`websocketChannelService`) has only a single message callback, which the main store occupies; a plugin page would have to redirect it. The separate SSE stream delivers the full status anyway.
- **Language:** the page queries `status` and `events` with `?lang=de` (TNS in German) or `?lang=en` (all other languages); this way the status line and numbers come in the matching format. The page translates the assistant's tips itself from `tip.id` and `tip.params` (`plugins.sctCollimation.tips.<id>`); if it does not know an ID (newer plugin), it shows `tip.text` from the plugin. Texts with a condition have variants: `.out`/`.in` by `params.outwards`, `.edge`/`.plain` by `params.edge`, `.shift`/`.plain` by `params.shift`. The tip texts in the locale files are generated from the plugin's own texts (`AdvisorTexts` in `nina/src/CollimationSCT.Core/Advisor.cs`) by `experiments/tns_locales.mjs` and are identical word for word.

Interface: see [HTTP interface in the plugin README](../README.md#http-interface-tablet-browser).

## Contents

| File | Purpose |
|---|---|
| `src/plugins/sct-collimation/plugin.json` | Metadata (format as in `src/plugins/plugins.md` in TNS) |
| `src/plugins/sct-collimation/index.js` | Route and navigation (pattern as in `plugins/cone-error`) |
| `…/components/CollimationIcon.vue` | Icon: the corrector plate with the secondary holder and its three screws |
| `…/utils/collimationClient.js` | HTTP client, port configurable (default 1892) |
| `…/store/collimationStore.js` | Pinia store: Server-Sent Events, fallback to polling every 2 s; commands incl. `remeasure` |
| `…/views/CollimationView.vue` | the page |
| `locales/en.sctCollimation.json`, `de.sctCollimation.json` | Texts for `plugins.sctCollimation`, including `tips.*` (assistant), `phase.*`, `stability.*`, `areas.*`, `types.*` |

The page uses only style classes from TNS (`tns-card`, `tns-btn-primary`, `tns-btn-secondary`, `tns-input`, `min-h-touch`, `text-content*`, `bg-status-*`, `bg-accent-action`).

## Installing into Touch 'N' Stars

1. Fork and clone TNS, then `npm ci` (Node 22).
2. Copy `src/plugins/sct-collimation/` from this folder to `src/plugins/`.
3. Insert the texts from `locales/en.sctCollimation.json` as `plugins.sctCollimation` into `src/locales/en.json`, likewise `de.json`. English is required; other languages fall back to English or can be added with the TNS scripts (`add-locale-entry*.js`).
4. `npm run generate-plugins`, then the checks from TNS' CONTRIBUTING.md: `npm run lint`, `npm run typecheck`, `npm run test:run`, `npm run format:check`, `npm run build`.
5. Test locally: `npm run serve` with N.I.N.A. running, the SCT-Kollimation plugin active and port 1892 allowed; enable it under Settings → Plugins.
6. Upstream PR: first open an issue or a discussion at TNS, add an entry to the CHANGELOG under `Unreleased`, use Conventional Commits.

## Still open

- The page has **not yet run in the TNS build** (lint, typecheck, tests, build) nor against the plugin.
- The host is derived from `getUrls().PLUGINSERVER_URL` – to be agreed with the TNS maintainers (alternative: a separate constant like `PERIHELION_PORT` in `src/services/api/core.js`).
- PINS mode (Linux NINA clone) is not planned (`isPins: false`).
- More languages: copy `tips.*` and the other texts to `src/locales/<lang>.json` (otherwise English). The numbers in `tip.params` come with a decimal comma for German, otherwise with a point.
- The Advanced API events are not used (see above); if TNS ever allows several WebSocket listeners, the page could use `SCT-COLLIMATION-RESULT` instead of SSE.
- Security: the interface has no authentication – anyone on the LAN can start a measurement and thereby move the focuser.
