// Measurement assistant for the web demo: JS port of the plugin's Advisor.cs (SCT texts). Tells
// the user how to change focus position and exposure, and points out what the secondary cannot
// fix (pinched or astigmatic optics, factory alignment, mirror shift, a wrong telescope type).
// Each tip carries a stable `id` plus `params` (formatted for the language) and `text` in the
// requested language (ctx.lang, 'de' | 'en'). `area` stays the German code (Fokus, Messung,
// Belichtung, Sternfeld, Seeing, Optik): the UI maps it.

export const ADVISOR_DEFAULTS = {
  minRadiusFwhm: 6,   // donut radius in units of the seeing FWHM (px): the holder shadow must be resolved
  minRadiusPx: 15,    // donut radius in pixels: below this the rim has too few edge points
  maxLossFrac: 0.35,  // fraction of blobs lost to overlaps / vignetting before we call it too large
  minRingSNR: 4, goodRingSNR: 10, // ring signal to background noise per pixel
  maxSatFrac: 0.05,   // fraction of donuts rejected as saturated
  minDonuts: 15,
  minExposure: 2,     // s: shorter exposures do not average the seeing boil
  // coma difference between the focus sides (tolerances) above which mirror shift is reported. Each
  // side alone measures the coma to about 0.1-0.2 tolerances (study, 60 s), the difference to about
  // 0.25; a mirror shift of 20" / 60" between the sides changes the coma by 0.33 / 0.88 tolerances
  mirrorShiftTol: 0.75,
};

// number formatting per language (German decimal comma, like the plugin with de-DE)
const fmtNum = (lang, v, digits) => (lang === 'de' ? v.toFixed(digits).replace('.', ',') : v.toFixed(digits));

