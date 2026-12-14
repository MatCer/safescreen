# Changelog

All notable SafeScreen changes are documented here.

## 2.1.0 — 2026-12-14

- Falls back to scaling the full-resolution desktop into the area above the
  strip when Windows rejects the reduced desktop size (error 31 on the RX 5700 XT
  with an AOC 24G2).

## 2.0.0 — 2026-12-14

- Shrinks the output of one selected monitor above a damaged bottom strip, so
  the taskbar moves too. Uses the Windows display configuration API.
- Setup asks for the damaged monitor and the strip height in pixels.
- Trial with automatic revert after 15 seconds unless confirmed.
- Remembers the monitor by EDID and device path instead of `DISPLAY1`; other
  monitors are never changed.
- Re-applies after sign-in and when the monitor is reconnected.
- Leaves the picture unchanged and reports it when the driver refuses.
- Slovak user interface.
- Removed the left and top margins, the profiles, the visual pickers and the
  hard-coded 1920 × 1200 mode switch. The AppBar remains as an optional
  windows-only fallback.

## 1.4.1 — 2026-09-10

- Added a visible **Start with Windows** toggle to the tray menu.
- Kept autostart scoped to the current Windows user.
- Preserved the last selected margins across sessions.

## 1.4.0 — 2026-09-10

- Added the full-screen visual area picker.
- Added tray profiles, enable/disable controls, and layout recovery.
- Added branded iconography and the compact visual fallback editor.
- Published the first standalone Windows release.
