# AudioLab

AudioLab is a standalone digital audio workstation written in C# with [HartsyInference](https://github.com/HartsyAI/HartsyInference).
Run it locally or deploy it behind an authenticated reverse proxy. AudioLab owns its projects and lifecycle.

On a shared GPU, set `AudioLab__Transcription__SharedDevice=true` to require verified device admission.
Until a capacity probe is available, use `AudioLab__Transcription__Device=cpu` for shared setups.

## Read first

- [DESIGN.md](DESIGN.md): what AudioLab is, the architecture decisions, the open questions and the roadmap.
- [AGENTS.md](AGENTS.md): how work is done here and the code style, for people and for coding agents.

## Install and launch

Download the [Windows installer](scripts/Install-AudioLab.ps1) or the [macOS and Linux installer](scripts/install-audiolab.sh).
Review the script and run it on the computer where you use your browser. Install Git and the .NET 10 SDK first.
On Windows, right-click Install-AudioLab.ps1 and choose Run with PowerShell. On macOS or Linux, run
`sh install-audiolab.sh` in the download directory. The shell installer also requires curl.

The first run clones [AudioLab 56176b4](https://github.com/HartsyAI/AudioLab/tree/56176b47f3623f1eaa912e589ce71a4c70b62616) with the arrangement clipboard into `%LOCALAPPDATA%\HartsyAI\AudioLab-DAW` on Windows or
`~/.local/share/HartsyAI/AudioLab-DAW` on macOS and Linux, builds it and starts it on http://127.0.0.1:5280.
The launcher enables shared-device safeguards and uses CPU transcription. It prints the server process ID and
a stop command. Keep the installer to launch again. It reuses the running desktop app or the verified checkout.
It never updates an existing checkout. Pick an unused folder with `-InstallDir` on Windows or the
`AUDIOLAB_INSTALL_DIR` environment variable on macOS and Linux for a separate installation.
To start without opening a tab, use `-NoOpen` or `AUDIOLAB_NO_OPEN=1`.

### Upgrade an earlier installation

Stop the running desktop using the stop command printed at launch. A script will reuse any running
AudioLab desktop on port 5280, even an older version. Download the new script and choose an unused folder.

```powershell
.\Install-AudioLab.ps1 -InstallDir "$env:LOCALAPPDATA\HartsyAI\AudioLab-56176b4"
```

```sh
AUDIOLAB_INSTALL_DIR="$HOME/.local/share/HartsyAI/AudioLab-56176b4" sh install-audiolab.sh
```

Reuse the same command to reopen this version. Check `checkout.txt` in that folder for the installed commit.
The old checkout stays intact. Projects live outside the installation. Keep the same storage settings
and verify your projects reopen before retiring the old installation.

The DAW runs independently of SwarmUI. When a Send is waiting, return to SwarmUI and choose Retry.
To use the latest source directly, follow the build and run instructions below.

## Build

Requires the .NET 10 SDK.

```bash
dotnet restore
dotnet format AudioLab.slnx --no-restore --verify-no-changes
dotnet build -c Release --no-restore
dotnet test -c Release --no-build
```

The build treats warnings and code-style violations as errors, and CI runs the same four commands.

## Run

The server builds and serves the UI. Start it and open <http://127.0.0.1:5280>:

```bash
dotnet run --project src/AudioLab.Server -c Release
```

Projects are stored under the user's local application data folder; `AudioLab__Storage__Root` names another folder, and
`--urls` another address. One server at a time holds a store folder.

## Receive audio from SwarmUI

With the local app running at `http://127.0.0.1:5280`, use **Send to AudioLab** on an audio result in SwarmUI.
Open or create a project, select a new or existing audio track and check the sender and filename before confirming.
The file enters Media and becomes a clip at the start of the timeline. Cancel discards the offer.
A browser offer lasts five minutes and accepts one file up to 128 MiB. Compressed audio requires the optional decoder.
No account credentials or project data cross between the apps.

## Copy, cut and paste a range

Choose **Range tool** and drag over clips or choose **Set range**. Use **Copy** or **Cut**, select the
same number and kinds of tracks at the destination, then choose **Paste**. The new range's start
sets the placement. Its end does not stretch the copied material. Grid and Slip layer the copies over
existing clips. Shuffle opens a gap the length of the original selection. Undo reverses one paste.
The selection belongs to this project connection and clears when you leave or reconnect.

## Measure a physical loopback on Windows x64

The optional developer probe runs from a source checkout. The editor does not start native streams.
List the available WASAPI endpoints, ASIO driver names and MIDI inputs without starting capture.

```powershell
dotnet run -c Release --project tests/AudioLab.DeviceCheck -- list
```

Patch line output 1 to line input 1 on the same interface. Disable input monitoring, direct monitoring
and Windows Listen. Disconnect speakers and headphones from that path. Start at low output gain.
Choose a stereo pair that supports 48 kHz. Use the full quoted IDs from the list or an ASIO driver name.
Run only the command for the path you want to measure. The final argument enables audio.

```powershell
dotnet run -c Release --project tests/AudioLab.DeviceCheck -- wasapi "INPUT_ID" "OUTPUT_ID" 128 --emit
dotnet run -c Release --project tests/AudioLab.DeviceCheck -- asio "DRIVER_NAME" 128 --emit
```

The probe requests exclusive access for five seconds. It emits five short bursts at about −36 dBFS on
the left channel and retains the first four seconds of left input in memory only. It never routes input
back to output. Each reported delay includes the full round trip. Record the device, driver, buffer size
and all five delays. Exit 0 requires every return within 576 frames (12 ms). Exit 1 means a longer
round trip. Exit 2 means no reliable result or an unsupported configuration. Retry with a buffer the
driver accepts if necessary. A digital software loop cannot verify the analog path.

## License

[MIT](LICENSE)
