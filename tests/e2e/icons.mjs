// Draws the icons of the standalone TapSale from branding/icon.svg (tile) and branding/icon-bleed.svg (without a border), as Matthix.Apps docs/ICONS.md says.
//   node icons.mjs
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { launch } from './browser.mjs';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
const read = name => fs.readFileSync(path.join(root, 'branding', name), 'utf8').replace(/\r\n/g, '\n');
const www = path.join(root, 'src/TapSale/wwwroot'), img = path.join(www, 'img'), logo = path.join(img, 'logo');
fs.mkdirSync(logo, { recursive: true });

const tile = read('icon.svg'), bleed = read('icon-bleed.svg');
fs.writeFileSync(path.join(www, 'favicon.svg'), tile);
fs.writeFileSync(path.join(logo, 'tapsale-favicon.svg'), tile);
fs.writeFileSync(path.join(logo, 'tapsale-mark.svg'), tile);
fs.writeFileSync(path.join(logo, 'tapsale-maskable.svg'), bleed);

// the word mark: the mark and the name, one for light and one for dark surfaces
const inner = tile.replace(/^[\s\S]*?<defs>/, '<defs>').replace(/<\/svg>\s*$/, '').replace(/id="(tile|paper|lift)"/g, 'id="mk-$1"').replace(/url\(#(tile|paper|lift)\)/g, 'url(#mk-$1)');
for (const [name, ink, accent] of [['tapsale-logo', '#1F1E1B', '#167D6D'], ['tapsale-logo-dark', '#F3F2EE', '#7FCBBB']]) {
  fs.writeFileSync(path.join(logo, name + '.svg'), `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 150 40" width="150" height="40" role="img" aria-label="TapSale">
  <svg x="2" y="2" width="36" height="36" viewBox="16 16 224 224">
    ${inner.trim()}
  </svg>
  <text x="48" y="28.5" font-family="'Segoe UI','Helvetica Neue',Arial,sans-serif" font-size="22" font-weight="700" letter-spacing="-0.4" fill="${ink}">Tap<tspan fill="${accent}">Sale</tspan></text>
</svg>
`);
}
fs.writeFileSync(path.join(logo, 'tapsale-mono.svg'), `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64" role="img" aria-label="TapSale" fill="currentColor">
  <path fill-rule="evenodd" d="M22 8h20a3 3 0 0 1 3 3v13h2a4 4 0 0 1 4 3.200l5 24A4 4 0 0 1 52 56H12a4 4 0 0 1-4-4.800l5-24A4 4 0 0 1 17 24h2V11a3 3 0 0 1 3-3zM20 30h24v7H20zM20 42h5v5h-5zM29.500 42h5v5h-5zM39 42h5v5h-5z"/>
</svg>
`);

const browser = await launch();
for (const [svg, size, file] of [[tile, 32, 'favicon-32.png'], [tile, 192, 'icon-192.png'], [tile, 512, 'icon-512.png'], [bleed, 512, 'icon-maskable-512.png'], [bleed, 180, 'apple-touch-icon.png']]) {
  const page = await browser.newPage({ viewport: { width: size, height: size } });
  await page.setContent(`<style>html,body{margin:0;background:transparent}svg{display:block;width:${size}px;height:${size}px}</style>${svg}`);
  await page.screenshot({ path: path.join(img, file), omitBackground: svg === tile });
  await page.close();
}
await browser.close();
console.log('icons drawn');
