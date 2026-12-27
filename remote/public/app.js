// NotchIsland Remote: use a paired Mac or Windows laptop from this phone.
import * as P from "./protocol.js";

const $ = (id) => document.getElementById(id);
const STORE = "notchisland.laptops";
const CHUNK = 192 * 1024;
const WINDOW = 4;

// MARK: - Paired laptops

function loadLaptops() {
  try { return JSON.parse(localStorage.getItem(STORE)) || []; } catch { return []; }
}

function saveLaptops(list) {
  try { localStorage.setItem(STORE, JSON.stringify(list)); } catch {}
}

function toast(text, ms = 3500) {
  const el = $("toast");
  el.textContent = text;
  el.classList.remove("hidden");
  clearTimeout(toast.timer);
  toast.timer = setTimeout(() => el.classList.add("hidden"), ms);
}

function renderHome() {
  const list = loadLaptops();
  const box = $("laptops");
  box.innerHTML = "";
  for (const laptop of list) {
    const row = document.createElement("div");
    row.className = "laptop";
    const name = document.createElement("span");
    name.className = "name";
    name.textContent = laptop.name;
    const connect = document.createElement("button");
    connect.textContent = "Connect";
    connect.className = "active";
    connect.onclick = () => startSession(laptop);
    const remove = document.createElement("button");
    remove.className = "remove";
    remove.textContent = "Remove";
    remove.onclick = () => {
      if (!confirm(`Remove ${laptop.name} from this phone?`)) return;
      saveLaptops(loadLaptops().filter((l) => l.laptopId !== laptop.laptopId));
      renderHome();
    };
    row.append(name, connect, remove);
    box.append(row);
  }
  $("empty").classList.toggle("hidden", list.length > 0);
  const standalone = window.matchMedia("(display-mode: standalone)").matches || navigator.standalone;
  // On iPhone and iPad a Home Screen app can't see what was paired in Safari.
  const apple = /iPhone|iPad/.test(navigator.userAgent) || (/Mac/.test(navigator.userAgent) && navigator.maxTouchPoints > 1);
  if (apple) $("install-hint").textContent = standalone
    ? "Paired in Safari? iPhone keeps that separate from this Home Screen app. Open this page in Safari instead."
    : "Tip: bookmark this page in Safari to come back to it.";
  else $("install-hint").textContent = standalone ? "" : "Tip: add this page to your Home Screen (Share › Add to Home Screen) to open it like an app.";
}

function handlePairingLink() {
  const pairing = P.parsePairing(location.hash);
  if (!pairing) return;
  history.replaceState(null, "", location.pathname);
  const list = loadLaptops().filter((l) => l.laptopId !== pairing.laptopId);
  const laptop = { ...pairing, phoneId: P.b64url(P.randomBytes(16)) };
  list.unshift(laptop);
  saveLaptops(list);
  toast(`Paired with ${pairing.name}. Connecting…`);
  startSession(laptop);
}

function phoneName() {
  const ua = navigator.userAgent;
  if (/iPhone/.test(ua)) return "iPhone";
  if (/iPad/.test(ua)) return "iPad";
  if (/Android/.test(ua)) return "Android phone";
  return "Phone";
}

// MARK: - Connection

class Connection {
  constructor(laptop, handlers) {
    this.laptop = laptop;
    this.handlers = handlers;
    this.phoneId = P.fromB64url(laptop.phoneId);
    this.session = new Uint8Array(8);
    this.seq = 0;
    this.lastSeq = 0;
    this.closed = false;
    this.retry = 1000;
  }

  async start() {
    this.key = await P.importKey(P.fromB64url(this.laptop.secret));
    this.room = await P.roomId(this.laptop.laptopId);
    this.open();
  }

