import { createPublicKey, verify } from 'node:crypto';
import { Refused, need } from './refused.js';

const KEYS = 'https://www.googleapis.com/oauth2/v3/certs', TOKENS = 'https://oauth2.googleapis.com/token';

/** Checks who somebody is. `clients` has the ids of web (which Android's answers are made for) and windows, and the Windows secret. */
export function openGoogle({ web, windows, windowsSecret }, ask = fetch) {
  let keys = new Map(), until = 0, asked = 0;
  async function keyOf(kid) {
    // Google changes its keys now and then. An unknown one is worth one new look a minute, not one for every made-up token.
    if (Date.now() > until || (!keys.has(kid) && Date.now() - asked > 60000)) {
      asked = Date.now(); const r = await ask(KEYS, { signal: AbortSignal.timeout(10000) }); if (!r.ok) throw new Error(`Google keys: ${r.status}`);
      keys = new Map((await r.json()).keys.map(k => [k.kid, createPublicKey({ key: k, format: 'jwk' })]));
      until = Date.now() + 1000 * Math.min(86400, Number(/max-age=(\d+)/.exec(r.headers.get('cache-control') ?? '')?.[1] ?? 3600));
    }
    return keys.get(kid);
  }
  async function check(token, audience, nonce) {
    const bad = () => new Refused(401, 'Google sign-in was not accepted'), parts = String(token).split('.');
    let head, body; try { if (parts.length !== 3) throw 0; [head, body] = parts.slice(0, 2).map(p => JSON.parse(Buffer.from(p, 'base64url'))); } catch { throw bad(); }
    const key = head?.alg === 'RS256' && typeof head.kid === 'string' && await keyOf(head.kid);
    if (!key || !verify('RSA-SHA256', Buffer.from(`${parts[0]}.${parts[1]}`), key, Buffer.from(parts[2], 'base64url'))) throw bad();
    const now = Date.now() / 1000;
    if (!['https://accounts.google.com', 'accounts.google.com'].includes(body.iss) || body.aud !== audience || !(body.exp > now - 60) || !(body.iat < now + 300)) throw bad();
    if (nonce !== undefined && body.nonce !== nonce) throw bad();
    if (typeof body.sub !== 'string' || !body.sub) throw bad();
    return { sub: body.sub, email: body.email_verified ? String(body.email ?? '').slice(0, 254) : '', name: String(body.name ?? '').slice(0, 100) };
  }
  return {
    /** Android: the system's Google sheet gives the app a token made for our server. */
    fromToken: (token, nonce) => check(token, web, nonce),
    /** Windows: the browser gives the app a code. It is traded here, so the secret never leaves the server. */
    async fromCode(code, verifier, redirectUri) {
      const r = await ask(TOKENS, { method: 'POST', signal: AbortSignal.timeout(10000), body: new URLSearchParams({ grant_type: 'authorization_code', code, code_verifier: verifier, redirect_uri: redirectUri, client_id: windows, client_secret: windowsSecret }) });
      if (r.status >= 500) throw new Error(`Google tokens: ${r.status}`);
      need(r.ok, 'Google sign-in was not accepted', 401);
      return check((await r.json()).id_token, windows);
    },
  };
}
