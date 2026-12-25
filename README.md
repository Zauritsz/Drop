<img src="windows/assets/drop.png" width="96" alt="">

# Drop

Send files between your Windows PC and your phone, or between two PCs, over your own Wi-Fi. No account, no internet, no cloud.

![Pictures going from the PC to the phone page: the drop melts into the water on one screen and falls from the sky on the other](docs/demo.gif)

*Left: the Windows app. Right: the page a phone gets, here in a desktop browser.*

- **Small:** one 0.4 MB program without extra packages. It waits next to the clock with about 5 MB of memory.
- **Careful:** it asks before it saves anything from another computer, checks every file between computers with SHA-256 and never overwrites anything.
- **Encrypted between apps:** Windows to Windows and iPhone app to Windows. The first time two devices meet, both show the same six digits, and nothing is sent before you confirm them. New in 0.5, which is being tested: the download below is still 0.4.1, without encryption.
- **Tested:** 24 tests, including damaged files, dangerous file names, a listener, and someone in between who pretends to be the other device.

[How it works inside](ARCHITECTURE.md)

## What it does

- **Always ready:** close or minimise the window and Drop waits next to the clock, where it still receives files. The window opens by itself when someone wants to send you files, and photos from a remembered phone just arrive. Click the icon to open Drop, right-click it to start Drop with Windows or to quit.
- **Windows to Windows:** open Drop on both computers, tap the drop to choose files, or "Choose a folder" (you can also drag either onto the window), then tap the other computer. The other side sees who is sending what and accepts or declines.
- **iPhone or Android, no app needed:** tap "Your phone" and scan the QR code. The page that opens can send photos and files to the computer, shows the pictures you chose so you can hold one to save it, and downloads other files. Tick "Remember my phone" and you scan only once.

![Choosing a computer, sending, and being asked about a file](docs/drop.png)

Your phone and nearby computers float on the water as little lanterns, and light up when there is something to send. You can also drag files straight onto one of them. The drop fills up while files move. When they have arrived it melts into the water on one screen and falls from the sky on the other. The sky follows the time of day.

The water also moves when Windows' own animations are switched off. Set the environment variable `DROP_STILL=1` for a still picture. Phones follow their Reduce Motion setting.

Received files land in `Downloads\Drop`. A folder is sent as one zip file.

## Get it

You need 64-bit Windows 10 or 11 and Microsoft's [.NET Desktop Runtime 10](https://dotnet.microsoft.com/download/dotnet/10.0) (x64).

1. Download the zip from [Releases](https://github.com/Zauritsz/Drop/releases) and unpack it.
2. Open `Drop.exe`. It isn't signed, so Windows may warn you the first time.
3. Allow Drop on **private networks** when Windows asks, otherwise other devices can't reach this computer.

To build it yourself, install the [.NET SDK](https://dotnet.microsoft.com/download) and run `dotnet run --project windows`.

## Test it

```
dotnet run --project tests
```

GitHub runs the same tests on Windows after every change.

The tests stay on your own computer. To try two windows side by side, set `DROP_LOCAL=1` first and start the app twice, each with its own `DROP_NAME`: it then never touches the network. `DROP_NAME` gives a window another name.

## What it does to stay safe

- Nothing from another computer is saved until you press Accept, and offers time out after a minute. Files from the phone page are saved without asking, because only someone with its link can send them.
- Names from the other side are cut down to a plain file name, so they can't point at another folder. Existing files are never overwritten.
- Between two Drop apps everything is encrypted: names, sizes and contents, with new keys for every transfer. The first time, you compare a code. After that the devices recognise each other by their own key, and a stranger who uses a known name shows a code and a warning. [How it works](ARCHITECTURE.md#encryption)
- Every file between two computers has a SHA-256 checksum. Damaged or half files are thrown away.
- Received files get Windows' "from the internet" mark, so Windows can warn before opening a program.
- Only home and office addresses may connect. The phone link has a random 128-bit key and stops working when you close it. If you let it remember your phone, the same link works whenever Drop is open, for anyone who has it; untick the box and it is gone.

## Good to know

- **The phone page behind the QR code is not encrypted.** Browsers don't offer encryption to a page without a certificate, and a device on your Wi-Fi can't get one easily. Use the page on a network you trust, or use the iPhone app.
- The encryption uses only what Windows and iOS provide, but no security expert has checked how Drop puts it together.
- Both sides need version 0.5 or newer. Drop never falls back to sending without encryption.
- Drop doesn't show up in Apple's AirDrop menu. AirDrop is Apple's own closed system. Earlier versions tried to imitate it and that never worked, so that code is gone.
- There is a real iPhone app in [`ios/`](ios/README.md), built with [xtool](https://github.com/xtool-org/xtool). It is new: tried on an iPhone 18 Pro, sending to a PC and receiving from it. The QR code works without it.
- The phone page has sent a photo from an iPhone to the computer. Saving files from the page is tested with a desktop browser only.

## License

[MIT](LICENSE): free to use, change and share.

The lettering is Bricolage Grotesque, under the [SIL Open Font License](fonts/BricolageGrotesque-OFL.txt).