// Message texts (Advisor.cs). p: params already formatted for the language.
export const ADVISOR_TEXTS = {
  de: {
    'focus.inFocus': (p) => `Praktisch im Fokus, keine Donuts. Raus- oder reinfahren, etwa auf ${p.target}.`,
    'focus.noDonuts': (p) => `Keine auswertbaren Donuts. Defokus prüfen, etwa ${p.target}, und ein Feld mit einzeln stehenden Sternen wählen.`,
    'focus.noStars': () => 'Keine Sterne erkannt. Wolken, Belichtung und Fokus prüfen.',
    'focus.tooSmall': (p) => `Donuts zu klein (Radius ${p.radius} px): ${p.outwards ? 'weiter rausfahren (extrafokal)' : 'weiter reinfahren (intrafokal)'}, etwa auf ${p.target}.`,
    'focus.tooSmallAny': (p) => `Donuts zu klein (Radius ${p.radius} px): weiter defokussieren, etwa ${p.target} vom Fokus.`,
    'focus.overlap': (p) => `Viele Donuts überlappen oder sind beschnitten (${p.loss} %): ${p.outwards ? 'etwas reinfahren' : 'etwas rausfahren'}, etwa auf ${p.target}.`,
    'focus.overlapAny': (p) => `Viele Donuts überlappen oder sind beschnitten (${p.loss} %): etwas weniger defokussieren, etwa ${p.target} vom Fokus.`,
    'focus.ok': (p) => `Defokus passt (Donut-Radius ${p.radius} px).`,
    'focus.tooLarge': (p) => `Donuts größer als nötig (Radius ${p.radius} px): ${p.outwards ? 'etwas reinfahren' : 'etwas rausfahren'}, etwa ${p.target} reicht und lässt mehr Sterne ohne Überlappung zu.`,
    'focus.tooLargeAny': (p) => `Donuts größer als nötig (Radius ${p.radius} px): etwas weniger defokussieren; etwa ${p.target} vom Fokus reicht und lässt mehr Sterne ohne Überlappung zu.`,
    'meas.single': () => 'Eine Fokusseite: Die Koma wird direkt gemessen, das reicht für den Fangspiegel (der Schatten des Fangspiegelhalters wandert kaum). Bildfeldkippung und Astigmatismus brauchen beide Fokusseiten.',
    'meas.manual': () => 'Ohne Fokussierer kennt das Plugin die Fokusseite nicht und misst nur die Koma – für den Fangspiegel genügt das. Für Bildfeldkippung und Astigmatismus einen Fokussierer in N.I.N.A. verbinden.',
    'meas.both': () => 'Beide Fokusseiten im Messfenster: Koma, Bildfeldkippung und Astigmatismus.',
    'exp.saturated': (p) => `${p.frac} % der Donuts sind gesättigt. Kürzer belichten oder Gain senken.`,
    'exp.weak': (p) => `Auch die helleren Donut-Ringe sind schwach (S/N ${p.snr} pro Pixel). Länger belichten, etwa ${p.exp} s.`,
    'exp.min': (p) => `Mindestens ${p.min} s belichten, damit sich das Brodeln der Luft ausmittelt.`,
    'exp.ok': (p) => `Belichtung passt (Ring-S/N ${p.snr}, keine Sättigung).`,
    'field.sparse': (p) => `Nur ${p.used} brauchbare Donuts. Ein sternreicheres Feld wählen (Milchstraße, offener Sternhaufen) – wichtig sind Sterne bis in die Ecken.`,
    'seeing.scatter': () => 'Die Einzelmessungen streuen stark. Länger mitteln; bleibt die Streuung über Minuten, ist das Teleskop vermutlich noch nicht ausgekühlt (Tubusseeing).',
    'optics.astig': (p) => `Über das ganze Feld gleicher Astigmatismus (${p.amount} µm, Toleranz ${p.tol} µm). Das ist kein Justierfehler: Meist ist eine Optik verspannt (Haltering der Schmidtplatte zu fest) oder selbst astigmatisch. Der Fangspiegel kann ihn nicht beheben.`,
    'optics.fieldAstig': (p) => `Astigmatismus, der zum Feldrand hin wächst (${p.amount} µm in der Ecke, Toleranz ${p.tol} µm). Er kommt aus der Werksjustierung (Hauptspiegel, Schmidtplatte${p.edge ? ', Korrektorlinsen' : ''}), nicht vom Fangspiegel, und lässt sich mit ihm nicht beheben.`,
    'optics.fieldComa': (p) => `Die Koma zum Feldrand passt nicht zum gewählten Teleskop (gemessen ${p.amount} µm in der Ecke, Modell ${p.model} µm). Teleskoptyp in den Optionen prüfen (klassisch, ACF, EdgeHD)${p.edge ? '; beim EdgeHD auch den Sensorabstand (Backfokus)' : ''}. Ein Reducer ändert die Feldkoma ebenfalls.`,
    'optics.mirrorShift': (p) => `Die beiden Fokusseiten zeigen verschiedene Koma (${p.diff} Toleranzen${p.shift ? `, Bildversatz ${p.shift}″` : ''}): Der Hauptspiegel kippt beim Fokussieren (Spiegelshift). Spiegel arretieren und mit einem externen Fokussierer messen – oder immer aus derselben Richtung fokussieren (Overshoot im Fokussierer einstellen).`,
    'label.otherSide': () => 'Andere Fokusseite',
  },
  en: {
    'focus.inFocus': (p) => `Practically in focus, no donuts. Move out or in, to about ${p.target}.`,
    'focus.noDonuts': (p) => `No usable donuts. Check the defocus, about ${p.target}, and pick a field with well separated stars.`,
    'focus.noStars': () => 'No stars detected. Check clouds, exposure and focus.',
    'focus.tooSmall': (p) => `Donuts too small (radius ${p.radius} px): ${p.outwards ? 'move further out (extrafocal)' : 'move further in (intrafocal)'}, to about ${p.target}.`,
    'focus.tooSmallAny': (p) => `Donuts too small (radius ${p.radius} px): defocus further, to about ${p.target} from focus.`,
    'focus.overlap': (p) => `Many donuts overlap or are clipped (${p.loss} %): ${p.outwards ? 'move in a little' : 'move out a little'}, to about ${p.target}.`,
    'focus.overlapAny': (p) => `Many donuts overlap or are clipped (${p.loss} %): defocus a little less, to about ${p.target} from focus.`,
    'focus.ok': (p) => `Defocus is fine (donut radius ${p.radius} px).`,
    'focus.tooLarge': (p) => `Donuts larger than needed (radius ${p.radius} px): ${p.outwards ? 'move in a little' : 'move out a little'}; about ${p.target} is enough and leaves more stars without overlap.`,
    'focus.tooLargeAny': (p) => `Donuts larger than needed (radius ${p.radius} px): defocus a little less; about ${p.target} from focus is enough and leaves more stars without overlap.`,
    'meas.single': () => 'One focus side: the coma is measured directly, which is all the secondary needs (the shadow of the secondary holder hardly moves). Focal-plane tilt and astigmatism need both focus sides.',
    'meas.manual': () => 'Without a focuser the plugin cannot tell the focus sides apart and measures the coma only – enough for the secondary. Connect a focuser in N.I.N.A. for the focal-plane tilt and the astigmatism.',
    'meas.both': () => 'Both focus sides in the measurement window: coma, focal-plane tilt and astigmatism.',
    'exp.saturated': (p) => `${p.frac} % of the donuts are saturated. Shorten the exposure or lower the gain.`,
    'exp.weak': (p) => `Even the brighter donut rings are faint (S/N ${p.snr} per pixel). Expose longer, about ${p.exp} s.`,
    'exp.min': (p) => `Expose at least ${p.min} s so that the boiling of the air averages out.`,
    'exp.ok': (p) => `Exposure is fine (ring S/N ${p.snr}, no saturation).`,
    'field.sparse': (p) => `Only ${p.used} usable donuts. Pick a richer field (Milky Way, open cluster) – stars out to the corners matter.`,
    'seeing.scatter': () => 'The single measurements scatter a lot. Average longer; if the scatter persists for minutes, the telescope has probably not cooled down yet (tube currents).',
    'optics.astig': (p) => `The same astigmatism all over the field (${p.amount} µm, tolerance ${p.tol} µm). That is not a collimation error: usually an optic is pinched (corrector retaining ring too tight) or astigmatic itself. The secondary cannot remove it.`,
    'optics.fieldAstig': (p) => `Astigmatism that grows towards the field edge (${p.amount} µm in the corner, tolerance ${p.tol} µm). It comes from the factory alignment (primary, corrector plate${p.edge ? ', corrector lenses' : ''}), not from the secondary, and the secondary cannot remove it.`,
    'optics.fieldComa': (p) => `The coma towards the field edge does not match the selected telescope (measured ${p.amount} µm in the corner, model ${p.model} µm). Check the telescope type in the options (classic, ACF, EdgeHD)${p.edge ? '; on an EdgeHD also the sensor distance (back focus)' : ''}. A reducer changes the field coma as well.`,
    'optics.mirrorShift': (p) => `The two focus sides show different coma (${p.diff} tolerances${p.shift ? `, image shift ${p.shift}″` : ''}): the primary tilts when it is moved for focusing (mirror shift). Lock the mirror and measure with an external focuser – or always focus from the same direction (set an overshoot in the focuser).`,
    'label.otherSide': () => 'Other focus side',
  },
};

