// The phone page when the laptop doesn't answer, answers late, or can't show its screen.
import { createRequire } from "node:module";
const { chromium, devices } = createRequire(import.meta.url)("playwright");
import * as P from "../public/protocol.js";

const relay = process.argv[2] || "http://localhost:8787";
const laptopId = P.b64url(P.randomBytes(16));
const secret = P.randomBytes(32);
const key = await P.importKey(secret);
const ws = new WebSocket(`${relay.replace(/^http/, "ws")}/room/${await P.roomId(laptopId)}?role=laptop`);
ws.binaryType = "arraybuffer";
let answering = false;
let hellos = 0;
ws.onmessage = async (event) => {
  const message = new Uint8Array(event.data);
  const opened = await P.open(key, message, P.TO_LAPTOP);
  if (opened?.type !== P.TYPE_JSON || P.parseJson(opened.payload).t !== "hello") return;
  hellos += 1;
  if (!answering) return;
  const session = P.randomBytes(8);
  const say = async (seq, json) => ws.send(await P.seal(key, P.phoneIdOf(message), P.TO_PHONE, P.TYPE_JSON, session, seq, P.jsonPayload(json)));
  await say(1, { t: "welcome", name: "Mac", os: "mac", width: 100, height: 100 });
  await say(2, { t: "error", message: "Allow Screen Recording" });
};
await new Promise((resolve) => { ws.onopen = resolve; });

const browser = await chromium.launch();
const page = await (await browser.newContext({ ...devices["iPhone 13"] })).newPage();
await page.goto(`${relay}/#pair=${laptopId}.${P.b64url(secret)}.TWFj`);
const shows = (text) => page.waitForFunction((t) => document.getElementById("screen-message").textContent.includes(t), text, { timeout: 15000 });
await shows("doesn't accept this phone");
answering = true;
await shows("Allow Screen Recording");
const before = hellos;
await page.waitForTimeout(3500);
if (hellos !== before) throw new Error("still greeting after the welcome");
console.log("PASS stall,", hellos, "greetings");
await browser.close();
process.exit(0);