  open() {
    if (this.closed) return;
    const url = `${location.protocol === "https:" ? "wss" : "ws"}://${location.host}/room/${this.room}?role=phone`;
    const ws = new WebSocket(url);
    ws.binaryType = "arraybuffer";
    this.ws = ws;
    this.welcomed = false;
    ws.onmessage = (event) => this.receive(event.data);
    ws.onopen = () => { this.retry = 1000; };
    ws.onclose = () => {
      clearInterval(this.greeting);
      this.handlers.state("Reconnecting…", false);
      if (!this.closed) setTimeout(() => this.open(), this.retry);
      this.retry = Math.min(this.retry * 2, 15000);
    };
  }

  close() {
    this.closed = true;
    clearInterval(this.ping);
    clearInterval(this.greeting);
    try { this.sendJson({ t: "bye" }); } catch {}
    this.ws?.close();
  }

  /** Greets the laptop until it answers: one greeting can be lost while the laptop wakes up. */
  greet() {
    clearInterval(this.greeting);
    let tries = 0;
    this.hello();
    this.greeting = setInterval(() => {
      if (this.closed || this.welcomed) return clearInterval(this.greeting);
      tries += 1;
      if (tries >= 3) this.handlers.state("No answer", false);
      this.hello();
    }, 3000);
  }

  hello() {
    this.session = new Uint8Array(8);
    this.seq = 0;
    this.lastSeq = 0;
    this.sendJson({ t: "hello", name: phoneName() });
  }

  async send(type, payload) {
    if (this.ws?.readyState !== WebSocket.OPEN) return false;
    this.seq += 1;
    const message = await P.seal(this.key, this.phoneId, P.TO_LAPTOP, type, this.session, this.seq, payload);
    this.ws.send(message);
    return true;
  }

  sendJson(object) {
    return this.send(P.TYPE_JSON, P.jsonPayload(object));
  }

  sendChunk(id, offset, data) {
    return this.send(P.TYPE_CHUNK, P.chunkPayload(id, offset, data));
  }

  /** Bytes waiting to go out: used to pace uploads. */
  get buffered() {
    return this.ws?.bufferedAmount || 0;
  }

  async receive(data) {
    if (typeof data === "string") {
      const note = JSON.parse(data);
      if (note.type === "laptop") {
        if (note.online) {
          this.handlers.state("Connecting…", false);
          this.welcomed = false;
          this.greet();
        } else {
          this.welcomed = false;
          clearInterval(this.greeting);
          this.handlers.state("Laptop is offline", false);
        }
      }
      return;
    }
    const message = new Uint8Array(data);
    if (!P.sameBytes(P.phoneIdOf(message), this.phoneId)) return;
    const opened = await P.open(this.key, message, P.TO_PHONE);
    if (!opened) return;
    if (opened.type === P.TYPE_JSON) {
      const json = P.parseJson(opened.payload);
      if (json.t === "welcome") {
        this.session = opened.session;
        this.lastSeq = opened.seq;
        this.welcomed = true;
        clearInterval(this.greeting);
        // Tell the laptop this phone is still here, so it knows when it's gone.
        clearInterval(this.ping);
        this.ping = setInterval(() => { if (this.welcomed) this.sendJson({ t: "ping" }); }, 15000);
        this.handlers.state("Connected", true);
        this.handlers.json(json);
        return;
      }
      if (!this.accept(opened)) return;
      this.handlers.json(json);
    } else if (this.accept(opened)) {
      if (opened.type === P.TYPE_FRAME) this.handlers.frame(opened.payload);
      else if (opened.type === P.TYPE_CHUNK) this.handlers.chunk(P.parseChunk(opened.payload));
    }
  }

  accept(opened) {
    if (!this.welcomed || !P.sameBytes(opened.session, this.session) || opened.seq <= this.lastSeq) return false;
    this.lastSeq = opened.seq;
    return true;
  }
}

// MARK: - Session

let conn = null;
let screenInfo = { width: 0, height: 0 };
let tab = "screen";

function show(id) {
  for (const page of document.querySelectorAll(".page")) page.classList.toggle("hidden", page.id !== id);
}