/**
 * frames: recent per-frame stats from analyseFrame().stats plus {focus, exp}, at the current focus
 * ctx: {N (f-ratio), pixMM, seeingFwhmPx, focusNow, measMode, tolComa (mm), nearFocus, sidesKnown,
 *       type ('classic' | 'acf' | 'edge'), sideComaDiffTol, sideShiftArcsec, lang,
 *       optics: {gamma, eGamma, tolGamma, beta, eBeta, tolBeta, kIso, eK, kIsoModel, rCorner, tolComa} (both sides only),
 *       frameScatter: {coma, T, tolComa, tolT} (optional)}
 */
export function advise(frames, ctx, opts = {}) {
  const o = { ...ADVISOR_DEFAULTS, ...opts };
  const lang = ADVISOR_TEXTS[ctx.lang] ? ctx.lang : 'de';
  const T = ADVISOR_TEXTS[lang];
  const num = (v, d) => fmtNum(lang, v, d);
  const tips = [];
  const say = (id, area, level, params = {}, action = null) => {
    if (action && action.flip) action = { ...action, label: T['label.otherSide']() };
    tips.push({ id, area, level, params, text: T[id](params), action });
  };

  const rMin = Math.max(o.minRadiusPx, o.minRadiusFwhm * (ctx.seeingFwhmPx > 0 ? ctx.seeingFwhmPx : 2));
  const mmFor = (rPx) => 2 * ctx.N * rPx * ctx.pixMM;
  const side = !Number.isFinite(ctx.focusNow) || ctx.focusNow === 0 ? 1 : Math.sign(ctx.focusNow);
  const outwards = side > 0;
  // without a focuser the side is not known: no direction, no sign, and nothing to apply
  const sided = ctx.sidesKnown !== false;
  const fmt = (mm) => (sided ? (side > 0 ? '+' : '−') : '') + num(mm, 1) + ' mm';
  const dir = (id) => (sided ? id : id + 'Any');
  const withSide = (p) => (sided ? { ...p, outwards } : p);
  const defocusAct = (mm) => (sided ? { defocusMM: mm } : null);

  if (ctx.nearFocus) {
    const target = mmFor(rMin * 1.4);
    say('focus.inFocus', 'Fokus', 'warn', { target: fmt(target) }, defocusAct(target));
    return tips;
  }
  // without any frame (all dropped by the shake protection) there is nothing to judge
  if (!frames.length) return tips;
  const med = (k) => { const v = frames.map((f) => f[k]).filter(Number.isFinite).sort((a, b) => a - b); return v.length ? v[v.length >> 1] : NaN; };
  const R = med('medR'), snr = med('p75RingSNR');
  const used = med('used'), blobs = med('blobs'), sat = med('saturated');
  const exp = med('exp'), defocus = Math.abs(med('focus'));

  // fraction of detected blobs lost to overlaps, clipping or failed fits (median over frames)
  const losses = frames.filter((f) => f.blobs > 0).map((f) => Math.min(1, ((f.shape ?? 0) + (f.fitFail ?? 0) + (f.saturated ?? 0)) / f.blobs)).sort((a, b) => a - b);
  const loss = losses.length ? losses[losses.length >> 1] : 0;
  if (!Number.isFinite(R)) {
    // no donut measured in these frames: radius and S/N are unknown
    if (blobs > 0) {
      const target = mmFor(rMin * 1.4);
      say('focus.noDonuts', 'Fokus', 'warn', { target: fmt(target) }, defocusAct(target));
    } else say('focus.noStars', 'Fokus', 'warn');
  } else if (R < rMin) {
    const target = mmFor(rMin * 1.2);
    say(dir('focus.tooSmall'), 'Fokus', 'warn', withSide({ radius: R.toFixed(0), target: fmt(target) }), defocusAct(target));
  } else if (loss > o.maxLossFrac || used < o.minDonuts) {
    if (R > 1.8 * rMin) {
      const target = Math.max(mmFor(rMin * 1.2), defocus * 0.7);
      say(dir('focus.overlap'), 'Fokus', 'warn', withSide({ loss: String(Math.round(loss * 100)), target: fmt(target) }), defocusAct(target));
    } else say('focus.ok', 'Fokus', 'ok', { radius: R.toFixed(0) });
  } else if (R > 2.5 * rMin) {
    const target = mmFor(rMin * 1.6);
    say(dir('focus.tooLarge'), 'Fokus', 'info', withSide({ radius: R.toFixed(0), target: fmt(target) }), defocusAct(target));
  } else say('focus.ok', 'Fokus', 'ok', { radius: R.toFixed(0) });

  // ---- measurement mode (which focus positions have been measured) ----
  if (ctx.measMode === 'single' && ctx.sidesKnown === false) say('meas.manual', 'Messung', 'info');
  else if (ctx.measMode === 'single') say('meas.single', 'Messung', 'info', {}, { flip: true });
  else if (ctx.measMode === 'both') say('meas.both', 'Messung', 'ok');

  // ---- exposure ----
  const satFrac = blobs > 0 ? sat / blobs : 0;
  if (satFrac > o.maxSatFrac) say('exp.saturated', 'Belichtung', 'warn', { frac: String(Math.round(satFrac * 100)) }, { expFactor: 0.6 });
  else if (snr < o.minRingSNR) {
    const f = Math.min(4, (o.goodRingSNR / snr) ** 2);
    say('exp.weak', 'Belichtung', 'warn', { snr: num(snr, 1), exp: (exp * f).toFixed(0) }, { expFactor: f });
  } else if (exp < o.minExposure) say('exp.min', 'Belichtung', 'info', { min: String(o.minExposure) }, { exp: o.minExposure });
  else if (Number.isFinite(snr)) say('exp.ok', 'Belichtung', 'ok', { snr: num(snr, 1) });

  // ---- star field ----
  if (used < o.minDonuts && R >= rMin && snr >= o.minRingSNR) say('field.sparse', 'Sternfeld', 'warn', { used: String(Math.round(used)) });

  // ---- seeing / thermal ----
  const fs = ctx.frameScatter;
  if (fs && (fs.coma > 2 * fs.tolComa || fs.T > 2 * fs.tolT)) say('seeing.scatter', 'Seeing', 'warn');
  // mirror shift: the primary tilts when it is moved between the focus sides
  if (ctx.measMode === 'both' && Number.isFinite(ctx.sideComaDiffTol) && ctx.sideComaDiffTol > o.mirrorShiftTol) {
    const sh = ctx.sideShiftArcsec;
    say('optics.mirrorShift', 'Optik', 'warn', { diff: num(ctx.sideComaDiffTol, 1), shift: Number.isFinite(sh) && sh >= 5 ? String(Math.round(sh)) : '' });
  }
  // what the secondary cannot fix (both focus sides only: from one side the astigmatism mixes with
  // seeing and guiding elongation)
  const op = ctx.optics;
  if (op && ctx.measMode === 'both') {
    const H = (v) => Math.hypot(v[0], v[1]);
    const edge = ctx.type === 'edge';
    const g = H(op.gamma), eg = H(op.eGamma);
    if (g > op.tolGamma && g > 4 * eg) say('optics.astig', 'Optik', 'warn', { amount: num(g * 1e3, 1), tol: num(op.tolGamma * 1e3, 1) });
    const b = H(op.beta) * op.rCorner, eb = H(op.eBeta) * op.rCorner, tb = op.tolBeta * op.rCorner;
    if (b > tb && b > 4 * eb) say('optics.fieldAstig', 'Optik', 'info', { amount: num(b * 1e3, 1), tol: num(tb * 1e3, 1), edge });
    const dk = Math.abs(op.kIso - op.kIsoModel) * op.rCorner;
    if (dk > 2 * op.tolComa && dk > 4 * op.eK * op.rCorner) {
      say('optics.fieldComa', 'Optik', 'info', { amount: num(Math.abs(op.kIso) * op.rCorner * 1e3, 0), model: num(Math.abs(op.kIsoModel) * op.rCorner * 1e3, 0), edge });
    }
  }
  return tips;
}
