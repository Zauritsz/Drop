# Drop - Cross-Platform File Transfer

A simple, cross-platform file transfer application inspired by Apple's AirDrop.

## Project Structure

```
drop/
├── README.md
├── .gitignore
├── windows/
│   ├── Drop.csproj
│   ├── MainWindow.xaml
│   └── MainWindow.xaml.cs
├── ios/
│   ├── Package.swift
│   └── Sources/
│       ├── DropApp.swift
│       └── ContentView.swift
└── shared/
    └── src/
        └── FileTransferService.cs
```

## Features

- **Simple UI**: One big button in the center
- **Cross-platform**: Windows and iOS support (with more platforms planned)
- **File Transfer**: Transfer files between devices wirelessly

## Getting Started

### Windows
1. Open the Windows folder in Visual Studio
2. Build and run the project

### iOS
1. Use xtool to build and deploy iOS apps from Windows
2. Install xtool: https://github.com/xtool-org/xtool

## Future Enhancements

- Additional platforms (Android, macOS, Linux)
- File preview before transfer
- Transfer progress indicators
- Device discovery and pairing

## Development Tools

This project uses [xtool](https://github.com/xtool-org/xtool) for iOS development on Windows.