// Summary of stability_stress.mjs runs: per scenario and workflow, after the first event, the dropped frames and the
// restarts of the new monitor (demo/session.js), of the old one (old=...) and of the plugin's C# core, the frames on
// which C# and JS decided differently, stale frames that were used, and the largest coma error of a used result. With
// "Turned" pressed (scenarios *_gedreht): the frames dropped in the 60 s after the press, old → new (C#).
// Usage: node experiments/stability_stress_summary.mjs results/stress/runs*.json
import { readFileSync } from 'node:fs';

const runs = process.argv.slice(2).flatMap((f) => JSON.parse(readFileSync(f, 'utf8')));
const groups = new Map();
for (const r of runs) { const k = `${r.name}|${r.wf}`; if (!groups.has(k)) groups.set(k, []); groups.get(k).push(r); }
console.log('| scenario | workflow | runs | dropped old → new (C#) | restarts old → new (C#) | stale frames used | max coma error used [tol] | after "Turned" dropped old → new (C#) | C#/JS differ |');
console.log('|---|---|---|---|---|---|---|---|---|');
let frames = 0, differ = 0;
for (const [k, rs] of groups) {
  const [name, wf] = k.split('|');
  let n = 0, dNew = 0, dOld = 0, dCs = 0, rNew = 0, rOld = 0, rCs = 0, stale = 0, eC = 0, mism = 0, np = 0, pNew = 0, pOld = 0, pCs = 0;
  for (const r of rs) {
    const acc = r.rows.filter((x) => x.t >= r.firstEvent);
    n += acc.length;
    dNew += acc.filter((x) => !x.accept).length; rNew += acc.filter((x) => x.reset).length;
    if (acc[0]?.old) { dOld += acc.filter((x) => !x.old.accept).length; rOld += acc.filter((x) => x.old.reset).length; }
    if (acc[0]?.cs) { dCs += acc.filter((x) => !x.cs.accept).length; rCs += acc.filter((x) => x.cs.reset).length; }
    stale += acc.filter((x) => x.accept && x.stale > 0).length;
    eC = Math.max(eC, ...acc.filter((x) => x.accept && x.win >= 6).map((x) => x.eC ?? 0));
    if (r.press !== null && r.press !== undefined) {
      const ap = r.rows.filter((x) => x.t >= r.press && x.t < r.press + 60);
      np += ap.length; pNew += ap.filter((x) => !x.accept).length;
      pOld += ap.filter((x) => x.old && !x.old.accept).length; pCs += ap.filter((x) => x.cs && !x.cs.accept).length;
    }
    const m = r.rows.filter((x) => x.cs && (x.cs.accept !== x.accept || x.cs.reset !== x.reset || x.cs.state !== x.state)).length;
    mism += m; differ += m; frames += r.rows.length;
  }
  const pct = (v, d = n) => `${(100 * v / d).toFixed(1)} %`;
  const press = np ? `${pct(pOld, np)} → ${pct(pNew, np)} (${pct(pCs, np)})` : '';
  console.log(`| ${name} | ${wf} | ${rs.length} | ${pct(dOld)} → ${pct(dNew)} (${pct(dCs)}) | ${rOld} → ${rNew} (${rCs}) | ${stale} | ${eC.toFixed(2)} | ${press} | ${mism} |`);
}
console.log(`\nC# and JS decided differently on ${differ} of ${frames} frames.`);
