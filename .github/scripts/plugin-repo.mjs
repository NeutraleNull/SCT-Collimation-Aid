// N.I.N.A. plugin repository on GitHub Pages: N.I.N.A. 3.2 (Options -> General -> Plugin Repositories) fetches
// <repository URL>/plugins/manifests and expects a JSON array of plugin manifests (the format of
// github.com/isbeorn/nina.plugin.manifests). This writes that array with the manifest.json of the newest release
// (pre-releases included: testers get every version), so N.I.N.A. offers installs and updates from this repo.
// Usage (GitHub Actions): GITHUB_TOKEN=... node .github/scripts/plugin-repo.mjs <owner/repo> <out file>
import { mkdirSync, writeFileSync } from 'node:fs';
import { dirname } from 'node:path';

const [repo, out] = process.argv.slice(2);
if (!repo || !out) { console.error('usage: plugin-repo.mjs <owner/repo> <out file>'); process.exit(1); }
const headers = { 'User-Agent': 'plugin-repo-builder', Accept: 'application/vnd.github+json' };
if (process.env.GITHUB_TOKEN) headers.Authorization = `Bearer ${process.env.GITHUB_TOKEN}`;

async function get(url, accept) {
  const r = await fetch(url, { headers: accept ? { ...headers, Accept: accept } : headers });
  if (!r.ok) throw new Error(`${url}: HTTP ${r.status}`);
  return r;
}

// vX.Y.Z -> [X, Y, Z] for ordering; tags in another format sort last
const semver = (tag) => (/^v(\d+)\.(\d+)\.(\d+)$/.exec(tag) ?? [0, -1, -1, -1]).slice(1).map(Number);
const newer = (a, b) => { const x = semver(a.tag_name), y = semver(b.tag_name); for (let i = 0; i < 3; i++) if (x[i] !== y[i]) return y[i] - x[i]; return 0; };

const releases = (await (await get(`https://api.github.com/repos/${repo}/releases?per_page=100`)).json())
  .filter((r) => !r.draft && r.assets.some((a) => a.name === 'manifest.json'))
  .sort(newer);
const manifests = [];
if (releases.length) {
  const rel = releases[0];
  const asset = rel.assets.find((a) => a.name === 'manifest.json');
  const manifest = await (await get(asset.url, 'application/octet-stream')).json();
  if (!manifest.Identifier || !manifest.Installer?.URL) throw new Error(`manifest.json of ${rel.tag_name} is incomplete`);
  manifests.push(manifest);
  console.log(`plugin repository: ${manifest.Name} ${rel.tag_name}${rel.prerelease ? ' (pre-release)' : ''}`);
} else console.log('plugin repository: no release with manifest.json yet (empty list)');

mkdirSync(dirname(out), { recursive: true });
writeFileSync(out, JSON.stringify(manifests, null, 2) + '\n');
