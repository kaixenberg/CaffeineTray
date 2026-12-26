# Caffeine

An Android-style caffeine tile for the Windows 11 taskbar. It keeps the screen and PC awake for as long as you choose.

- **Click the cup** in the tray to open the tile. Click anywhere else, click the cup again, or press Esc to close it.
- **Tap the tile** (or press Space) to cycle: 5 min, 10 min, 30 min, infinite, off.
- **Right-click the cup** to pick a time directly, start with Windows, or exit.

It blocks automatic sleep and screen-off only. The power button, choosing Sleep, and closing the lid work as usual.

## Build

```powershell
.\build.ps1
```

This uses the C# compiler included with Windows, so there is nothing to install. It creates `Caffeine.exe`.

## Credits

The panel's behaviour is modelled on [Twinkle Tray](https://github.com/xanderfrangos/twinkle-tray). No code was copied from it.

## License

[GPL-3.0-or-later](LICENSE)
