// Writes the Touch 'N' Stars locale files (nina/touch-n-stars/locales/{en,de}.sctCollimation.json).
// The assistant tips come from the plugin's own texts (AdvisorTexts in nina/src/CollimationSCT.Core/Advisor.cs, dumped
// by the SimRunner with {name} placeholders), so the page shows the same words as the plugin. Texts with a condition
// become variants: .out/.in by params.outwards, .edge/.plain by params.edge, .shift/.plain by params.shift.
// Usage: dotnet build -c Release nina/tools/CollimationSCT.SimRunner && node experiments/tns_locales.mjs
import { execFileSync } from 'node:child_process';
import { writeFileSync } from 'node:fs';

const UI = {
  en: {
    title: 'SCT Collimation', start: 'Start', stop: 'Stop',
    notReachable: 'The N.I.N.A. plugin "SCT-Kollimation" is not reachable. Is it installed and is its HTTP interface enabled (default port 1892)?',
    port: 'Plugin port', retry: 'Connect', error: 'Error', focus: 'Focuser', fromDonuts: 'from donut size', mode: 'Measurement',
    modes: { both: 'both sides of focus: coma, tilt and astigmatism', single: 'one side of focus: coma' },
    frames: 'frames', turned: 'I turned a screw', otherSide: 'Other side of focus',
    preview: 'Live frame with donut fits, coma, coma-free point and tilt',
    scope: 'Telescope', types: { classic: 'classic SCT', acf: 'aplanatic (ACF)', edge: 'EdgeHD' },
    coma: 'Coma (length of the flare)', comaFree: 'Coma-free point', comaFreeNone: 'none (coma-free field)', tilt: 'Focal-plane tilt',
    fieldAstig: 'Astigmatism towards the edge (factory)', constantAstig: 'Constant astigmatism (pinched optics?)',
    sideDiff: 'Coma difference between the focus sides', sideDiffHint: 'more than 0.75 tolerances: mirror shift',
    tol: 'tolerance', assistant: 'Measurement assistant',
    secondary: 'Secondary',
    secondaryHint: 'The three collimation screws of the secondary, drawn as they appear in the image. Tighten = clockwise; it pulls the secondary towards the sky at that screw (can be changed in the plugin options). One tolerance of coma is about 3°. Never loosen all three at once.',
    tilter: 'Camera tilter', tilterHint: 'Tighten = the tilter pushes the camera away from the telescope there.',
    measuring: 'Measuring …', screwIn: '↻ tighten', screwOut: '↺ loosen',
    capture: 'Capture', defocus: 'Defocus ± mm', exposure: 'Exposure s', binning: 'Binning', save: 'Save', optics: 'Optics',
    sources: { nina: 'N.I.N.A.', camera: 'camera driver', override: 'overridden', default: 'default – please set' },
    overrideTitle: 'Override optics values',
    overrideHint: 'Values come from N.I.N.A. (profile, camera driver). 0 = use the N.I.N.A. value. With a reducer, set its factor (e.g. 0.63): the plugin maps the sensor back into the focal plane of the telescope.',
    focalLength: 'Focal length mm', fRatio: 'f-ratio', pixelSize: 'Pixel size µm', reducerFactor: 'Reducer factor',
    remeasure: 'Measure again', workflow: 'Workflow', wfAuto: 'Automatic (measure → adjust)', wfManual: 'Manual (I move the focuser)',
    measureProgress: 'Measuring progress', apply: 'Apply',
    phase: {
      measure: 'Phase 1: measuring {done}/{total}', measureSub: 'focuser alternates inside and outside focus – please do not touch the telescope',
      adjust: 'Phase 2: adjusting', adjustSub: 'focuser stays at {focus} – turn the screws as shown', refining: 'telescope calm: measuring the other focus side again',
      manual: 'Manual', manualSub: 'You drive the focuser yourself.',
    },
    stability: {
      stable: 'Telescope steady', disturbed: 'Telescope shaking – frame discarded', settling: 'Telescope shaking – waiting to settle ({n}/{m})',
      shift: 'star field shifted by {a}″', smear: 'stars smeared', reset: 'Movement detected – measurement restarted',
    },
    areas: { Fokus: 'Focus', Messung: 'Measurement', Belichtung: 'Exposure', Sternfeld: 'Star field', Seeing: 'Seeing', Optik: 'Optics' },
  },
  de: {
    title: 'SCT-Kollimation', start: 'Start', stop: 'Stopp',
    notReachable: 'Das N.I.N.A.-Plugin „SCT-Kollimation“ ist nicht erreichbar. Ist es installiert und seine HTTP-Schnittstelle aktiv (Standard-Port 1892)?',
    port: 'Plugin-Port', retry: 'Verbinden', error: 'Fehler', focus: 'Fokussierer', fromDonuts: 'aus Donutgröße', mode: 'Messung',
    modes: { both: 'beide Fokusseiten: Koma, Kippung und Astigmatismus', single: 'eine Fokusseite: Koma' },
    frames: 'Bilder', turned: 'Ich habe gedreht', otherSide: 'Andere Fokusseite',
    preview: 'Live-Bild mit Donut-Fits, Koma, komafreiem Punkt und Kippung',
    scope: 'Teleskop', types: { classic: 'klassisches SCT', acf: 'aplanatisch (ACF)', edge: 'EdgeHD' },
    coma: 'Koma (Länge des Schweifs)', comaFree: 'Komafreier Punkt', comaFreeNone: 'keiner (komafreies Feld)', tilt: 'Bildfeldkippung',
    fieldAstig: 'Astigmatismus zum Rand (Werk)', constantAstig: 'Konstanter Astigmatismus (verspannte Optik?)',
    sideDiff: 'Koma-Unterschied der Fokusseiten', sideDiffHint: 'über 0,75 Toleranzen: Spiegelshift',
    tol: 'Toleranz', assistant: 'Mess-Assistent',
    secondary: 'Fangspiegel',
    secondaryHint: 'Die drei Justierschrauben des Fangspiegels, so gezeichnet, wie sie im Bild liegen. Festziehen = im Uhrzeigersinn; es zieht den Fangspiegel an der Schraube zum Himmel (umstellbar in den Plugin-Optionen). Eine Toleranz Koma sind etwa 3°. Nie alle drei zugleich lösen.',
    tilter: 'Kamera-Tilter', tilterHint: 'Festziehen = der Tilter drückt die Kamera dort vom Teleskop weg.',
    measuring: 'Misst …', screwIn: '↻ festziehen', screwOut: '↺ lösen',
    capture: 'Aufnahme', defocus: 'Defokus ± mm', exposure: 'Belichtung s', binning: 'Binning', save: 'Speichern', optics: 'Optik',
    sources: { nina: 'N.I.N.A.', camera: 'Kameratreiber', override: 'überschrieben', default: 'Standardwert – bitte setzen' },
    overrideTitle: 'Optik-Werte überschreiben',
    overrideHint: 'Die Werte kommen aus N.I.N.A. (Profil, Kameratreiber). 0 = N.I.N.A.-Wert verwenden. Mit Reducer dessen Faktor eintragen (z. B. 0,63): Das Plugin rechnet den Sensor in die Brennebene des Teleskops zurück.',
    focalLength: 'Brennweite mm', fRatio: 'Öffnungsverhältnis', pixelSize: 'Pixelgröße µm', reducerFactor: 'Reducer-Faktor',
    remeasure: 'Neu vermessen', workflow: 'Ablauf', wfAuto: 'Automatisch (Vermessen → Justieren)', wfManual: 'Manuell (ich fahre selbst)',
    measureProgress: 'Fortschritt beim Vermessen', apply: 'Übernehmen',
    phase: {
      measure: 'Phase 1: Vermessen {done}/{total}', measureSub: 'Fokussierer fährt intra/extra – bitte nicht am Teleskop drehen',
      adjust: 'Phase 2: Justieren', adjustSub: 'Fokussierer bleibt bei {focus} – Schrauben nach Anzeige drehen', refining: 'Teleskop ruhig: andere Fokusseite wird nachgemessen',
      manual: 'Manuell', manualSub: 'Du fährst den Fokussierer selbst.',
    },
    stability: {
      stable: 'Teleskop ruhig', disturbed: 'Teleskop wackelt – Bild verworfen', settling: 'Teleskop wackelt – warte auf Ruhe ({n}/{m})',
      shift: 'Sternfeld um {a}″ versetzt', smear: 'Sterne verschmiert', reset: 'Bewegung erkannt – Messung neu gestartet',
    },
    areas: { Fokus: 'Fokus', Messung: 'Messung', Belichtung: 'Belichtung', Sternfeld: 'Sternfeld', Seeing: 'Seeing', Optik: 'Optik' },
  },
};

const dll = new URL('../nina/tools/CollimationSCT.SimRunner/bin/Release/net8.0/CollimationSCT.SimRunner.dll', import.meta.url).pathname;
const texts = JSON.parse(execFileSync('dotnet', [dll, '--advisor-texts'], { encoding: 'utf8' }));
for (const lang of ['en', 'de']) {
  const tips = {};
  for (const [id, v] of Object.entries(texts[lang])) {
    if (id.startsWith('label.')) continue;
    const [a, b] = id.split('.');
    (tips[a] ??= {})[b] = v;
  }
  const data = { ...UI[lang], tips };
  writeFileSync(new URL(`../nina/touch-n-stars/locales/${lang}.sctCollimation.json`, import.meta.url), JSON.stringify(data, null, 2) + '\n');
}
console.log('written nina/touch-n-stars/locales/{en,de}.sctCollimation.json');
