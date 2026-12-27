# NotchIsland Remote Access protocol (v1)

The phone (a web page) and the laptop (the Mac or Windows app) talk through a relay on
Cloudflare. Everything they send is encrypted end to end with a key only they know; the
relay only forwards bytes.

## Pairing

The laptop shows a QR code with this link (the part after `#` never reaches a server):

    {relay}/#pair={laptopId}.{secret}.{name}

- `laptopId`: 16 random bytes, base64url without padding. Identifies the laptop's room.
- `secret`: 32 random bytes, base64url. A new one for every QR code; valid for 10 minutes
  until a phone uses it, then it belongs to that phone.
- `name`: the laptop's name, UTF-8, base64url.

The phone keeps `{laptopId, secret, name, phoneId}` in local storage, where `phoneId` is
16 random bytes it chooses. The laptop keeps `{phoneId, secret, name, paired date}` for each
phone and can remove it at any time.

## Relay

    wss://{relay}/room/{roomId}?role=laptop|phone

`roomId` = base64url of the first 16 bytes of SHA-256(`"notchisland-room:" + laptopId`).
Binary messages from the laptop go to every phone in the room, and from a phone to the
laptop. Text messages come only from the relay: `{"type":"laptop","online":true|false}`.
Messages are at most 1 MiB.

## Messages

Every binary message is:

| Bytes | Field |
| --- | --- |
| 16 | `phoneId` |
| 12 | AES-GCM nonce (random) |
| rest | AES-256-GCM ciphertext with its 16-byte tag |

- Key: SHA-256(`"notchisland-key:"` + the 32 secret bytes).
- Additional data: `phoneId` + one byte for the direction: `0x01` phone to laptop,
  `0x02` laptop to phone.

The decrypted plaintext is:

| Bytes | Field |
| --- | --- |
| 1 | type: `0` JSON, `1` screen frame (JPEG), `2` file chunk |
| 8 | session token (zero in `hello`) |
| 4 | sequence number, big-endian, increasing per sender and session |
| rest | payload |

The laptop answers `hello` with `welcome` and a new random session token. After that it only
accepts messages with that token and a higher sequence number than the last one, so old
messages can't be replayed. File chunk payload: transfer id (4 bytes), offset (8 bytes), data.

## JSON messages

Phone to laptop:

- `{"t":"hello","name":"iPhone"}`
- `{"t":"screen","on":true,"maxWidth":1600,"quality":0.6}`; `{"t":"ack"}` after each frame
- `{"t":"pointer","a":"move|down|up|click|double|right|scroll","x":0.5,"y":0.5,"dx":0,"dy":0}`
  (x and y from 0 to 1 across the screen; dx and dy in pixels for scroll). Without x and y,
  clicks happen where the pointer is. `{"t":"pointer","a":"moveby","dx":4,"dy":-2}` moves the
  pointer by that many pixels, for the trackpad.
- `{"t":"key","text":"hello"}` or `{"t":"key","key":"enter","mods":["cmd"]}`
  (keys: enter, backspace, tab, escape, delete, space, left, right, up, down, home, end,
  pageup, pagedown, or a single letter or digit with `mods`)
- `{"t":"media","a":"playpause|next|previous|volumeup|volumedown|mute"}`
- `{"t":"system","a":"lock|sleep|brightnessup|brightnessdown"}`
- `{"t":"ls","path":""}` (empty path: the home folder)
- `{"t":"get","id":1,"path":"/Users/me/file.pdf"}`; `{"t":"fack","id":1,"offset":123}` after each chunk
- `{"t":"put","id":2,"name":"photo.jpg","size":12345}`, chunks, then `{"t":"done","id":2}`
- `{"t":"slide","a":"next|previous"}` (presentation clicker)
- `{"t":"ping"}` every 15 seconds; the laptop drops a phone it hasn't heard from in 45 seconds
- `{"t":"bye"}`

Laptop to phone:

- `{"t":"welcome","name":"My Laptop","os":"mac|windows","width":1512,"height":982}`
- screen frames (type `1`)
- `{"t":"ls","path":"…","parent":"…"|null,"items":[{"name":"…","dir":true,"size":0,"modified":1700000000}]}`
- `{"t":"file","id":1,"name":"file.pdf","size":123}`, chunks, `{"t":"done","id":1}`
- `{"t":"fack","id":2,"offset":123}` after each uploaded chunk; `{"t":"saved","id":2,"name":"photo.jpg"}`
- `{"t":"error","message":"…"}`

Files are limited to the laptop user's home folder. Uploads are saved in Downloads.
