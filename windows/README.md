# ASCII Reef on Windows

A Windows 10 and 11 (64-bit) screen saver with the four scenes. The engine is the site's:
`common/` compiled to WebAssembly and drawn with WebGL by `web/site/reef.js`, here in a
WebView2 window on every display. It works without a network.

Written and maintained by [mrgomezsv](https://github.com/mrgomezsv), on top of
[ASCII Reef](https://github.com/a0s/ascii-reef) by a0s, with Claude Code. It is free, open
source under the [MIT License](../LICENSE), and not an official release of the original project.

The screen saver collects nothing and sends nothing; WebView2, which is part of Windows, follows
Microsoft's own privacy terms. The settings are in `%APPDATA%\AsciiReef`, the WebView2
data in `%LOCALAPPDATA%\AsciiReef`; uninstalling removes both.

## Install

Run `AsciiReef-Setup.exe`. Windows asks for permission, because it lists only the screen
savers in its `System32` folder, and then opens the screen saver settings with **AsciiReef**
selected. Set the minutes to wait and press **OK**.

The program is not signed. SmartScreen may stop it on another computer: **More info**, then
**Run anyway**. Where Smart App Control is on (many new Windows 11 installations), Windows can
block it with no way to go on, the installer or the screen saver itself. Only signing both
`AsciiReef.scr` and `AsciiReef-Setup.exe` with a trusted code signing certificate settles that.

**Settings…** in that window has the scene, the size of the characters, the frame rate and
the music. The music is off at first: while a program plays sound, Windows may not go to
sleep by itself. The options of each scene (how many fish, the sun and so on) are not there
yet, nor are the OLED drift and the status line: every scene is as by default.

To remove it: **Settings → Apps → Installed apps → ASCII Reef → Uninstall**.

## Build

```powershell
powershell -ExecutionPolicy Bypass -File windows\build.ps1
```

It makes `build\windows\AsciiReef-Setup.exe` with the C# compiler that is part of Windows.
The first time it downloads two files and checks their hashes: Microsoft's WebView2 libraries
from nuget.org, and `reef.wasm` from the project's site. If `web/` has been built here, its
`reef.wasm` is used instead.

### Signed

Signing needs a code signing certificate with an RSA key (Smart App Control takes no other)
from an authority Windows trusts; a self-signed one does not do. With the certificate in the user's store, or on its USB token:

```powershell
Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert
powershell -ExecutionPolicy Bypass -File windows\build.ps1 -Thumbprint <the thumbprint shown>
```

With a signing service, `-SignWith my-sign.ps1` runs that script twice, each time with the path
of a file to sign in place, timestamp included. Keep the script and any key out of the repository.

Either way `AsciiReef.scr` is signed first, then packed, and then the installer is signed. The
build stops if Windows does not trust a signature or it has no timestamp.

| File | What is in it |
| --- | --- |
| `Saver.cs` | The screen saver: `/s` runs it, `/p` is the small preview, `/c` the settings. |
| `page/` | The page it shows: one scene over the whole display. |
| `Setup.cs` | The installer and uninstaller, with the files inside it. |
| `build.ps1` | Builds both. |
