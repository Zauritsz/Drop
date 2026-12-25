# How Drop works

```
windows/       WPF window (.NET 8)
  Program.cs     starts small next to the clock, loads the window only when it is opened, starts itself again small when it closes
  Engine.cs      what is always on: being found, receiving, the link for a remembered phone
  Tray.cs        the icon next to the clock and its menu
shared/src/    everything else, without any window code
  Net.cs         network addresses and small helpers
  Discovery.cs   finding other computers
  Transfer.cs    sending and receiving
  Secure.cs      the encrypted connection
  Identity.cs    this device's own key and the devices it knows
  Inbox.cs       safe names, saving, checksums
  Folders.cs     zips chosen folders before sending
  PhoneLink.cs   the web page for phones
  phone.html     that page
  pond.js        the water on it (windows/Pond.cs and ios/.../Pond.swift draw the same picture)
  Qr.cs          the QR code
tests/         console program that tests shared/src, no packages needed
ios/           the iPhone app: DropCore (network and files) and Drop (the screen)
design/        early design pages
```

## Finding each other: UDP 8910

Every two seconds each open Drop broadcasts one line of JSON:

```json
{"App":"drop","V":2,"Id":"32 hex characters, new every start","Name":"LAPTOP","Port":8911,"Bye":false,"Safe":3}
```

It also sends that line straight to every device it already knows. An iPhone app may not use broadcasts without a special permission from Apple, so the phone says hello to each address in its own block of 256 instead, and hears the direct answers.

`Safe` says that this Drop encrypts. A device without it is shown but never sent to. Lying about it gains nothing, because the encryption itself can't be skipped.

A computer ignores its own `Id`. It drops a device after eight quiet seconds, or at once after `"Bye":true`.

## Sending: TCP 8911, or a free port if that one is taken

The two first agree on keys, see [Encryption](#encryption). Everything below is encrypted.

1. The sender writes one line: `{"V":3,"From":"LAPTOP","Files":[{"Name":"photo.jpg","Size":12345}]}`
2. The receiver asks its user, then answers with one line: `yes`, `no`, `busy` or `full`.
3. The sender writes `go`, but if the devices hadn't met only after its own user has confirmed the code.
4. For each file the sender writes exactly `Size` bytes and then the 32-byte SHA-256 of the file.
5. The receiver answers `ok` when everything is saved.

A file is written to a `.part` file and gets its real name only after the checksum is right.

## Encryption

`shared/src/Secure.cs` and `ios/Sources/DropCore/Secure.swift` do the same with what Windows and iOS provide: ECDH and ECDSA on P-256, HKDF, SHA-256 and AES-256-GCM.

| | Who | What |
|---|---|---|
| 1 | sender | `DROP3`, and the SHA-256 of message 3: a promise |
| 2 | receiver | a new public key and 32 random bytes |
| 3 | sender | its own new public key and 32 random bytes. The receiver checks the promise |
| 4 | receiver | encrypted from here: its lasting public key, and a signature over the hash of messages 1 to 3 |
| 5 | sender | the same, and whether it knows the receiver |
| 6 | receiver | whether it knows the sender |

- **Keys:** HKDF makes one key for each direction and the six digits, from the shared secret and the hash of messages 1 to 3. The new keys are gone after the transfer, so a stolen lasting key can't open an old recording.
- **Why the promise:** six digits are few. Without the promise, someone in between could try keys until both screens show the same digits. Now they have one guess in a million, and a wrong guess shows different codes.
- **When the code is shown:** if either side doesn't know the other. The sender's user confirms it before file contents leave. File names and sizes are in the offer, so in that first meeting somebody in between could see those.
- **After that:** the lasting keys, kept in `%LOCALAPPDATA%\Drop\devices.json` on Windows and in the app's own folder on an iPhone, prove who is who. A known device that suddenly uses another name has to show the code again, so it can't pass itself off as your phone. Delete that file to forget every device.
- **Records:** 4 bytes with the length, the encrypted bytes, and a 16-byte tag. The length is authenticated too, and the nonce counts up, so a changed, repeated, missing or swapped record ends the transfer.

What it doesn't do: hide that two devices talk, or how much; protect the page behind the QR code; or help when someone can already read files in your user account.

## Phones: HTTP 8912, or a free port

It runs while the QR code is on screen, or all the time if you ticked "Remember my phone". Everything sits under `/<key>`:

| Request | Does |
|---|---|
| `GET /<key>` | the page |
| `GET /<key>/list` | the files chosen on the computer |
| `GET /<key>/get/<number>` | download one of those |
| `POST /<key>/put?name=...` | send a file to the computer |
