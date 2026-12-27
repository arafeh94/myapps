// node read-codes.cjs <folder of jsqr> <folder>: reads the codes that the app drew, with someone else's reader.
const fs = require('fs'), path = require('path'), jsqr = require(path.resolve(process.argv[2])), read = jsqr.default ?? jsqr;
let n = 0;
for (const f of fs.readdirSync(process.argv[3])) {
  const [text, ...rows] = fs.readFileSync(path.join(process.argv[3], f), 'utf8').replace(/^\uFEFF/, '').split('\n'), s = 4, w = (rows.length + 8) * s, d = new Uint8ClampedArray(w * w * 4).fill(255);
  rows.forEach((r, y) => [...r].forEach((c, x) => { if (c === '1') for (let j = 0; j < s; j++) for (let i = 0; i < s; i++) d.fill(0, (((y + 4) * s + j) * w + (x + 4) * s + i) * 4, (((y + 4) * s + j) * w + (x + 4) * s + i) * 4 + 3); }));
  const got = read(d, w, w); if (got?.data !== text) { console.error(`${f} (${rows.length}) reads "${got?.data}", not "${text}"`); process.exit(1); } n++;
}
console.log(`ok ${n} scan codes read back`);
