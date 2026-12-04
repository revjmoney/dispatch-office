<h1 align="center">Dispatch Office</h1>

<p align="center"><b>Your package has arrived.</b><br>
Program No. 9 from the <a href="https://github.com/revjmoney/office-of-useless-software">Office of Useless Software</a>.</p>

<p align="center">
  <a href="https://buymeacoffee.com/revjmoney"><img src="docs/img/buy-me-a-coffee.svg" width="300" alt="Buy me a coffee"></a>
</p>

<p align="center">By Rev. J. Money · <a href="https://jmscnc.com">jmscnc.com</a></p>

> **INTERNAL AFFAIRS NOTICE, CASE 9-D**
>
> The Department of Dispatch has been reported as **useful**. Under Policy 5 of the Office of Useless Software, reports of utility will be investigated. The investigation is ongoing. Until it concludes, the Office regrets to confirm that this program tells you when your long jobs are done, so you can leave the room.

## What the Department does

You start something slow (an image batch in ComfyUI, a song in an audio AI, a video render) and go and make a sandwich. When it is finished, the Dispatch Office rings the front desk bell and a delivery slip appears in the top right corner of your screen: **"Your package has arrived."**, with the file's name, size and how long it was in transit, signed by Doris. **Open** opens the file, **Show in folder** shows it in Explorer, **Sign for it** puts the slip away.

| Service | Detail |
|---|---|
| **Routes** | Standing orders. Give the Department a folder (your ComfyUI `output`, your renders folder) and every finished new file that lands there is delivered. Optional file types (`.png .mp4`) and subfolders. Tray: **Routes**, **Open a new route...**. |
| **Next file in a folder** | One delivery for one job. If the render has already started writing, that counts too. A batch of files arriving together is one slip. |
| **When a program closes** | Pick a running program; the slip comes when it exits. Good for command-line renders. |
| **When a program goes quiet** | For programs that stay open after the job (ComfyUI, audio AI servers): the slip comes once it has been working and has then sat idle, CPU and GPU, for a minute. |
| **The bell** | Rings once per slip, then every 2 minutes until you sign, 5 times at most. **Mute the bell** in the tray keeps the slips and drops the bell. |
| **Batches** | Files that arrive within 30 seconds of each other share one slip ("4 packages have arrived."). |
| **The Manifest** | A log of every delivery, in the tray. |
| **Samples** | **Ring the bell (sample slip)** in the tray. `DispatchOffice.exe /demo` shows every kind of slip; `/sample` shows one. |

**When is a file "finished"?** When it has not changed for 15 seconds **and** no program is still holding it open for writing. A render that pauses for a minute in the middle, with its file still open, is not delivered early. Temporary names (`.tmp`, `.part`, `.crdownload`, names starting with `~` or `.`) are never delivered; when the renderer renames `film.mp4.part` to `film.mp4`, `film.mp4` is.

For overnight jobs, pair it with **No. 8 Overtime Authorization**, which keeps the PC awake until the job is done. The Dispatch Office does not keep anything awake.

## Install

Windows 10 or 11 with .NET Framework 4.6.2 or later, which they include. Install it from the Office's **Front Desk**, or build it with the compiler Windows already has:

```powershell
powershell -ExecutionPolicy Bypass -File .\Build.ps1
```

Then run `DispatchOffice.exe`. It waits in the tray (a small parcel).

## What it really does to your PC

*This section is not a joke.*

- **Exit:** **Ctrl+Alt+Q** closes every window and quits, and so does **Leave** in the tray menu. Ctrl+Alt+Q is shared with the other programs from the Office of Useless Software: one press closes all of them. If a different program has taken the shortcut, the Dispatch Office refuses to start.
- **It only watches. It never changes, moves, renames or deletes a file, and never touches another program.**
- **Folders:** for each route or folder dispatch, Windows tells the program when files change (a `FileSystemWatcher`), and the program also lists the folder every 5 minutes, on a background thread, in case a change was missed. Files found only by that listing count only if they were written after watching began, and files that merely moved (a renamed subfolder) are not new. It reads each new file's name, size and last-written time. To learn whether a writer is finished, it asks Windows to open the file for reading **while refusing to share writing**: Windows refuses that while any program still has the file open for writing. The handle is closed at once and **nothing in the file is read**. Files already in a folder when watching starts are not deliveries unless they change. A file that stays empty, or stays held open without changing for 30 minutes (a database, a log), stops being "in transit" until it changes again. A route folder that disappears (an unplugged drive) is retried every 30 seconds. While a route watches a USB drive, Windows may refuse to "safely remove" it: switch the route off first, or leave (Ctrl+Alt+Q).
- **Programs:** the picker lists running programs with their command lines (from Windows' WMI service), window titles and start times. A watched program is looked at every 5 seconds: whether it still runs (and is still the same program, not a new one that got its process number), its CPU time, and its GPU use from Windows' own "GPU Engine" performance counters. The program's child processes count too. "Quiet" means under 3% of one CPU core and under 3% GPU for 60 seconds, after having been over 10%.
- **Saved data:** `%LOCALAPPDATA%\DispatchOffice\settings.txt` (your routes: name, folder, file types, subfolders, on or off; mute; the slip number) and `manifest.txt` (the last 500 deliveries: time, full path or program name, size). Dispatches for a single job are not saved; quitting cancels them.
- **Sound:** a doorbell and a rubber stamp, about 2 seconds, made by the program itself. Nothing is downloaded.
- **Windows:** slips stay on top and never take keyboard focus, so typing elsewhere is not interrupted. They stack down from the top right of the main monitor (the bottom right belongs to No. 8 Overtime Authorization).
- **Quiet hours:** honors the Department of Quiet Hours (see the catalog's [quiet protocol](https://github.com/revjmoney/office-of-useless-software/blob/main/docs/quiet-protocol.md)), Id `DispatchOffice`. While it says Dispatch is quiet, deliveries are still logged in the Manifest but no slip appears and the bell does not ring; two minutes after quiet ends, **one** slip lists everything that arrived ("While the office was quiet, 3 packages arrived.") and the bell rings once. Samples and things you ask for from the tray still happen. Without Quiet Hours nothing changes.
- **No network, no telemetry, no autostart, no installer, no admin rights.** The only link is **About the Dispatch Office**, which offers to open the Office's catalog in your browser when you ask.
- **Removal:** run `DispatchOffice.exe /forget` (or **Forget my settings** in the tray menu) to delete that folder, then delete the program.

## Status

**Pre-release.** The automated tests pass with a simulated pair of monitors (one at 125%), a simulated disk and simulated programs, and windows placed off-screen. On one real PC: a file written and then held open was not delivered while held and was delivered a second after it was closed; a busy program was reported quiet a minute after it went idle, and a closed one within a second. GPU readings were checked to arrive, but not yet against a real GPU render.

```powershell
powershell -ExecutionPolicy Bypass -File .\Test.ps1
```

## Support

Deliveries are free. Coffee is not.

<p align="center">
  <a href="https://buymeacoffee.com/revjmoney"><img src="docs/img/buy-me-a-coffee.svg" width="300" alt="Buy me a coffee"></a>
</p>

For products that do something, visit **[jmscnc.com](https://jmscnc.com)**.

## License

[GPL-3.0](LICENSE). Copyright © 2026 Rev. J. Money, [jmscnc.com](https://jmscnc.com).