const MESSAGES = {
  "Connected": "Starting the screen…",
  "Laptop is offline": "Your laptop isn't connected. Make sure it's on, awake and online, with Remote Access turned on in NotchIsland.",
  "No answer": "Your laptop is online but doesn't accept this phone. In NotchIsland on the laptop, open Settings › Remote Access (Remote on a Mac), click Pair a Phone and scan the new code.",
};

function startSession(laptop) {
  conn?.close();
  $("laptop-name").textContent = laptop.name;
  show("session");
  selectTab("screen");
  frameView.reset();
  $("screen-message").textContent = "Connecting…";
  $("screen-message").classList.remove("hidden");
  conn = new Connection(laptop, {
    state(text, online) {
      $("state").textContent = text;
      $("state").classList.toggle("online", online);
      $("screen-message").textContent = MESSAGES[text] || text;
      if (!online) $("screen-message").classList.remove("hidden");
    },
    json: handleJson,
    frame: (jpeg) => frameView.show(jpeg),
    chunk: (chunk) => files.receive(chunk),
  });
  conn.start();
}

function endSession() {
  conn?.close();
  conn = null;
  show("home");
  renderHome();
}

function handleJson(message) {
  switch (message.t) {
    case "welcome":
      screenInfo = { width: message.width, height: message.height };
      $("laptop-name").textContent = message.name;
      updateScreenStream();
      if (tab === "files") files.list(files.path);
      break;
    case "ls": files.render(message); break;
    case "file": files.begin(message); break;
    case "done": files.finish(message); break;
    case "fack": files.acked(message); break;
    case "saved": toast(`Saved ${message.name} in the laptop's Downloads folder.`); break;
    case "error":
      toast(message.message, 5000);
      // Before the first picture, the error is usually why there isn't one: keep it on screen.
      if (!$("screen").getAttribute("src")) $("screen-message").textContent = message.message;
      break;
  }
}

function selectTab(name) {
  tab = name;
  for (const button of document.querySelectorAll(".tabs button")) button.classList.toggle("active", button.dataset.tab === name);
  for (const el of document.querySelectorAll(".tab")) el.classList.toggle("hidden", el.id !== `tab-${name}`);
  updateScreenStream();
  if (name === "files" && conn?.welcomed && !files.loaded) files.list("");
}

function updateScreenStream() {
  if (!conn?.welcomed) return;
  const on = tab === "screen" && document.visibilityState === "visible";
  const maxWidth = Math.round(Math.min(2400, Math.max(screen.width, screen.height) * (window.devicePixelRatio || 2) * 1.2));
  conn.sendJson({ t: "screen", on, maxWidth, quality: 0.6 });
}

document.addEventListener("visibilitychange", updateScreenStream);

// MARK: - Screen view

