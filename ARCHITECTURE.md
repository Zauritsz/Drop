# Drop — Architecture Blueprint

## Vision
AirDrop for every device. One tap ("Drop") sends files between any devices on the same network — no internet, no accounts, no pairing codes.

## Phase 1 (current prototype)
- **One big button** in the center of the screen
- Tap → announces the device on the LAN and starts a transfer
- Simple, minimal UI; no settings, no accounts

## Protocol (shared across all platforms)

### Discovery — UDP broadcast, port 8910
| Message | Direction | Payload |
|---|---|---|
| `DISCOVER:<deviceName>` | broadcast | sender announces itself |
| `RESPONSE:<deviceName>` | unicast reply | receiver identifies itself |

Every device listens on 8910. On receiving `DISCOVER:` it replies with `RESPONSE:` and adds the sender to its device list.

### Transfer — TCP, port 8911
1. Sender opens TCP connection to receiver
2. Sender writes one line of JSON metadata:
   ```json
   {"FileName":"photo.jpg","FileSize":12345,"FileType":".jpg","Timestamp":"2026-12-20T12:00:00"}
   ```
3. Sender streams raw file bytes after the metadata line
4. Receiver saves to its "Drop" folder (Documents/Drop on Windows, app sandbox on iOS)

### Why this protocol
- Zero dependencies — works on Windows, iOS, Android, macOS, Linux
- LAN-only, no cloud, no internet required
- Easy to extend: add chunking, checksums, resume later without breaking the base format

## Platform plan

| Phase | Platforms | Notes |
|---|---|---|
| 1 | Windows + iOS | current prototype |
| 2 | Android | Kotlin, same UDP/TCP protocol |
| 3 | macOS + Linux | reuse shared protocol |
| 4 | Cross-internet | relay/QR pairing for non-LAN |

## UI roadmap (build on the one-button prototype)
1. **Now**: single "Drop" button, tap to send latest file
2. **Next**: device list appears after tap; pick a target
3. **Later**: drag-and-drop, file preview, progress ring around the button
4. **Future**: share sheet integration (send any file/photo from any app)

## Code layout
```
drop/
├── windows/          # WPF app (.NET 8)
├── ios/              # SwiftUI app (SwiftPM, xtool-buildable)
└── shared/src/       # shared protocol logic (C# now; port to Swift/Kotlin)
```

## Known gaps (intentional, for later iterations)
- No encryption yet (LAN-only; add TLS or symmetric key in phase 4)
- No progress reporting in UI yet
- iOS file receiver writes to app sandbox; needs share-sheet export later