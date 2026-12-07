# Flint

A Dynamic Island for the MacBook notch. It sits around the camera housing and shows what's playing, with a spinning album art pill and a waveform while music plays. Hover over it to open the full player with a scrubber and playback controls.

On Macs without a notch, the island appears at the top of the screen only while something is playing.

## Install

1. Download `Flint.zip` from the [latest release](https://github.com/on1yphoen1x/flint/releases/latest).
2. Unzip it and drag Flint into Applications.
3. Open it. The first time a song plays, macOS asks to let Flint control Music or Spotify. Click OK.

macOS blocks Flint the first time you open it. See the next section.

Flint updates itself from the menu bar icon.

## Opening it for the first time

Flint is self-signed rather than signed through the Apple Developer Program, so macOS blocks it the first time with a message that Apple could not verify it is free of malware. You only need to allow it once, and updates keep working after that.

1. Open Flint from Applications. When the warning appears, click **Done** (not Move to Bin).
2. Open the Apple menu > **System Settings** > **Privacy & Security**.
3. Scroll down to **Security**. Next to the message saying Flint was blocked, click **Open Anyway**.
4. Enter your Mac password or use Touch ID, then click **Open Anyway** again.

The Open Anyway button only shows for about an hour after the warning. If it's missing, open Flint again and go straight back to Privacy & Security. On macOS 15 and later, right-clicking the app and choosing Open no longer skips the warning.

Or, in Terminal:

```sh
xattr -dr com.apple.quarantine /Applications/Flint.app
```

## Supported players

Apple Music and Spotify.

## Flint for Windows

Windows PCs have no notch, so Flint sits as a small black pill at the top centre of the screen. Hover over it to open the player and Ember controls. Right-click the Flint icon by the clock for settings: move it above the taskbar, pick a monitor, show it only while something is playing, or hide it during fullscreen games.

1. Download `Flint-Windows.exe` from the [releases page](https://github.com/on1yphoen1x/flint/releases) (the newest release whose name starts with "Flint for Windows").
2. Open it. If Windows shows "Windows protected your PC", click **More info**, then **Run anyway**.
3. Flint installs itself, adds a Start menu shortcut and opens when Windows starts.

Media works with any app that shows Windows media controls, including Spotify, Apple Music, browsers and VLC. Flint updates itself from the tray icon.
