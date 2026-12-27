import { constants, createCipheriv, createDecipheriv, createHash, createHmac, createPrivateKey, createPublicKey, generateKeyPairSync, privateDecrypt, publicEncrypt, randomBytes, timingSafeEqual } from 'node:crypto';

// How a phone and a PC lock questions and answers for each other: docs/ai.md, "The lock". The server never does this and has none of it.
// This is the example the C# and Kotlin versions are checked against, with docs/ai-vectors.json.
const oaep = { padding: constants.RSA_PKCS1_OAEP_PADDING, oaepHash: 'sha256' }, WRAPPED = 384;
const mac = (key, ...parts) => { const h = createHmac('sha256', key); for (const p of parts) h.update(p); return h.digest(); };
const place = (what, { id, app, pc }) => `myapps-ai 1\n${what}\n${id}\n${app}\n${pc}\n`;

export function newPcKey() { const k = generateKeyPairSync('rsa', { modulusLength: 3072 }); return { secret: k.privateKey, key: Buffer.from(k.publicKey.export({ format: 'jwk' }).n, 'base64url').toString('base64') }; }
export const secretFrom = pkcs8 => createPrivateKey({ key: Buffer.from(pkcs8, 'base64'), format: 'der', type: 'pkcs8' });
/** Six groups of four digits that a person can compare. */
export function codeOf(key) { const h = createHash('sha256').update('myapps ai pc key 1\n').update(Buffer.from(key, 'base64')).digest(); return [0, 2, 4, 6, 8, 10].map(i => String(h.readUInt16BE(i) % 10000).padStart(4, '0')).join(' '); }

function lock(what, k, where, head, text, iv) {
  const c = createCipheriv('aes-256-cbc', mac(k, `${what} encrypt`), iv), all = Buffer.concat([head, iv, c.update(text), c.final()]);
  return Buffer.concat([all, mac(mac(k, `${what} mac`), place(what, where), all)]).toString('base64');
}
function unlock(what, k, where, all, head) {
  const end = all.length - 32; if (!timingSafeEqual(all.subarray(end), mac(mac(k, `${what} mac`), place(what, where), all.subarray(0, end)))) throw new Error('unreadable');
  const d = createDecipheriv('aes-256-cbc', mac(k, `${what} encrypt`), all.subarray(head, head + 16)); return Buffer.concat([d.update(all.subarray(head + 16, end)), d.final()]).toString();
}
const sizeOk = (b, head) => { if (b[0] !== 1 || b.length < head + 16 + 16 + 32 || (b.length - head - 48) % 16) throw new Error('unreadable'); return b; };

/** On the phone. Keep `k`: it opens the answer. */
export function lockQuestion(pcKey, where, text, k = randomBytes(32), iv = randomBytes(16)) {
  const key = createPublicKey({ format: 'jwk', key: { kty: 'RSA', n: Buffer.from(pcKey, 'base64').toString('base64url'), e: 'AQAB' } });
  return { k, box: lock('question', k, where, Buffer.concat([Buffer.from([1]), publicEncrypt({ key, ...oaep }, k)]), text, iv) };
}
/** On the PC. */
export function openQuestion(secret, where, box) { const b = sizeOk(Buffer.from(box, 'base64'), 1 + WRAPPED), k = privateDecrypt({ key: secret, ...oaep }, b.subarray(1, 1 + WRAPPED)); return { k, text: unlock('question', k, where, b, 1 + WRAPPED) }; }
export const lockAnswer = (k, where, text, iv = randomBytes(16)) => lock('answer', k, where, Buffer.from([1]), text, iv);
export const openAnswer = (k, where, box) => unlock('answer', k, where, sizeOk(Buffer.from(box, 'base64'), 1), 1);
