// Web Worker wrapper around the simulation engine: init / set / screw / apply / step messages.
import { SimEngine } from './engine.js';

let eng = null;
self.onmessage = (ev) => {
  const m = ev.data;
  try {
    if (m.type === 'init') { eng = new SimEngine(m.opts ?? {}); self.postMessage({ type: 'ready' }); return; }
    if (!eng) return;
    if (m.type === 'set') eng.set(m.cfg);
    if (m.type === 'screw') eng.turnScrew(m.part, m.idx, m.deg);
    if (m.type === 'apply') eng.applyAdvice(m.err ?? 0.2);
    if (m.type === 'step') {
      const r = eng.step();
      const live = r.live ? r.live.stamps.flatMap((t) => t.frames.map((f) => f.buffer)) : [];
      self.postMessage({ type: 'frame', r }, [r.preview.data.buffer, ...r.stamps.map((t) => t.data.buffer), ...live]);
    }
  } catch (e) {
    self.postMessage({ type: 'error', msg: String(e && e.stack || e) });
  }
};