const frameView = {
  zoom: 1,
  panX: 0,
  panY: 0,
  url: null,

  reset() {
    this.zoom = 1;
    this.panX = 0;
    this.panY = 0;
    $("screen").removeAttribute("src");
  },

  show(jpeg) {
    const img = $("screen");
    const url = URL.createObjectURL(new Blob([jpeg], { type: "image/jpeg" }));
    img.onload = () => {
      if (this.url) URL.revokeObjectURL(this.url);
      this.url = url;
      $("screen-message").classList.add("hidden");
      this.layout();
      conn?.sendJson({ t: "ack" });
    };
    img.onerror = () => conn?.sendJson({ t: "ack" });
    img.src = url;
  },

  /** Scale that fits the whole screen in the viewport. */
  get fit() {
    const img = $("screen");
    const box = $("viewport").getBoundingClientRect();
    if (!img.naturalWidth) return 1;
    return Math.min(box.width / img.naturalWidth, box.height / img.naturalHeight);
  },

  layout() {
    const img = $("screen");
    if (!img.naturalWidth) return;
    const box = $("viewport").getBoundingClientRect();
    const scale = this.fit * this.zoom;
    const width = img.naturalWidth * scale;
    const height = img.naturalHeight * scale;
    // Centre when smaller than the viewport; otherwise keep the pan inside the picture.
    this.panX = width <= box.width ? (box.width - width) / 2 : Math.min(0, Math.max(box.width - width, this.panX));
    this.panY = height <= box.height ? (box.height - height) / 2 : Math.min(0, Math.max(box.height - height, this.panY));
    img.style.transform = `translate(${this.panX}px, ${this.panY}px) scale(${scale})`;
  },

  setZoom(zoom, cx, cy) {
    const box = $("viewport").getBoundingClientRect();
    cx ??= box.width / 2;
    cy ??= box.height / 2;
    const old = this.fit * this.zoom;
    this.zoom = Math.min(5, Math.max(1, zoom));
    const scale = this.fit * this.zoom;
    this.panX = cx - (cx - this.panX) * (scale / old);
    this.panY = cy - (cy - this.panY) * (scale / old);
    this.layout();
  },

  /** A point in the viewport to 0…1 across the laptop screen. */
  toScreen(clientX, clientY) {
    const img = $("screen");
    const box = $("viewport").getBoundingClientRect();
    const scale = this.fit * this.zoom;
    const x = (clientX - box.left - this.panX) / scale / img.naturalWidth;
    const y = (clientY - box.top - this.panY) / scale / img.naturalHeight;
    return { x: Math.min(1, Math.max(0, x)), y: Math.min(1, Math.max(0, y)) };
  },
};

window.addEventListener("resize", () => frameView.layout());

/** Tracks the fingers on an element and turns them into gestures. */
function gestures(element, handlers) {
  const points = new Map();
  let start = null;
  let moved = false;
  let maxPointers = 0;
  let longPress = null;
  let last = null;
  let pinch = null;

  const centre = () => {
    const all = [...points.values()];
    return { x: all.reduce((s, p) => s + p.x, 0) / all.length, y: all.reduce((s, p) => s + p.y, 0) / all.length };
  };
  const spread = () => {
    const [a, b] = [...points.values()];
    return a && b ? Math.hypot(a.x - b.x, a.y - b.y) : 0;
  };

  element.addEventListener("pointerdown", (e) => {
    element.setPointerCapture(e.pointerId);
    points.set(e.pointerId, { x: e.clientX, y: e.clientY });
    maxPointers = Math.max(maxPointers, points.size);
    if (points.size === 1) {
      start = { x: e.clientX, y: e.clientY, time: Date.now() };
      moved = false;
      last = { x: e.clientX, y: e.clientY };
      clearTimeout(longPress);
      longPress = setTimeout(() => {
        if (!moved && points.size === 1) {
          moved = true;
          handlers.longPress?.(start);
        }
      }, 550);
    } else if (points.size === 2) {
      clearTimeout(longPress);
      if (moved && handlers.dragEnd) handlers.dragEnd(last);
      moved = false;
      last = centre();
      pinch = { spread: spread(), centre: last };
    }
  });

  element.addEventListener("pointermove", (e) => {
    if (!points.has(e.pointerId)) return;
    points.set(e.pointerId, { x: e.clientX, y: e.clientY });
    if (points.size === 1) {
      const p = { x: e.clientX, y: e.clientY };
      if (!moved && Math.hypot(p.x - start.x, p.y - start.y) > 8) {
        moved = true;
        clearTimeout(longPress);
        handlers.dragStart?.(start);
      }
      if (moved) handlers.drag?.(p, { x: p.x - last.x, y: p.y - last.y });
      last = p;
    } else if (points.size === 2) {
      const c = centre();
      const s = spread();
      if (Math.hypot(c.x - pinch.centre.x, c.y - pinch.centre.y) > 6 || Math.abs(s - pinch.spread) > 12) moved = true;
      handlers.twoFinger?.({ x: c.x - last.x, y: c.y - last.y }, s / (pinch.spread || s), c);
      last = c;
    }
  });

  const end = (e) => {
    if (!points.has(e.pointerId)) return;
    points.delete(e.pointerId);
    if (points.size > 0) {
      last = centre();
      if (pinch) pinch = { spread: spread() || pinch.spread, centre: last };
      return;
    }
    clearTimeout(longPress);
    if (!moved) {
      if (maxPointers >= 2) handlers.twoFingerTap?.(start);
      else if (Date.now() - start.time < 550) handlers.tap?.(start);
    } else if (maxPointers === 1) {
      handlers.dragEnd?.(last);
    }
    maxPointers = 0;
    pinch = null;
  };
  element.addEventListener("pointerup", end);
  element.addEventListener("pointercancel", end);
}

