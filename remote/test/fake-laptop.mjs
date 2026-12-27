// A stand-in laptop for tests: speaks the protocol, sends a screen picture, serves a fake
// folder and records what the phone asks for.
import * as P from "../public/protocol.js";
import { readFileSync } from "node:fs";

export async function fakeLaptop({ relay, laptopId, secret, jpeg }) {
  const key = await P.importKey(secret);
  const room = await P.roomId(laptopId);
  const events = [];
  let phoneId = null;
  let session = P.randomBytes(8);
  let seq = 0;
  let lastSeq = 0;
  let screenOn = false;
  let waitingAck = false;
  const uploads = new Map();
  const ws = new WebSocket(`${relay.replace("http", "ws")}/room/${room}?role=laptop`);
  ws.binaryType = "arraybuffer";

  const send = async (type, payload) => {
    seq += 1;
    ws.send(await P.seal(key, phoneId, P.TO_PHONE, type, session, seq, payload));
  };
  const json = (o) => send(P.TYPE_JSON, P.jsonPayload(o));
  const frame = async () => {
    if (!screenOn || waitingAck) return;
    waitingAck = true;
    await send(P.TYPE_FRAME, jpeg);
  };

  ws.onmessage = async (event) => {
    if (typeof event.data === "string") return;
    const message = new Uint8Array(event.data);
    const opened = await P.open(key, message, P.TO_LAPTOP);
    if (!opened) return events.push({ t: "rejected" });
    if (opened.type === P.TYPE_CHUNK) {
      const c = P.parseChunk(opened.payload);
      const u = uploads.get(c.id);
      u.received += c.data.length;
      await json({ t: "fack", id: c.id, offset: u.received });
      return;
    }
    const m = P.parseJson(opened.payload);
    if (m.t === "hello") {
      phoneId = P.phoneIdOf(message);
      session = P.randomBytes(8);
      seq = 0;
      lastSeq = opened.seq;
      events.push(m);
      await json({ t: "welcome", name: "Test Laptop", os: "windows", width: 1920, height: 1080 });
      return;
    }
    if (!P.sameBytes(opened.session, session) || opened.seq <= lastSeq) return events.push({ t: "replayed" });
    lastSeq = opened.seq;
    events.push(m);
    if (m.t === "screen") { screenOn = m.on; waitingAck = false; frame(); }
    if (m.t === "ack") { waitingAck = false; setTimeout(frame, 200); }
    if (m.t === "ls") {
      await json({ t: "ls", path: m.path || "/home/test", parent: m.path ? "/home/test" : null,
        items: m.path ? [{ name: "notes.txt", dir: false, size: 11, modified: 0 }]
                      : [{ name: "Documents", dir: true, size: 0, modified: 0 }] });
    }
    if (m.t === "get") {
      await json({ t: "file", id: m.id, name: "notes.txt", size: 11 });
      await send(P.TYPE_CHUNK, P.chunkPayload(m.id, 0, new TextEncoder().encode("hello world")));
      await json({ t: "done", id: m.id });
    }
    if (m.t === "put") uploads.set(m.id, { name: m.name, received: 0 });
    if (m.t === "done" && uploads.has(m.id)) {
      events.push({ t: "uploaded", bytes: uploads.get(m.id).received });
      await json({ t: "saved", id: m.id, name: uploads.get(m.id).name });
    }
  };
  await new Promise((resolve) => (ws.onopen = resolve));
  return { events, close: () => ws.close() };
}
