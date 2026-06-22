# WebM Auto-Convertor

A Windows 10/11 background **service** that watches a folder and automatically converts any
incoming `.webm` file to MP4 (or another configured container) at visually-lossless quality,
writing the result into an output subfolder. It reacts instantly to new files and uses
near-zero CPU while idle.

- **Event-driven** — `FileSystemWatcher` (near-zero idle load), with a readiness gate so a file
  that is still being copied/downloaded isn't converted half-finished.
- **Visually-lossless by default** — H.264 (`libx264`) CRF 18, preset `slow`, AAC 192k,
  `+faststart`, `yuv420p`. HEVC and other containers configurable.
- **Robust** — bounded work queue, retry with backoff, `failed\` folder for bad inputs, a
  periodic reconciliation sweep that catches any missed events, an idempotency ledger, and
  atomic output (temp `.part` → move) so partial files never appear as finished.
- **Self-contained** — publishes to a single `.exe` (no .NET runtime needed on the target) with
  a bundled `ffmpeg.exe`.

## For the end user (no dev tools needed)

You get a zip (`WebmAutoConvertor-x.y.z.zip`). The build is self-contained — **no .NET runtime,
no ffmpeg, nothing to install separately.**

1. Extract the zip anywhere.
2. Double-click **`Install.cmd`** and approve the admin (UAC) prompt.
3. Pick the folder to watch in the dialog, and choose whether to delete originals.

Done — the service installs, starts, and auto-starts at every boot. Drop a `.webm` into the watch
folder; the converted `.mp4` appears in its `converted\` subfolder. Logs:
`%ProgramData%\WebmAutoConvertor\logs`.

To remove it later, double-click **`Uninstall.cmd`** (your video folders are left untouched).

The installer picks the service identity automatically: a **neutral** folder (e.g. `C:\WebmInbox`)
runs as **LocalSystem**; a folder under your **user profile** (e.g. `C:\Users\you\Downloads`) runs
as **your account** (it asks for your Windows password), because `LocalSystem` can't reliably reach
OneDrive-redirected personal folders.

## For developers (building the package)

Prerequisites: **.NET 8 SDK** (`winget install Microsoft.DotNet.SDK.8`) and PowerShell.

```powershell
.\scripts\fetch-ffmpeg.ps1     # download + checksum-verify the bundled ffmpeg into .\ffmpeg
.\scripts\publish.ps1          # self-contained single-file build -> .\publish
.\scripts\package.ps1          # assemble .\dist\WebmAutoConvertor + WebmAutoConvertor-1.0.0.zip
```

Hand the zip from `.\dist` to the user. The installer scripts (`installer\Install.cmd`,
`Install-Service.ps1`, …) are bundled into the package automatically.

### Console mode (testing without installing)

The same executable runs in the foreground and behaves exactly like the service. Override settings
with environment variables (`Converter__WatchFolder=...`) or edit `appsettings.json` next to the exe.

```powershell
.\publish\WebmAutoConvertor.exe
```

### Silent / scripted install

`Install-Service.ps1` also runs non-interactively (from an elevated shell):

```powershell
.\installer\Install-Service.ps1 -SourceDir .\publish -WatchFolder C:\Users\you\Downloads -DeleteOriginal $true -Silent
```

## Configuration

`appsettings.json` (next to the exe) under the `Converter` section:

| Key | Default | Meaning |
|---|---|---|
| `WatchFolder` | `C:\WebmInbox` | Folder monitored for new `.webm` files. |
| `OutputFolder` | `<WatchFolder>\converted` | Where converted files are written (must be outside the watch tree if it would create a loop). |
| `Format` | `mp4` | Output container: `mp4`, `mkv`, `mov`, … |
| `VideoCodec` | `libx264` | `libx264` (H.264) or `libx265` (HEVC). |
| `AudioCodec` | `aac` | Audio codec, or `copy` to passthrough. |
| `Crf` | `18` | Quality. Lower = better/larger. 18 ≈ visually lossless for x264 (use ~20 for x265). |
| `Preset` | `slow` | x264/x265 speed/efficiency preset. |
| `AudioBitrateKbps` | `192` | AAC bitrate. |
| `DeleteOriginal` | `false` | Delete the source `.webm` after a verified successful conversion. |
| `OnConflict` | `rename` | When the output already exists: `rename`, `overwrite`, or `skip`. |
| `MaxConcurrentConversions` | `1` | Parallel encodes (capped to CPU count; 1 is best for `preset slow`). |
| `ProcessExistingOnStartup` | `true` | Convert `.webm` files already present when the service starts. |
| `IncludeSubdirectories` | `false` | Watch subfolders too. |
| `PollIntervalMs` / `StableChecks` | `500` / `2` | Readiness gate cadence. |
| `ReadinessTimeoutSec` | `1800` | Give up waiting for a file to finish copying, then route to `failed\`. |
| `MaxRetries` / `RetryBackoffSec` | `3` / `10` | Transient-failure retry policy. |
| `ReconciliationIntervalSec` | `300` | Safety-net rescan interval for missed events. |
| `ProcessPriority` | `BelowNormal` | ffmpeg CPU priority, to keep the desktop responsive. |
| `FfmpegPath` | `""` | Override path to ffmpeg.exe (empty = bundled). |
| `ExtraFfmpegArgs` | `[]` | Extra ffmpeg arguments inserted before the output. |

> **Note on "without quality loss":** WebM (VP8/VP9) → MP4 (H.264) is always a re-encode. CRF 18 is
> *visually* lossless (indistinguishable to the eye) at a sensible file size. For mathematically
> lossless output set `Crf` to `0` (very large files).

## How it works

```
.webm dropped  ─►  FileSystemWatcher ─►  readiness gate ─►  bounded queue ─►  ffmpeg ─►  *.mp4
   (instant)        + reconciliation       (size/lock        (N consumers)     (.part → atomic
                      safety sweep          stable)                              move; verify;
                                                                                 optional delete)
```

Editing `appsettings.json` while running hot-reloads settings (changing `WatchFolder` rebuilds the
watcher). On a `Crf`/`Preset` change, only future conversions are affected.

## Licensing

`ffmpeg.exe` is fetched from a third-party static build (gyan.dev by default) and is licensed under
the GPL/LGPL. It is not part of this repository.
