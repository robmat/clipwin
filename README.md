# ClipWin

Lightweight, keyboard-first clipboard history manager for Windows — inspired by [Maccy](https://github.com/p0deje/Maccy) for macOS.

> Work in progress.

## Features (planned for v0.1)
- Clipboard history: text, rich text / HTML, images, files
- Popup on a global hotkey (default **Ctrl+Alt+V**) with instant search (exact / fuzzy / regex)
- Keyboard everything: `Enter` paste, `Ctrl+1..9` quick pick, `Alt+P` pin, `Alt+Delete` delete
- Pinned items with their own shortcuts
- Ignores password managers and apps you choose
- Tray icon, pause capture, start with Windows

See [docs/SPEC.md](docs/SPEC.md) for details.

## Build
Requires the .NET 10 SDK.

```powershell
dotnet build ClipWin.sln -c Release
```

## Credits
Idea and UX by [Maccy](https://github.com/p0deje/Maccy) (MIT) by Alex Rodionov. ClipWin is an independent reimplementation for Windows; no Maccy code is included.

## License
MIT