// Screen: tap to click there, drag to drag, two fingers to scroll (or pinch to zoom),
// long press or two-finger tap to right-click. Pan mode moves and zooms the picture.
let throttle = 0;
gestures($("viewport"), {
  tap(p) {
    if (mode() !== "control" || !conn?.welcomed) return;
    conn.sendJson({ t: "pointer", a: "click", ...frameView.toScreen(p.x, p.y) });
  },
  longPress(p) {
    if (mode() === "control") conn?.sendJson({ t: "pointer", a: "right", ...frameView.toScreen(p.x, p.y) });
  },
  twoFingerTap(p) {
    if (mode() === "control") conn?.sendJson({ t: "pointer", a: "right", ...frameView.toScreen(p.x, p.y) });
  },
  dragStart(p) {
    if (mode() === "control") conn?.sendJson({ t: "pointer", a: "down", ...frameView.toScreen(p.x, p.y) });
  },
  drag(p, delta) {
    if (mode() === "pan") {
      frameView.panX += delta.x;
      frameView.panY += delta.y;
      frameView.layout();
      return;
    }
    const now = Date.now();
    if (now - throttle < 30) return;
    throttle = now;
    conn?.sendJson({ t: "pointer", a: "move", ...frameView.toScreen(p.x, p.y) });
  },
  dragEnd(p) {
    if (mode() === "control" && p) conn?.sendJson({ t: "pointer", a: "up", ...frameView.toScreen(p.x, p.y) });
  },
  twoFinger(delta, ratio, centre) {
    const box = $("viewport").getBoundingClientRect();
    if (Math.abs(ratio - 1) > 0.02 || mode() === "pan") {
      frameView.setZoom(frameView.zoom * ratio, centre.x - box.left, centre.y - box.top);
      frameView.panX += delta.x;
      frameView.panY += delta.y;
      frameView.layout();
      return;
    }
    const scale = 1 / (frameView.fit * frameView.zoom) * (screenInfo.width / ($("screen").naturalWidth || screenInfo.width || 1));
    conn?.sendJson({ t: "pointer", a: "scroll", dx: Math.round(-delta.x * scale), dy: Math.round(-delta.y * scale) });
  },
});

function mode() {
  return $("mode").dataset.mode;
}

$("mode").onclick = () => {
  const next = mode() === "control" ? "pan" : "control";
  $("mode").dataset.mode = next;
  $("mode").textContent = next === "control" ? "Control" : "Move & zoom";
};
$("zoom-in").onclick = () => frameView.setZoom(frameView.zoom * 1.5);
$("zoom-out").onclick = () => frameView.setZoom(frameView.zoom / 1.5);
$("right-click").onclick = () => conn?.sendJson({ t: "pointer", a: "right" });

// MARK: - Trackpad and remote

gestures($("trackpad"), {
  tap: () => conn?.sendJson({ t: "pointer", a: "click" }),
  twoFingerTap: () => conn?.sendJson({ t: "pointer", a: "right" }),
  longPress: () => conn?.sendJson({ t: "pointer", a: "right" }),
  drag(p, delta) {
    // Faster finger movements move the pointer further, like a real trackpad.
    const speed = Math.hypot(delta.x, delta.y);
    const gain = 1.6 + Math.min(speed / 8, 2.5);
    conn?.sendJson({ t: "pointer", a: "moveby", dx: Math.round(delta.x * gain), dy: Math.round(delta.y * gain) });
  },
  twoFinger(delta) {
    conn?.sendJson({ t: "pointer", a: "scroll", dx: Math.round(-delta.x * 2), dy: Math.round(-delta.y * 2) });
  },
});

