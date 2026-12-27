import { createCipheriv, createDecipheriv, createHash, createHmac, hkdfSync, randomBytes } from 'node:crypto';

/**
 * Every person has a random key that encrypts all they save. Those keys are in the database, locked with the master key, which is
 * not. So a copy of the database can't be read. Each piece is tied to its place: moving it to another person or item breaks it.
 */
export function openVault(master) {
  const key = Buffer.from(master ?? '', 'base64');
  if (key.length !== 32) throw new Error('MASTER_KEY must be 32 bytes in base64');
  const derive = what => Buffer.from(hkdfSync('sha256', key, '', `myapps ${what}`, 32));
  const locks = derive('locks'), names = derive('names');
  return {
    newKey: userId => { const k = randomBytes(32); return { key: k, locked: seal(locks, `key|${userId}`, k) }; },
    unlock: (userId, locked) => open(locks, `key|${userId}`, locked),
    /** Finds a person or device again without keeping the value itself. */
    hash: (kind, value) => createHmac('sha256', names).update(`${kind}|${value}`).digest(),
  };
}

export function seal(key, place, data) {
  const iv = randomBytes(12), c = createCipheriv('aes-256-gcm', key, iv); c.setAAD(Buffer.from(place));
  const out = Buffer.concat([c.update(data), c.final()]);
  return Buffer.concat([Buffer.from([1]), iv, c.getAuthTag(), out]);
}
export function open(key, place, sealed) {
  if (sealed[0] !== 1 || sealed.length < 29) throw new Error('Unknown kind of encrypted data');
  const d = createDecipheriv('aes-256-gcm', key, sealed.subarray(1, 13), { authTagLength: 16 }); d.setAAD(Buffer.from(place)); d.setAuthTag(sealed.subarray(13, 29));
  return Buffer.concat([d.update(sealed.subarray(29)), d.final()]);
}
export const newId = () => randomBytes(16).toString('hex');
export const newToken = () => `ma_${randomBytes(32).toString('base64url')}`;
export const hashToken = t => createHash('sha256').update(t).digest();
