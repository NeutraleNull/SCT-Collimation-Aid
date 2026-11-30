// Builds the N.I.N.A. plugin manifest (format of github.com/isbeorn/nina.plugin.manifests) for a release.
// Metadata is read from nina/src/CollimationSCT.Plugin/Properties/AssemblyInfo.cs, so it is defined once.
// Usage: node .github/scripts/make-manifest.mjs --version 1.2.3 --zip path.zip --url <download url> --repo <repo url>
import { readFileSync } from 'node:fs';
import { createHash } from 'node:crypto';

const args = Object.fromEntries(process.argv.slice(2).reduce((acc, a, i, all) => (a.startsWith('--') ? [...acc, [a.slice(2), all[i + 1]]] : acc), []));
for (const k of ['version', 'zip', 'url', 'repo']) if (!args[k]) { console.error(`missing --${k}`); process.exit(1); }

const info = readFileSync(new URL('../../nina/src/CollimationSCT.Plugin/Properties/AssemblyInfo.cs', import.meta.url), 'utf8');
// [assembly: Name("value")] or [assembly: AssemblyMetadata("Key", "value")] / verbatim @"..." strings
const unquote = (raw) => (raw.startsWith('@') ? raw.slice(2, -1).replace(/""/g, '"') : JSON.parse(raw));
const attr = (name) => { const m = info.match(new RegExp(`\\[assembly: ${name}\\((@"(?:[^"]|"")*"|"(?:[^"\\\\]|\\\\.)*")\\)\\]`)); return m ? unquote(m[1]) : ''; };
const meta = (key) => { const m = info.match(new RegExp(`AssemblyMetadata\\("${key}",\\s*(@"(?:[^"]|"")*"|"(?:[^"\\\\]|\\\\.)*")\\)`)); return m ? unquote(m[1]) : ''; };
const ver = (s) => { const [Major = '0', Minor = '0', Patch = '0', Build = '0'] = s.split('.'); return { Major, Minor, Patch, Build }; };

const sha256 = createHash('sha256').update(readFileSync(args.zip)).digest('hex');
const manifest = {
  Name: attr('AssemblyTitle'),
  Identifier: attr('Guid'),
  Version: ver(`${args.version}.0`),
  Author: attr('AssemblyCompany'),
  Homepage: meta('Homepage') || args.repo,
  Repository: meta('Repository') || args.repo,
  License: meta('License'),
  LicenseURL: meta('LicenseURL'),
  ChangelogURL: `${args.repo}/releases/tag/v${args.version}`,
  Tags: meta('Tags').split(',').map((t) => t.trim()).filter(Boolean),
  MinimumApplicationVersion: ver(meta('MinimumApplicationVersion')),
  Descriptions: {
    ShortDescription: attr('AssemblyDescription'),
    LongDescription: meta('LongDescription'),
    FeaturedImageURL: '',
    ScreenshotURL: '',
    AltScreenshotURL: '',
  },
  Installer: { URL: args.url, Type: 'ARCHIVE', Checksum: sha256, ChecksumType: 'SHA256' },
};
for (const [k, v] of Object.entries({ Name: manifest.Name, Identifier: manifest.Identifier, License: manifest.License })) {
  if (!v) { console.error(`manifest field ${k} is empty - check AssemblyInfo.cs`); process.exit(1); }
}
process.stdout.write(JSON.stringify(manifest, null, 2) + '\n');