for (const button of document.querySelectorAll("[data-media]")) button.onclick = () => conn?.sendJson({ t: "media", a: button.dataset.media });
for (const button of document.querySelectorAll("[data-slide]")) button.onclick = () => conn?.sendJson({ t: "slide", a: button.dataset.slide });
for (const button of document.querySelectorAll("[data-system]")) {
  button.onclick = () => {
    const action = button.dataset.system;
    if ((action === "lock" || action === "sleep") && !confirm(action === "lock" ? "Lock the laptop?" : "Put the laptop to sleep? You won't be able to wake it from here.")) return;
    conn?.sendJson({ t: "system", a: action });
  };
}

// MARK: - Keyboard

const mods = new Set();

function showKeyboard() {
  $("keyboard").classList.remove("hidden");
  $("typing").focus();
}

$("show-keyboard").onclick = showKeyboard;
$("show-keyboard-2").onclick = showKeyboard;
$("hide-keyboard").onclick = () => {
  $("typing").blur();
  $("keyboard").classList.add("hidden");
};

function sendKey(key) {
  conn?.sendJson({ t: "key", key, mods: [...mods] });
  clearMods();
}

function clearMods() {
  mods.clear();
  for (const button of document.querySelectorAll("[data-mod]")) button.classList.remove("on");
}

for (const button of document.querySelectorAll("[data-key]")) button.onclick = () => sendKey(button.dataset.key);
for (const button of document.querySelectorAll("[data-mod]")) {
  button.onclick = () => {
    const mod = button.dataset.mod;
    if (mods.has(mod)) mods.delete(mod); else mods.add(mod);
    button.classList.toggle("on", mods.has(mod));
    $("typing").focus();
  };
}

$("typing").addEventListener("keydown", (e) => {
  const special = { Enter: "enter", Backspace: "backspace", Tab: "tab", Escape: "escape" };
  if (special[e.key] && !$("typing").value) {
    e.preventDefault();
    sendKey(special[e.key]);
  }
});

$("typing").addEventListener("input", () => {
  const text = $("typing").value;
  $("typing").value = "";
  if (!text) return;
  // With a modifier on, a single key becomes a shortcut, like ⌘C.
  if (mods.size > 0 && text.length === 1) sendKey(text.toLowerCase());
  else conn?.sendJson({ t: "key", text });
});

// MARK: - Files

