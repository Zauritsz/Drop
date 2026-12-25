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
{"App":"drop","V":2,"Id":"32 hex characters, new every start","Name":"LAPTOP","Port":8911,"Bye":false}
```

It also sends that line straight to every device it already knows. An iPhone app may not use broadcasts without a special permission from Apple, so the phone says hello to each address in its own block of 256 instead, and hears the direct answers.

A computer ignores its own `Id`. It drops a device after eight quiet seconds, or at once after `"Bye":true`.

## Sending: TCP 8911, or a free port if that one is taken

1. The sender writes one line: `{"V":2,"From":"LAPTOP","Files":[{"Name":"photo.jpg","Size":12345}]}`
2. The receiver asks its user, then answers with one line: `yes`, `no`, `busy` or `full`.
3. For each file the sender writes exactly `Size` bytes and then the 32-byte SHA-256 of the file.
4. The receiver answers `ok` when everything is saved.

A file is written to a `.part` file and gets its real name only after the checksum is right.

## Phones: HTTP 8912, or a free port

It runs while the QR code is on screen, or all the time if you ticked "Remember my phone". Everything sits under `/<key>`:

| Request | Does |
|---|---|
| `GET /<key>` | the page |
| `GET /<key>/list` | the files chosen on the computer |
| `GET /<key>/get/<number>` | download one of those |
| `POST /<key>/put?name=...` | send a file to the computer |

## Next

- Encryption, with a short code both people can compare
