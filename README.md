<div align="center">
  <img src="assets/safescreen-product-preview.svg" alt="SafeScreen product preview: usable desktop kept above a damaged monitor edge" width="100%">
</div>

<div align="center">
  <a href="https://github.com/allthesedreams/safescreen/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/allthesedreams/safescreen?style=flat-square&color=16B8D4"></a>
  <img alt="Windows 10 and 11" src="https://img.shields.io/badge/Windows-10%20%7C%2011-16B8D4?style=flat-square">
  <a href="LICENSE"><img alt="MIT license" src="https://img.shields.io/badge/license-MIT-EFE9DD?style=flat-square&labelColor=17191C"></a>
  <a href="PRIVACY.md"><img alt="Local only" src="https://img.shields.io/badge/privacy-local--only-EFE9DD?style=flat-square&labelColor=17191C"></a>
</div>

SafeScreen is a small Windows tray utility for a monitor with a dead strip along
its bottom edge. It shrinks the output of that one monitor so the whole desktop,
taskbar included, sits above the strip. The top edge stays where it is, so no
healthy screen area is lost. Other monitors are left alone.

This fork targets Windows 11 with an AMD Radeon RX 5700 XT and a damaged AOC
monitor. The user interface is in Slovak.

No account. No telemetry. No administrator rights.

## How it works

A reserved AppBar only moves windows; the Windows 11 taskbar stays at the
physical bottom edge, inside the damage. SafeScreen instead changes the display
path of the selected monitor through the Windows display configuration API
(`QueryDisplayConfig` / `SetDisplayConfig` with virtual modes):

- the monitor keeps receiving its normal signal, for example 1920 × 1080;
- the desktop becomes 1920 × 970 for a 110 px strip;
- the *desktop image region* places that desktop at the top of the signal, and
  the strip below it stays black.

Windows only accepts that desktop size when the monitor's mode list contains
it. When it does not (the usual case), SafeScreen falls back to a scaled variant:
the desktop keeps its full resolution and Windows scales it into the area above
the strip. Everything is visible, but the picture is squeezed vertically by the
strip's share of the height (about 10 % for 110 px on 1080) and is less sharp.
Adding a custom resolution of that size (for example 1920 × 970 in AMD Software
or CRU) and running the trial again may give the sharp variant.

Whether the graphics driver accepts this is checked every time, in three steps:
the path must report virtual-mode support, `SDC_VALIDATE` must accept the
configuration, and after applying it the result is read back and compared. If
any step fails, the picture is left unchanged and SafeScreen says so in a
message, in the tray status and in `SafeScreen.log`.

AMD's own scaling options (GPU scaling modes, HDMI scaling slider) are
symmetric, and ADL documents no off-centre placement for digital outputs, so
SafeScreen does not use them.

The shrunk configuration is never saved to the Windows display database.
SafeScreen re-applies it after sign-in and whenever the monitor comes back, and
a sign-out, a restart or quitting SafeScreen always returns the normal picture.

## Quick start

1. Build `SafeScreen.exe` (see below) and put it in a permanent folder.
2. Run `SafeScreen.exe`. The setup dialog opens on first start.
3. Pick the damaged monitor and enter the strip height in pixels (about 110).
4. Click **Vyskúšať (15 s)**. The shrunk picture is applied as a trial.
5. If the whole desktop and the taskbar are visible above the strip, click
   **Ponechať**. Without that click the picture returns after 15 seconds.

Only a confirmed trial is saved and applied automatically. Confirming also turns
on **Spúšťať po prihlásení do Windows**.

If the driver refuses, the dialog reports that the picture was left unchanged
and offers the old AppBar behaviour as a fallback (windows only; the taskbar
stays at the bottom edge).

## Monitor identity

The monitor is remembered by its EDID (manufacturer, product code, serial
number) and its device path, never by `\\.\DISPLAY1`. Consequences:

- the same AOC on another port is still recognised;
- a different monitor on the AOC's port is not touched;
- while the AOC is disconnected, nothing is changed anywhere.

## Testing on the target PC

`SafeScreen.exe --selftest` checks the matching and geometry logic without any
hardware and writes the result to `SafeScreen.log` (exit code 0 = passed). The
driver behaviour can only be checked on the real machine:

1. Trial: the taskbar sits directly above the strip, the top row of pixels is
   still visible, other monitors did not change.
2. Let a trial run out without clicking: the normal picture returns after 15 s.
3. Confirm, sign out and in again: the shrunk picture comes back by itself.
4. Unplug the AOC and plug it back in: shrunk again within a few seconds.
5. Plug a different monitor into the AOC's port: it shows a normal full picture
   and the tray status says the AOC is not connected. Plug the AOC back:
   shrunk again.
6. **Ukončiť a obnoviť pôvodný obraz** in the tray menu returns the normal
   picture.

If the screen ever becomes unusable during a trial, wait 15 seconds, or sign out
or restart: a trial is never saved. If a confirmed
setting misbehaves at sign-in, start Windows in Safe Mode (autostart entries do
not run there) and run `SafeScreen.exe --uninstall`.

## Command line

```powershell
.\SafeScreen.exe --install
.\SafeScreen.exe
.\SafeScreen.exe --enable
.\SafeScreen.exe --disable
.\SafeScreen.exe --show-settings
.\SafeScreen.exe --selftest
.\SafeScreen.exe --stop
.\SafeScreen.exe --uninstall
```

## Build from source

Requirements: Windows and .NET Framework 4.x with the 64-bit C# compiler.

```powershell
.\build.ps1
```

The build embeds the application manifest and icon into one executable.

## Current limits

- Only a bottom strip is supported, on a monitor that is not rotated and not
  duplicated onto another monitor.
- The strip height is counted in pixels of the signal the monitor receives, and
  the desktop is set to that signal's full width.
- A monitor placed directly below the damaged one would be left with a gap;
  Windows may refuse the configuration in that layout.
- Windows may show an unsigned-app warning because the executable is not
  code-signed.

See the candidate next steps in [ROADMAP.md](ROADMAP.md).

## Trust and privacy

Settings are stored under `HKCU\Software\AWAKE\SafeScreen`. The app makes no
network requests and contains no analytics or advertising. See [PRIVACY.md](PRIVACY.md)
and [SECURITY.md](SECURITY.md).

## Contributing

Bug reports and focused improvements are welcome. Start with
[CONTRIBUTING.md](CONTRIBUTING.md), or use the repository's structured issue
forms for a [bug](https://github.com/allthesedreams/safescreen/issues/new?template=01-bug.yml)
or [feature request](https://github.com/allthesedreams/safescreen/issues/new?template=02-feature.yml).

SafeScreen is available under the [MIT License](LICENSE).