const files = {
  path: "",
  loaded: false,
  nextId: 1,
  incoming: null,
  uploads: new Map(),

  list(path) {
    conn?.sendJson({ t: "ls", path });
  },

  render(message) {
    this.loaded = true;
    this.path = message.path;
    this.parent = message.parent;
    // The end of a long path matters most.
    $("files-path").textContent = message.path.length > 38 ? "…" + message.path.slice(-37) : message.path;
    $("files-up").disabled = message.parent == null;
    const list = $("files");
    list.innerHTML = "";
    for (const item of message.items) {
      const li = document.createElement("li");
      const icon = document.createElement("span");
      icon.textContent = item.dir ? "📁" : "📄";
      const name = document.createElement("span");
      name.className = "n";
      name.textContent = item.name;
      const size = document.createElement("span");
      size.className = "s";
      size.textContent = item.dir ? "" : formatSize(item.size);
      li.append(icon, name, size);
      li.onclick = () => {
        const full = joinPath(message.path, item.name);
        if (item.dir) this.list(full);
        else this.download(full, item);
      };
      list.append(li);
    }
    if (message.items.length === 0) list.innerHTML = '<li class="s">This folder is empty.</li>';
  },

  download(path, item) {
    if (this.incoming) return toast("Wait for the current download to finish.");
    const id = this.nextId++;
    this.incoming = { id, name: item.name, size: item.size, parts: [], received: 0 };
    progress(`Downloading ${item.name}…`);
    conn?.sendJson({ t: "get", id, path });
  },

  begin(message) {
    if (this.incoming?.id === message.id) this.incoming.size = message.size;
  },

  receive(chunk) {
    const file = this.incoming;
    if (!file || chunk.id !== file.id) return;
    file.parts.push(chunk.data);
    file.received += chunk.data.length;
    conn?.sendJson({ t: "fack", id: file.id, offset: file.received });
    progress(`Downloading ${file.name}… ${percent(file.received, file.size)}`);
  },

  finish(message) {
    const file = this.incoming;
    if (!file || message.id !== file.id) {
      return this.uploadDone(message);
    }
    this.incoming = null;
    progress(null);
    const blob = new Blob(file.parts);
    const shareable = new File([blob], file.name, { type: blob.type });
    // Share sheet where it can save to Photos or Files; a plain download elsewhere.
    if (navigator.canShare?.({ files: [shareable] })) {
      toast(`${file.name} is ready.`);
      navigator.share({ files: [shareable] }).catch(() => saveBlob(blob, file.name));
    } else {
      saveBlob(blob, file.name);
    }
  },

  async upload(list) {
    for (const file of list) {
      const id = this.nextId++;
      const state = { id, name: file.name, acked: 0, waiters: [] };
      this.uploads.set(id, state);
      conn?.sendJson({ t: "put", id, name: file.name, size: file.size });
      for (let offset = 0; offset < file.size; offset += CHUNK) {
        // Keep a few chunks in flight, so big files don't pile up in memory.
        while (offset - state.acked >= CHUNK * WINDOW) await new Promise((r) => state.waiters.push(r));
        const data = new Uint8Array(await file.slice(offset, offset + CHUNK).arrayBuffer());
        await conn?.sendChunk(id, offset, data);
        progress(`Uploading ${file.name}… ${percent(offset + data.length, file.size)}`);
      }
      conn?.sendJson({ t: "done", id });
    }
    progress(null);
  },

  acked(message) {
    const state = this.uploads.get(message.id);
    if (!state) return;
    state.acked = message.offset;
    for (const wake of state.waiters.splice(0)) wake();
  },

  uploadDone(message) {
    this.uploads.delete(message.id);
  },
};

function joinPath(folder, name) {
  const sep = folder.includes("\\") ? "\\" : "/";
  return folder.endsWith(sep) ? folder + name : folder + sep + name;
}

function formatSize(bytes) {
  const units = ["B", "KB", "MB", "GB"];
  let value = bytes;
  let unit = 0;
  while (value >= 1024 && unit < units.length - 1) { value /= 1024; unit++; }
  return `${unit === 0 ? value : value.toFixed(1)} ${units[unit]}`;
}

function percent(done, total) {
  return total ? `${Math.min(100, Math.round((done / total) * 100))}%` : "";
}

function progress(text) {
  $("transfer").classList.toggle("hidden", !text);
  $("transfer").textContent = text || "";
}

function saveBlob(blob, name) {
  const link = document.createElement("a");
  link.href = URL.createObjectURL(blob);
  link.download = name;
  document.body.append(link);
  link.click();
  link.remove();
  setTimeout(() => URL.revokeObjectURL(link.href), 60000);
}

$("files-up").onclick = () => { if (files.parent != null) files.list(files.parent); };
$("upload").onchange = (e) => {
  const chosen = [...e.target.files];
  e.target.value = "";
  if (chosen.length) files.upload(chosen);
};

// MARK: - Start

for (const button of document.querySelectorAll(".tabs button")) button.onclick = () => selectTab(button.dataset.tab);
$("back").onclick = endSession;
renderHome();
handlePairingLink();
