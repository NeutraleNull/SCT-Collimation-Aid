# Testing SCT-Kollimation (beta)

**English** · [Deutsch](TESTEN.md)

Thanks for trying it out! The plugin is an **early test build**. The measurement is checked by simulation and the measurement core against the JavaScript reference. The plugin has run in N.I.N.A. 3.2 on Windows with simulators (camera with simulated SCT frames, ASCOM focuser), but **never with a real camera, focuser and mount on a real SCT**. That is exactly what you should check.

## Requirements
- N.I.N.A. **3.2** on Windows
- A Schmidt–Cassegrain: classic (Celestron C6–C14, older Meade), Meade ACF or Celestron EdgeHD. A reducer is only approximated.
- Ideally a motorised focuser. Without one, the plugin measures the coma only, which is enough for the secondary.
- It can be installed next to the Newton and RC collimation plugins (own folder, own port 1892).

## Installation
Close N.I.N.A., copy the build output (`CollimationSCT.dll`, `CollimationSCT.Core.dll`, `.pdb`) to `%LOCALAPPDATA%\NINA\Plugins\3.0.0\SCT-Kollimation\` (create the folder), start N.I.N.A.

## Step 1: Does everything start? (without a telescope, 5 minutes)
Please report each item briefly with “ok” or “problem”:

- [ ] N.I.N.A. starts without an error message, also with the Newton / RC plugins installed.
- [ ] Under **Plugins → Installed** you see “SCT-Kollimation”; its options page opens (telescope, optics, screws).
- [ ] In the **Imaging** tab, the icon to the left of “Info” shows the dock panel “SCT Collimation” with the secondary plate (and the tilter, if ticked).
- [ ] With N.I.N.A.'s **simulator camera**: **Start** captures frames, **Stop** ends it. N.I.N.A. stays usable.
- [ ] The panel follows N.I.N.A.'s language.
- [ ] Optional: `http://localhost:1892/api/sct-collimation/status` in a browser returns JSON.

If N.I.N.A. crashes or freezes, that is the most important finding. Please report it with the log.

## Step 2: Telescope and screw positions (5 minutes, at the telescope)
1. Choose your telescope in the options; the line below the list shows the model and warns if N.I.N.A.'s focal length does not fit. With a reducer, enter its factor.
2. Defocus well inwards (intrafocal) on a bright star: 6 mm or more, 9 mm on 11–14″ tubes (a strong coma distorts a small donut and with it the angle).
3. Hold a hand in front of the aperture at secondary screw 1: the shadow in the donut points to where screw 1 is in the image. Note the angle (0° = top, clockwise) and enter it in the options. Repeat at screw 2: does it follow clockwise?
4. Check the direction once, with “tighten only” off (balanced turns): note the advice, tighten screw 1 by about 10°, click **Turned** and wait for the new advice. Compared with before, it should loosen screw 1 by about 2/3 of that more (about 7°) and tighten the other two by about 1/3 each more (about 3°): balanced turns undo a tilt without moving the focus. If it advises tightening screw 1 further, untick “tightening pulls it towards the sky”.
5. The screw positions are positions in the image: if you rotate the camera, do the hand test again.

## Step 3: Under the sky
1. Rich star field with stars out to the corners, focus, **Start**.
   - With a focuser it runs **automatically**: probing, then phase 1 alternates intra/extra until coma and tilt are known well enough (1–2 minutes, at most 12 frames per side), then the focuser stays on one side for adjusting. While the telescope is left alone it should move only about 10 times in 100 frames.
   - Without a focuser, defocus about 4 mm to either side yourself.
2. Follow the screw list. **↻ tighten / ↺ loosen**; the turns are small (one tolerance ≈ 3°). The plugin discards shaking frames, and a larger turn shifts the star field, after which the measurement restarts by itself; after a small turn or a tilter turn click **Turned**. Goal: the coma shows “✓ Within tolerance”, the banner turns green.
3. Of interest to us:
   - Does the display converge when you follow the recommendations? How many rounds?
   - Are the directions right (does the coma get smaller)?
   - **Mirror shift:** with primary-mirror focusing, does the plugin warn that the focus sides differ? Does locking the mirror help?
   - Field coma (Details): does “measured” match “model” for your telescope type?
   - Constant astigmatism and astigmatism towards the edge (Details): what do they show?
   - With a tilter: does the focal-plane tilt go to ✓?
   - What do stars in the corners look like afterwards?

## What to send back
- The results of steps 1 to 3
- **N.I.N.A. log** of the session: `%LOCALAPPDATA%\NINA\Logs\` (newest file)
- Screenshots of the panel (and of the options page for problems)
- Telescope (type, aperture, focal length, reducer), camera and binning, focuser (on the focus knob or external), tilter
- Optional, for the analysis: a few intrafocal and extrafocal FITS images (2–4 s each, ±4 mm), before and after a turned screw

## Known limitations
- Only checked in simulation; real data are the next step.
- The telescope designs are reconstructions from published data; the screw sensitivity of your tube may differ somewhat from the model, which costs an extra round.
- The interface on port 1892 has no login; switch it off in the options if needed.
