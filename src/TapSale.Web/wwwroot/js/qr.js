/* A QR code (ISO/IEC 18004) of a text: the port of TapSale.Domain QrCode for the till, which draws a receipt also without a network. Bytes in UTF-8, error correction M, the
   smallest version. It passes the same cases (src/TapSale.Domain/Fixtures/qr.json; tests/e2e/receipt.test.mjs).
   TapSaleQr.of(text) → { version, size, dark(x, y) }, TapSaleQr.path(code) → the path of an SVG with four light modules around (viewBox 0 0 size+8 size+8). */
(root => {
  'use strict';

  // codewords of error correction per block, and blocks, at level M, by version
  const ECC = [0, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26, 26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28];
  const BLOCKS = [0, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49];
  const MASKS = [
    (x, y) => (x + y) % 2 === 0, (x, y) => y % 2 === 0, x => x % 3 === 0, (x, y) => (x + y) % 3 === 0, (x, y) => (Math.floor(x / 3) + Math.floor(y / 2)) % 2 === 0,
    (x, y) => (x * y) % 2 + (x * y) % 3 === 0, (x, y) => ((x * y) % 2 + (x * y) % 3) % 2 === 0, (x, y) => ((x + y) % 2 + (x * y) % 3) % 2 === 0,
  ];

  const lengthBits = version => (version < 10 ? 8 : 16);
  function rawModules(version) {
    let modules = (16 * version + 128) * version + 64;
    if (version >= 2) {
      const align = Math.floor(version / 7) + 2;
      modules -= (25 * align - 10) * align - 55;
      if (version >= 7) modules -= 36;
    }
    return modules;
  }
  const dataWords = version => Math.floor(rawModules(version) / 8) - ECC[version] * BLOCKS[version];

  function multiply(x, y) {
    let z = 0;
    for (let i = 7; i >= 0; i--) { z = (z << 1) ^ ((z >> 7) * 0x11D); z ^= ((y >> i) & 1) * x; }
    return z & 255;
  }

  function divisor(degree) {
    const result = new Uint8Array(degree);
    result[degree - 1] = 1;
    for (let i = 0, power = 1; i < degree; i++, power = multiply(power, 2)) {
      for (let j = 0; j < degree; j++) result[j] = multiply(result[j], power) ^ (j + 1 < degree ? result[j + 1] : 0);
    }
    return result;
  }

  function remainder(data, by) {
    const result = new Uint8Array(by.length);
    for (const b of data) {
      const factor = b ^ result[0];
      result.copyWithin(0, 1);
      result[result.length - 1] = 0;
      for (let i = 0; i < result.length; i++) result[i] ^= multiply(by[i], factor);
    }
    return result;
  }

  function interleave(data, version) {
    const count = BLOCKS[version], ecc = ECC[version], raw = Math.floor(rawModules(version) / 8);
    const shortBlocks = count - raw % count, shortLength = Math.floor(raw / count), by = divisor(ecc), blocks = [];
    for (let i = 0, at = 0; i < count; i++) {
      const length = shortLength - ecc + (i < shortBlocks ? 0 : 1), part = data.slice(at, at + length), block = new Uint8Array(shortLength + 1);
      block.set(part);
      block.set(remainder(part, by), block.length - ecc);
      blocks.push(block);
      at += length;
    }
    const result = [];
    // the place a short block does not have is left out
    for (let i = 0; i <= shortLength; i++) for (let j = 0; j < count; j++) if (i !== shortLength - ecc || j >= shortBlocks) result.push(blocks[j][i]);
    return result;
  }

  function of(text) {
    const data = new TextEncoder().encode(text);
    let version = 1;
    while (version <= 40 && 4 + lengthBits(version) + data.length * 8 > dataWords(version) * 8) version++;
    if (version > 40) throw new RangeError('Too long for a QR code.');

    const bits = [], append = (value, count) => { for (let i = count - 1; i >= 0; i--) bits.push((value >> i) & 1); };
    append(4, 4); append(data.length, lengthBits(version));
    for (const b of data) append(b, 8);
    const capacity = dataWords(version) * 8;
    append(0, Math.min(4, capacity - bits.length));
    append(0, (8 - bits.length % 8) % 8);
    for (let pad = 0xEC; bits.length < capacity; pad ^= 0xEC ^ 0x11) append(pad, 8);
    const words = new Uint8Array(bits.length / 8);
    bits.forEach((bit, i) => { words[i >> 3] |= bit << (7 - (i & 7)); });

    const size = version * 4 + 17, dark = new Uint8Array(size * size), fixed = new Uint8Array(size * size);
    const set = (x, y, on) => { dark[y * size + x] = on ? 1 : 0; fixed[y * size + x] = 1; };
    const ring = (x, y, radius, light) => {
      for (let dy = -radius; dy <= radius; dy++) for (let dx = -radius; dx <= radius; dx++) {
        if (x + dx >= 0 && x + dx < size && y + dy >= 0 && y + dy < size) set(x + dx, y + dy, !light.includes(Math.max(Math.abs(dx), Math.abs(dy))));
      }
    };

    /* level M (00) and the mask, twice */
    const format = mask => {
      let rest = mask;
      for (let i = 0; i < 10; i++) rest = (rest << 1) ^ ((rest >> 9) * 0x537);
      const value = ((mask << 10) | rest) ^ 0x5412, bit = i => (value >> i) & 1;
      for (let i = 0; i <= 5; i++) set(8, i, bit(i));
      set(8, 7, bit(6)); set(8, 8, bit(7)); set(7, 8, bit(8));
      for (let i = 9; i < 15; i++) set(14 - i, 8, bit(i));
      for (let i = 0; i < 8; i++) set(size - 1 - i, 8, bit(i));
      for (let i = 8; i < 15; i++) set(8, size - 15 + i, bit(i));
      set(8, size - 8, true);
    };

    for (let i = 0; i < size; i++) { set(6, i, i % 2 === 0); set(i, 6, i % 2 === 0); }
    ring(3, 3, 4, [2, 4]); ring(size - 4, 3, 4, [2, 4]); ring(3, size - 4, 4, [2, 4]);
    if (version > 1) {
      const count = Math.floor(version / 7) + 2, step = Math.floor((version * 8 + count * 3 + 5) / (count * 4 - 4)) * 2, at = [6];
      for (let i = count - 1; i >= 1; i--) at.splice(1, 0, size - 7 - (count - 1 - i) * step);
      at.forEach((x, i) => at.forEach((y, j) => { if (!((i === 0 && (j === 0 || j === count - 1)) || (i === count - 1 && j === 0))) ring(x, y, 2, [1]); }));
    }
    format(0);
    if (version >= 7) {
      let rest = version;
      for (let i = 0; i < 12; i++) rest = (rest << 1) ^ ((rest >> 11) * 0x1F25);
      const value = (version << 12) | rest;
      for (let i = 0; i < 18; i++) {
        const on = (value >> i) & 1, a = size - 11 + i % 3, b = Math.floor(i / 3);
        set(a, b, on); set(b, a, on);
      }
    }

    const all = interleave(words, version);
    for (let right = size - 1, i = 0; right >= 1; right -= 2) {
      if (right === 6) right = 5;
      for (let step = 0; step < size; step++) for (let j = 0; j < 2; j++) {
        const x = right - j, y = ((right + 1) & 2) === 0 ? size - 1 - step : step, at = y * size + x;
        if (!fixed[at] && i < all.length * 8) { dark[at] = (all[i >> 3] >> (7 - (i & 7))) & 1; i++; }
      }
    }

    const apply = mask => { for (let y = 0; y < size; y++) for (let x = 0; x < size; x++) if (!fixed[y * size + x] && MASKS[mask](x, y)) dark[y * size + x] ^= 1; };
    let best = 0, least = Infinity;
    for (let mask = 0; mask < 8; mask++) {
      apply(mask); format(mask);
      const value = penalty(dark, size);
      if (value < least) [best, least] = [mask, value];
      apply(mask); // back again
    }
    apply(best); format(best);
    return { version, size, dark: (x, y) => x >= 0 && y >= 0 && x < size && y < size && dark[y * size + x] === 1 };
  }

  /* patterns a reader stumbles over */
  function penalty(dark, size) {
    let result = 0;
    const finderLike = h => {
      const n = h[1], core = n > 0 && h[2] === n && h[3] === n * 3 && h[4] === n && h[5] === n;
      return (core && h[0] >= n * 4 && h[6] >= n ? 1 : 0) + (core && h[6] >= n * 4 && h[0] >= n ? 1 : 0);
    };
    const push = (length, history) => { history.unshift(history[0] === 0 ? length + size : length); history.pop(); }; // the light border before the first one
    for (let turn = 0; turn < 2; turn++) {
      const at = (line, i) => (turn === 0 ? dark[line * size + i] : dark[i * size + line]);
      for (let line = 0; line < size; line++) {
        let colour = 0, run = 0;
        const history = [0, 0, 0, 0, 0, 0, 0];
        for (let i = 0; i < size; i++) {
          if (at(line, i) === colour) { run++; result += run === 5 ? 3 : run > 5 ? 1 : 0; continue; }
          push(run, history);
          if (!colour) result += finderLike(history) * 40;
          colour = at(line, i); run = 1;
        }
        if (colour) { push(run, history); run = 0; }
        push(run + size, history);
        result += finderLike(history) * 40;
      }
    }
    let count = 0;
    for (let y = 0; y < size; y++) for (let x = 0; x < size; x++) {
      const here = dark[y * size + x];
      count += here;
      if (x + 1 < size && y + 1 < size && here === dark[y * size + x + 1] && here === dark[(y + 1) * size + x] && here === dark[(y + 1) * size + x + 1]) result += 3;
    }
    const total = size * size;
    return result + (Math.floor((Math.abs(count * 20 - total * 10) + total - 1) / total) - 1) * 10;
  }

  /* each run of dark modules of a row as one piece */
  function path(code) {
    let d = '';
    for (let y = 0; y < code.size; y++) for (let x = 0; x < code.size; x++) {
      if (!code.dark(x, y)) continue;
      const from = x;
      while (code.dark(x + 1, y)) x++;
      d += `M${from + 4} ${y + 4}h${x - from + 1}v1h-${x - from + 1}z`;
    }
    return d;
  }

  root.TapSaleQr = { of, path };
})(typeof window === 'undefined' ? globalThis : window);
