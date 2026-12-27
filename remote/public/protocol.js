// NotchIsland Remote Access protocol, shared by the phone app and the tests. See PROTOCOL.md.

export const TYPE_JSON = 0;
export const TYPE_FRAME = 1;
export const TYPE_CHUNK = 2;
export const TO_LAPTOP = 1;
export const TO_PHONE = 2;

const encoder = new TextEncoder();
const decoder = new TextDecoder();

export function b64url(bytes) {
  let text = "";
  for (const byte of bytes) text += String.fromCharCode(byte);
  return btoa(text).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
}

export function fromB64url(text) {
  const base = text.replace(/-/g, "+").replace(/_/g, "/");
  const binary = atob(base + "===".slice((base.length + 3) % 4));
  return Uint8Array.from(binary, (c) => c.charCodeAt(0));
}

export function randomBytes(count) {
  return crypto.getRandomValues(new Uint8Array(count));
}

async function sha256(bytes) {
  return new Uint8Array(await crypto.subtle.digest("SHA-256", bytes));
}

/** The relay room for a laptop: base64url of the first 16 bytes of SHA-256("notchisland-room:" + laptopId). */
export async function roomId(laptopId) {
  return b64url((await sha256(encoder.encode("notchisland-room:" + laptopId))).slice(0, 16));
}

/** The AES-256-GCM key for a pairing secret (32 bytes). */
export async function importKey(secret) {
  const prefix = encoder.encode("notchisland-key:");
  const material = new Uint8Array(prefix.length + secret.length);
  material.set(prefix);
  material.set(secret, prefix.length);
  return crypto.subtle.importKey("raw", await sha256(material), "AES-GCM", false, ["encrypt", "decrypt"]);
}

function concat(...parts) {
  const total = parts.reduce((sum, p) => sum + p.length, 0);
  const result = new Uint8Array(total);
  let offset = 0;
  for (const part of parts) {
    result.set(part, offset);
    offset += part.length;
  }
  return result;
}

/** Encrypts one message: phoneId | nonce | AES-GCM(type | session | seq | payload). */
export async function seal(key, phoneId, direction, type, session, seq, payload) {
  const header = new Uint8Array(13);
  header[0] = type;
  header.set(session, 1);
  new DataView(header.buffer).setUint32(9, seq >>> 0);
  const nonce = randomBytes(12);
  const additional = concat(phoneId, Uint8Array.of(direction));
  const cipher = new Uint8Array(await crypto.subtle.encrypt({ name: "AES-GCM", iv: nonce, additionalData: additional },
    key, concat(header, payload)));
  return concat(phoneId, nonce, cipher);
}

/** Splits off the phoneId, to pick the key. */
export function phoneIdOf(message) {
  return message.slice(0, 16);
}

/** Decrypts one message, or returns null if it isn't for this key and direction. */
export async function open(key, message, direction) {
  if (message.length < 16 + 12 + 13 + 16) return null;
  const phoneId = message.slice(0, 16);
  const nonce = message.slice(16, 28);
  try {
    const plain = new Uint8Array(await crypto.subtle.decrypt(
      { name: "AES-GCM", iv: nonce, additionalData: concat(phoneId, Uint8Array.of(direction)) },
      key, message.slice(28)));
    return {
      type: plain[0],
      session: plain.slice(1, 9),
      seq: new DataView(plain.buffer, plain.byteOffset).getUint32(9),
      payload: plain.slice(13),
    };
  } catch {
    return null;
  }
}

export function jsonPayload(object) {
  return encoder.encode(JSON.stringify(object));
}

export function parseJson(payload) {
  return JSON.parse(decoder.decode(payload));
}

/** File chunk payload: transfer id (4) | offset (8) | data. */
export function chunkPayload(id, offset, data) {
  const header = new Uint8Array(12);
  const view = new DataView(header.buffer);
  view.setUint32(0, id);
  view.setBigUint64(4, BigInt(offset));
  return concat(header, data);
}

export function parseChunk(payload) {
  const view = new DataView(payload.buffer, payload.byteOffset);
  return { id: view.getUint32(0), offset: Number(view.getBigUint64(4)), data: payload.slice(12) };
}

export function sameBytes(a, b) {
  return a.length === b.length && a.every((value, i) => value === b[i]);
}

/** Reads a pairing link fragment: pair={laptopId}.{secret}.{name}. */
export function parsePairing(hash) {
  const match = /pair=([A-Za-z0-9_-]{22})\.([A-Za-z0-9_-]{43})\.([A-Za-z0-9_-]*)/.exec(hash);
  if (!match) return null;
  return { laptopId: match[1], secret: match[2], name: decoder.decode(fromB64url(match[3])) || "Laptop" };
}
