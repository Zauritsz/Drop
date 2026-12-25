# Drop for iPhone

Sends and receives files with the Windows app, over your own Wi-Fi. Built with [xtool](https://github.com/xtool-org/xtool), so no Mac is needed.

Transfers are encrypted. The first time, compare the code on both screens. The computer needs Drop 0.5 or newer.

Both sides must have Drop open. iOS stops an app's network soon after it leaves the screen, so the phone can only receive while Drop is showing.

## Put it on your iPhone from Windows

1. Install Windows' Linux layer, then restart: `wsl --install -d Ubuntu-24.04`
2. In Ubuntu, install [Swift 6.4](https://www.swift.org/install/linux) and `usbmuxd`.
3. Download Xcode 27.1 (`.xip`) from [Apple](https://developer.apple.com/download/all/?q=Xcode) with your own Apple ID.
4. Install xtool and run `xtool setup`. It asks for your Apple login and the Xcode file. [xtool's guide](https://xtool.sh/documentation/xtooldocs/installation-linux) has the details, also for the USB cable.
5. Connect the iPhone and run `xtool dev` in this folder.

With a free Apple ID the app stops opening after 7 days and has to be installed again.

The first time, the iPhone asks whether Drop may look for devices on your network. Without that it can't find a computer. You can change it later under Settings, Privacy & Security, Local Network.

## Test

On a Mac: `swift test --package-path ios`. The GitHub check also runs the real computer code against it and starts the app on a simulated iPhone.
