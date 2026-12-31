# Shade

**English** · [Русский](README.ru.md)

A thin bar on the edge of the screen. Hover it (or press **Alt + AltGr**) and it opens a
small panel with screenshots (and the text in them), screen recording, frequently used text,
notes with reminders, timers, a pomodoro timer, water tracking and a color picker.

- tiny: the exe is about 200 KB; it uses about 20–25 MB of RAM and no CPU while idle
- needs nothing extra: .NET Framework 4.8 is built into Windows 10/11
- English and Russian interface

## Install

1. Download `Shade-Setup-<version>.exe` from [Releases](https://github.com/kAldeshev/Shade/releases).
2. Run it. It installs for the current user only and needs no administrator rights.
   You can choose whether Shade starts with Windows.

The installer is not code-signed. If Windows SmartScreen warns you, click
**More info → Run anyway**.

Requirements: Windows 10 version 2004 or later, or Windows 11.

To uninstall, use **Settings → Apps**. Your data in `%LOCALAPPDATA%\Shade` and your recordings
in `Videos\Shade` are kept.

## Sections

| Key | Section | What it does |
| --- | --- | --- |
| F | Screenshots | last 10 shots, 3 per row (scroll with the wheel or arrows); click — copy; buttons — extract text / edit / pin / open |
| R | Recording | records the screen or an area to MP4, with system sound and the microphone on separate audio tracks |
| Q | Often in use | rows you can add, edit and copy with one click |
| W | Notes | type a line and press Enter to add a note; click — edit, **−** — delete, drag — reorder |
| E | Timers | timers, reminders at a date and time, alert sound |
| T | Pomodoro | focus and breaks in a loop (25 / 5, a long 15-minute break after every 4 focuses); today's count |
| V | Water | daily goal, glass size, reminders to drink; the “How much did you drink?” card — **AltGr + V** |
| C | Colors | pick any pixel on screen; the HEX code goes to the clipboard |
| G | Settings | four sections — *Expanded bar* (scale, width, height), *Collapsed bar* (hide it, length, thickness), *Screenshots & recording* (result card, how long to keep files), *Keyboard shortcuts* (open the bar, screenshot, water, section letters) — plus position, language, date auto-detect, autostart, updates |

Section letters follow the physical key, so they work in any keyboard layout. Change them in Settings → Keyboard shortcuts:
click a section and press a letter (if another section has it, they swap; Backspace restores the default).

## Keyboard

| Keys | Result |
| --- | --- |
| **Alt + AltGr** | open / close the panel with keyboard focus (Settings → Keyboard shortcuts → *Open the bar* sets your own shortcut; Backspace while recording brings Alt + AltGr back) |
| ↑ ↓, then → or Enter | choose a section in the list and open it; ← goes back to the list (the panel opened with the keyboard starts on the list) |
| Letters | switch section |
| Arrows, 1–9/0, Enter | select and copy |
| P / F2 / X / Delete | pin / edit / extract text / delete the selected screenshot |
| F2 | edit the selected row or note |
| A / S | record an area / the screen (Recording) |
| A | add a row (Often in use) |
| Space / S / Delete | start or pause / skip the phase / reset (Pomodoro) |
| Enter / 1 / Delete | a glass / half a glass / remove the last one (Water) |
| **AltGr + V** | the “How much did you drink?” card from any window: 1 — skipped, 2 — half, 3 — a full glass |
| Esc | finish editing, then close |

## Screenshots

| Action | Result |
| --- | --- |
| **Hold AltGr** | select an area → clipboard |
| **Double-tap AltGr** | whole monitor under the cursor → clipboard |
| Hold **Shift** while releasing the selection | open the editor (arrow, box, marker, pen, text, blur) |
| Pin | the shot floats above all windows; wheel — zoom, double-click — copy, right-click — close |

In Settings → Keyboard shortcuts you can switch to a regular shortcut (for example Ctrl+Shift+4: press once for an area,
twice for the full screen).

### Extract text

Click **Extract text** on the card that appears after a screenshot, or in Screenshots select a
shot with the arrows and press **X** (or hover it and click the same button). The text goes to
the clipboard and a card shows how it starts.

The text is read by the recognizer built into Windows: on your computer, without the internet.
Russian and English are read together, so an English word inside a Russian sentence stays in
Latin letters, and codes such as `KX-7340` come out right. Windows reads only the languages
installed in **Settings → Time & language → Language & region**; if none is there, Shade
offers to open that page.

## Screen recording

Before you start, choose whether to record the **system sound** and the **microphone**. Then record
an area you select or the whole monitor. While recording, a small pill at the top of the screen shows the time
and a Stop button. Neither the pill nor the frame appears in the video.

Videos are saved to `Videos\Shade` as MP4 files: H.264 video, plus system sound and microphone as
**separate AAC tracks**. Most players play only the first track; video editors show each track separately.
Settings → Screenshots & recording → *Keep recordings* sets how long to keep videos: always (the default) or 1 / 7 / 30 days.
Older ones go to the Recycle Bin; files you renamed are left alone.

## Notes and reminders

Dates and times written in plain English or Russian are recognized and highlighted:
`tomorrow 9am`, `Fri 6pm`, `Dec 25 10:30`, `in 2 hours`, `завтра в 15:00`, `в пятницу вечером`,
`25 декабря`, `20.12 в 10:30`, `через 20 минут`.

Settings → *Auto-detect dates* (hover the ⓘ next to it for an explanation):
- **Auto** — create a reminder right away
- **Ask** — the note shows a *Remind / No* choice
- **Off** — don't look for dates

In **Timers**, `25 tea` means 25 minutes, and `1.5h`, `30s` and `in 20 minutes` also work.
A date or time such as `tomorrow 9 call Anna` makes a reminder that also appears in Notes.
Notes and reminders are linked both ways. Use the arrow keys to move between the input field, the presets,
the sounds and the list.

## Pomodoro

The classic rhythm, as in Pomofocus, Session and Be Focused: 25 minutes of focus, a 5-minute short break, and a long
15-minute break after four focuses. Change the lengths right in the section (focus up to 60 minutes). The ring shows the time left,
the dots show the focuses done in this set. While a pomodoro runs, the bar on the edge fills — warm for focus,
green for a break.

When a phase ends, the alert sound chosen in Timers plays and a card appears. *Mode*:
**Manual** — every phase waits for your click; **Semi-auto** — breaks start by themselves, focus waits for you;
**Auto** — focus and breaks follow each other. Delete resets the current phase; pressed again, the whole set.
The timer keeps going even if Shade is closed: the end time is saved.

## Water

Set your daily goal (100 ml steps) and the size of your glass (10 ml steps); the number of glasses follows
(change it and the goal follows). Click any number to type your own, then press Enter.
A reminder comes every 30 minutes to 2 hours during the hours you choose (9:00–21:00 by default), only while the
goal isn't reached, counting from your last glass.

The reminder is a card with three glasses: **empty** (skipped), **half a glass** and **full**. Click the one you drank
and Shade records it. The same card opens any time with **AltGr + V** (change it in Settings → Keyboard
shortcuts; Backspace brings back AltGr + V, Delete turns it off). Today's glasses are listed in the section;
remove a wrong one with its ×.

## The bar on the edge

Settings → *Collapsed bar* sets the length (40–300 px) and thickness (3–12 px) of the strip, with a
preview at its real size; the hover area grows with it. *Hide the bar* removes the strip from the screen edge.
Everything keeps working: the open shortcut, AltGr screenshots, timers, and the tray icon (click it to open the panel).

In Settings, Esc, Backspace or ← goes back from a section; clicking Settings again returns to the top.

## Updates

Settings → *Updates* checks [Releases](https://github.com/kAldeshev/Shade/releases) for a newer version.
With *Check automatically* on, Shade looks once a day in the background; a blue dot on Settings
means an update is ready. **Update** downloads the installer and its signature, checks both, installs
the update and starts Shade again. While you are recording the screen, taking a screenshot or editing one,
the update waits until you finish.

Every installer is signed with Shade's release key (`Shade-Setup-<version>.exe.sig` on the release page).
Shade checks that signature with the public key built into it (`src/UpdateKey.cs`): RSA-3072, PSS, SHA-256
over the version and the installer's SHA-256. If the signature or the checksum is wrong, nothing is installed,
even if the GitHub account itself were compromised. Copies not installed by the installer
only open the release page.

## Data

| What | Where |
| --- | --- |
| settings, notes, water, screenshots | `%LOCALAPPDATA%\Shade` (`settings.ini`, `notes.txt`, `water.txt`, `Shots\`, `VideoThumbs\`) |
| recordings | `Videos\Shade` |

## Build

Requires the [.NET SDK](https://dotnet.microsoft.com/download). [Inno Setup 6](https://jrsoftware.org/isinfo.php)
is optional and builds the installer.

```
build.cmd
```

Output: `dist\Shade.exe` and `dist\Shade-Setup-<version>.exe`. `test.cmd` runs the tests.

### Release signing

`build.cmd` signs the installer with `installer\signing.ps1` when the release key is present
(`%USERPROFILE%\.shade-signing\private.key`, encrypted for the Windows account with DPAPI, never in the repository).
Upload `Shade-Setup-<version>.exe` and its `.sig` together; installed copies refuse an update without a valid signature.

| Command | Purpose |
| --- | --- |
| `signing.ps1 -New` | create the key pair once; writes the public key to `src\UpdateKey.cs` |
| `signing.ps1 -Export <file>` | password-protected backup of the private key; keep it somewhere safe |
| `signing.ps1 -Import <file>` | restore the key on another PC or after reinstalling Windows |

If the private key is lost, installed copies can no longer update themselves and need a manual install.

For testing next to a running copy, set `SHADE_DIR` to an empty folder. The test copy then uses its own data
and runs as a separate instance. `SHADE_DEBUG=1` makes Shade's own windows visible to screen capture.
