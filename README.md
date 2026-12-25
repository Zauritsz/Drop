<img src="windows/assets/drop.png" width="96" alt="">

# Drop

Send files between your own devices over the local network. No account, no internet, no cloud.

- **Windows to Windows:** open Drop on both computers, press the big button (or drag files and folders onto the window), pick the other computer. The other side sees who is sending what and accepts or declines.
- **iPhone or Android, no app needed:** press "Use a phone" and scan the QR code. The page that opens can send photos and files to the computer and download the files you chose.

![Choosing a computer, sending, and being asked about a file](docs/drop.png)

Nearby computers are listed under the drop. You can also drag files straight onto one of them. The drop fills up while files move, and when they have arrived it falls out of one screen and lands in the other.

That short fall also plays when Windows' own animations are switched off. Set the environment variable `DROP_STILL=1` to stop it. Phones follow their Reduce Motion setting.

Received files land in `Downloads\Drop`. A folder is sent as one zip file.

## Run it

You need Windows 10 or 11 and the [.NET 8 SDK](https://dotnet.microsoft.com/download) or newer.

```
dotnet run --project windows
```

Windows asks once whether Drop may use the network. Allow it for **private networks**, otherwise other devices can't reach this computer.

## Test it

```
dotnet run --project tests
```

The tests stay on your own computer. To try two windows side by side, set `DROP_LOCAL=1` first and start the app twice: it then never touches the network. `DROP_NAME` gives a window another name.

## What it does to stay safe

- Nothing is saved until you press Accept, and offers time out after a minute.
- Names from the other side are cut down to a plain file name, so they can't point at another folder. Existing files are never overwritten.
- Every file between two computers has a SHA-256 checksum. Damaged or half files are thrown away.
- Received files get Windows' "from the internet" mark, so Windows can warn before opening a program.
- Only home and office addresses may connect. The phone link has a random 128-bit key and stops working when you close it.

## Good to know

- **Transfers are not encrypted.** Someone on the same network with the right tools could read them. Use Drop on a network you trust.
- A computer's name isn't proof of who it is. Accept files you expect.
- Drop doesn't show up in Apple's AirDrop menu. AirDrop is Apple's own closed system. Earlier versions tried to imitate it and that never worked, so that code is gone.
- There is a real iPhone app in [`ios/`](ios/README.md), built with [xtool](https://github.com/xtool-org/xtool). It is new and not yet tried on a real iPhone. The QR code works without it.
- The phone page is tested with a desktop browser, not yet with a real phone.

How it works inside: [ARCHITECTURE.md](ARCHITECTURE.md)

## License

[MIT](LICENSE): free to use, change and share.

The lettering is Bricolage Grotesque, under the [SIL Open Font License](fonts/BricolageGrotesque-OFL.txt).
