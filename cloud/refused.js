/** An answer the caller may see. `code` is for the SDK, `message` for people who read logs. */
export class Refused extends Error { constructor(status, message, code) { super(message); this.status = status; this.code = code; } }
export const need = (ok, message, status = 400, code) => { if (!ok) throw new Refused(status, message, code); };
