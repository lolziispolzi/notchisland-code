// End to end: relay (wrangler dev), fake laptop, and the phone page in a mobile browser.
import { createRequire } from "node:module";
const { chromium, devices } = createRequire(import.meta.url)("playwright");
import { fakeLaptop } from "./fake-laptop.mjs";
import * as P from "../public/protocol.js";
import { readFileSync, writeFileSync } from "node:fs";

const relay = process.argv[2] || "http://localhost:8787";
const shots = process.argv[3] || ".";
const laptopId = P.b64url(P.randomBytes(16));
const secret = P.randomBytes(32);
const jpeg = new Uint8Array(readFileSync(new URL("./screen.jpg", import.meta.url)));
const laptop = await fakeLaptop({ relay, laptopId, secret, jpeg });
const fail = (msg) => { console.error("FAIL:", msg, JSON.stringify(laptop.events)); process.exit(1); };
const until = async (check, what, ms = 8000) => {
  const end = Date.now() + ms;
  while (Date.now() < end) { if (check()) return; await new Promise((r) => setTimeout(r, 100)); }
  fail(what);
};

const browser = await chromium.launch();
const context = await browser.newContext({ ...devices["iPhone 13"], acceptDownloads: true });
const page = await context.newPage();
page.on("pageerror", (e) => fail("page error " + e.message));
const name = P.b64url(new TextEncoder().encode("Test Laptop"));
await page.goto(`${relay}/#pair=${laptopId}.${P.b64url(secret)}.${name}`);

await until(() => laptop.events.some((e) => e.t === "hello"), "hello");
await until(() => laptop.events.some((e) => e.t === "screen" && e.on), "screen on");
await page.waitForFunction(() => document.getElementById("screen").naturalWidth > 0, null, { timeout: 8000 });
await until(() => laptop.events.some((e) => e.t === "ack"), "frame ack");
await page.screenshot({ path: `${shots}/remote-screen.png` });

// Tap on the screen: a click at a point inside 0…1.
const box = await page.locator("#viewport").boundingBox();
await page.touchscreen.tap(box.x + box.width / 2, box.y + box.height / 2);
await until(() => laptop.events.some((e) => e.t === "pointer" && e.a === "click" && e.x > 0.3 && e.x < 0.7), "click");

// Keyboard
await page.click("#show-keyboard");
await page.locator("#typing").type("hi");
await until(() => laptop.events.filter((e) => e.t === "key" && e.text).map((e) => e.text).join("") === "hi", "typing");
await page.click('[data-key="escape"]');
await until(() => laptop.events.some((e) => e.t === "key" && e.key === "escape"), "escape key");
await page.click("#hide-keyboard");

// Remote tab
await page.click('.tabs [data-tab="remote"]');
await until(() => laptop.events.some((e) => e.t === "screen" && !e.on), "screen off on other tab");
await page.click('[data-media="playpause"]');
await until(() => laptop.events.some((e) => e.t === "media" && e.a === "playpause"), "media");
await page.screenshot({ path: `${shots}/remote-remote.png` });

// Files tab: list, open folder, download, upload
await page.click('.tabs [data-tab="files"]');
await page.getByText("Documents").click();
await page.getByText("notes.txt").waitFor();
await page.screenshot({ path: `${shots}/remote-files.png` });
await page.evaluate(() => { navigator.canShare = undefined; });
const download = page.waitForEvent("download");
await page.getByText("notes.txt").click();
const file = await download;
const path = await file.path();
if (readFileSync(path, "utf8") !== "hello world") fail("download content");
writeFileSync("/tmp/claude-upload-test.bin", Buffer.alloc(500_000, 7));
await page.setInputFiles("#upload", "/tmp/claude-upload-test.bin");
await until(() => laptop.events.some((e) => e.t === "uploaded" && e.bytes === 500_000), "upload");

if (laptop.events.some((e) => e.t === "rejected" || e.t === "replayed")) fail("rejected messages");
console.log("PASS", laptop.events.length, "events");
await browser.close();
laptop.close();
process.exit(0);
