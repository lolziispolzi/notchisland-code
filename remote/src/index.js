// NotchIsland Remote Access relay. Forwards encrypted messages between a laptop and its
// paired phones. It can't read them: they're encrypted end to end (see PROTOCOL.md).

const MAX_MESSAGE = 1024 * 1024;

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    const match = url.pathname.match(/^\/room\/([A-Za-z0-9_-]{16,64})$/);
    if (match) {
      if (request.headers.get("Upgrade") !== "websocket") {
        return new Response("Expected a WebSocket", { status: 426 });
      }
      const role = url.searchParams.get("role");
      if (role !== "laptop" && role !== "phone") return new Response("Unknown role", { status: 400 });
      const room = env.ROOMS.get(env.ROOMS.idFromName(match[1]));
      return room.fetch(request);
    }
    return env.ASSETS.fetch(request);
  },
};

export class Room {
  constructor(state) {
    this.state = state;
  }

  async fetch(request) {
    const role = new URL(request.url).searchParams.get("role");
    const pair = new WebSocketPair();
    const [client, server] = Object.values(pair);
    if (role === "laptop") {
      // One laptop per room: a new connection replaces an old one (after a network change).
      for (const old of this.state.getWebSockets("laptop")) {
        try { old.close(4000, "Replaced"); } catch {}
      }
    }
    this.state.acceptWebSocket(server, [role]);
    if (role === "laptop") this.announce(true);
    else server.send(JSON.stringify({ type: "laptop", online: this.laptopOnline(server) }));
    return new Response(null, { status: 101, webSocket: client });
  }

  laptopOnline(except) {
    return this.state.getWebSockets("laptop").some((ws) => ws !== except && ws.readyState === 1);
  }

  announce(online) {
    const message = JSON.stringify({ type: "laptop", online });
    for (const ws of this.state.getWebSockets("phone")) {
      try { ws.send(message); } catch {}
    }
  }

  async webSocketMessage(ws, message) {
    // Only encrypted binary messages are forwarded; anything else is ignored.
    if (typeof message === "string" || message.byteLength > MAX_MESSAGE || message.byteLength < 45) return;
    const from = this.state.getTags(ws)[0];
    const to = from === "laptop" ? "phone" : "laptop";
    for (const peer of this.state.getWebSockets(to)) {
      try { peer.send(message); } catch {}
    }
  }

  async webSocketClose(ws) {
    if (this.state.getTags(ws)[0] === "laptop") this.announce(this.laptopOnline(ws));
  }

  async webSocketError(ws) {
    await this.webSocketClose(ws);
  }
}
