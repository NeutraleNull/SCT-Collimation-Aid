// Tiny PNG writer (grayscale or RGB, 8 bit) for Node, using the built-in zlib.
import { deflateSync } from 'node:zlib';
import { writeFileSync } from 'node:fs';

const CRC = (() => {
  const t = new Uint32Array(256);
  for (let n = 0; n < 256; n++) { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; t[n] = c >>> 0; }
  return t;
})();
function crc32(buf) { let c = 0xffffffff; for (const b of buf) c = CRC[(c ^ b) & 0xff] ^ (c >>> 8); return (c ^ 0xffffffff) >>> 0; }
function chunk(type, data) {
  const len = Buffer.alloc(4); len.writeUInt32BE(data.length);
  const td = Buffer.concat([Buffer.from(type), data]);
  const crc = Buffer.alloc(4); crc.writeUInt32BE(crc32(td));
  return Buffer.concat([len, td, crc]);
}

export function writePNG(path, W, H, pixels, channels = 1) {
  const raw = Buffer.alloc((W * channels + 1) * H);
  for (let y = 0; y < H; y++) {
    raw[y * (W * channels + 1)] = 0;
    for (let x = 0; x < W * channels; x++) raw[y * (W * channels + 1) + 1 + x] = pixels[y * W * channels + x];
  }
  const ihdr = Buffer.alloc(13);
  ihdr.writeUInt32BE(W, 0); ihdr.writeUInt32BE(H, 4); ihdr[8] = 8; ihdr[9] = channels === 3 ? 2 : 0; ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = 0;
  const png = Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', ihdr), chunk('IDAT', deflateSync(raw)), chunk('IEND', Buffer.alloc(0))]);
  writeFileSync(path, png);
}

// Stretch a float image to 8 bit (asinh-ish stretch between lo and hi percentiles)
export function stretch(data, W, H, { lo = null, hi = null, gamma = 0.5 } = {}) {
  const sample = [];
  for (let i = 0; i < data.length; i += Math.max(1, Math.floor(data.length / 50000))) sample.push(data[i]);
  sample.sort((a, b) => a - b);
  const L = lo ?? sample[Math.floor(sample.length * 0.05)];
  const Hh = hi ?? sample[Math.floor(sample.length * 0.9995)];
  const out = new Uint8Array(W * H);
  for (let i = 0; i < W * H; i++) {
    const v = Math.max(0, Math.min(1, (data[i] - L) / (Hh - L)));
    out[i] = Math.round(255 * Math.pow(v, gamma));
  }
  return out;
}

export function crop(data, W, H, cx, cy, size) {
  const out = new Float32Array(size * size);
  const x0 = Math.round(cx - size / 2), y0 = Math.round(cy - size / 2);
  for (let y = 0; y < size; y++) for (let x = 0; x < size; x++) {
    const X = x0 + x, Y = y0 + y;
    out[y * size + x] = X >= 0 && Y >= 0 && X < W && Y < H ? data[Y * W + X] : 0;
  }
  return out;
}

// Mosaic of equally sized tiles (Uint8 grayscale) with a 2px gap
export function mosaic(tiles, size, cols, scale = 1) {
  const rows = Math.ceil(tiles.length / cols);
  const S = size * scale, g = 2;
  const W = cols * (S + g) + g, H = rows * (S + g) + g;
  const out = new Uint8Array(W * H).fill(40);
  tiles.forEach((t, k) => {
    const ox = g + (k % cols) * (S + g), oy = g + Math.floor(k / cols) * (S + g);
    for (let y = 0; y < S; y++) for (let x = 0; x < S; x++) out[(oy + y) * W + ox + x] = t[Math.floor(y / scale) * size + Math.floor(x / scale)];
  });
  return { W, H, data: out };
}
