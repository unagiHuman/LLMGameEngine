import fs from 'node:fs';
import path from 'node:path';

if (process.argv.length !== 3) throw new Error('Usage: node make-sky.mjs <new-studio.hdr>');
const output = path.resolve(process.argv[2]);
const width = 128;
const height = 64;
const header = Buffer.from(`#?RADIANCE\nFORMAT=32-bit_rle_rgbe\n\n-Y ${height} +X ${width}\n`, 'ascii');
const pixels = Buffer.alloc(width * height * 4);

for (let y = 0; y < height; y++) {
    const up = Math.cos(Math.PI * (y + .5) / height);
    const sky = Math.max(up, 0);
    const ground = Math.max(-up, 0);
    for (let x = 0; x < width; x++) {
        const u = (x + .5) / width;
        const du = Math.min(Math.abs(u - .77), 1 - Math.abs(u - .77));
        const dv = (y + .5) / height - .28;
        const sun = 10 * Math.exp(-700 * (du * du + dv * dv));
        const red = .36 + .21 * sky + .05 * ground + sun;
        const green = .46 + .38 * sky - .19 * ground + .77 * sun;
        const blue = .63 + .63 * sky - .4 * ground + .47 * sun;
        const exponent = Math.floor(Math.log2(Math.max(red, green, blue))) + 1;
        const scale = 256 * 2 ** -exponent;
        const offset = (y * width + x) * 4;
        pixels.set([red * scale, green * scale, blue * scale, exponent + 128], offset);
    }
}

fs.mkdirSync(path.dirname(output), { recursive: true });
fs.writeFileSync(output, Buffer.concat([header, pixels]), { flag: 'wx' });
