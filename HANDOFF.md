# HANDOFF: Corbie

Written on 2026-12-16 for a fresh Claude Code session. It describes the repository at commit `be09156`, the commit the 1.0.0 release points to. Statements are tagged **[verified]** (checked, with how), **[not verified]** or **[assumption]** (read from code or remembered, never tested). Untagged lines describe files you can open yourself.

**Start here:** run the commands in section 3 (this file may be older than the repository), read section 8, and begin section 9 once the owner has confirmed the priority. "The owner" is the person who runs this project and the test machine.

## 1. GOAL

**What Corbie is.** A Windows 11 desktop program (WPF, .NET 10) that turns a webcam into an anime-inspired *crow substitution* (Karasu Bunshin). The person bursts into hundreds of animated 3D crows; the crows fly away and leave the real, empty room (the body is replaced pixel for pixel by a recorded "clean plate" of the empty room); a hand seal, **F11**, a hotkey or a button brings the person back. The result is published at 1280×720, 30 fps through a DirectShow virtual camera, **Corbie Virtual Camera**, which Teams, Zoom, Discord, Telegram Desktop and Google Meet can select (by hand). Everything runs locally: person matting with Robust Video Matting on ONNX Runtime (DirectML), hand seals with MediaPipe models. The microphone is not touched. The only outgoing connection is the update check against this repository's GitHub releases.

**Origin and licence.** Derived from **Vision 2.1.1** by Adam Osmański (`adamosmanski/Vision`, GPL-3.0; fork point `6a6ce0f`) and maintained separately as `jxctrl/Corbie` (GPL-3.0). Code namespaces and project folders deliberately keep the `Vision.*` names so that changes from Vision stay easy to merge.

**Direction.** Corbie 1.0.0 is published. The owner wants **regular releases about every few weeks**, each with a tight scope: no redesign, no unrelated refactoring, no re-investigation of what is already verified. Wishes for the coming releases, none started: higher camera resolutions and maximum camera quality; better image quality and camera processing; further reduction of traces while hidden; calibration reliability; performance and usability.

## 2. CURRENT STATE

**Release status**

- **Corbie 1.0.0**, the first official release, published 2026-12-16 as a normal (not pre-release) release flagged *latest*: <https://github.com/jxctrl/Corbie/releases/tag/v1.0.0>. Assets: `Corbie-Setup-1.0.0.exe` (127,954,942 bytes, SHA-256 `C6D89A47620C92D20FBCF3A7C23F75F0C4DBA092F4F29F30B79D81A578B57C7F`) and its `.sha256`. The installer was built from `5d6666c`; tag `v1.0.0` points to `be09156` (documentation-only commits in between). Not code-signed. **[verified 2026-12-16]** The public download is byte-identical to the build that was tested, and GitHub's asset digests equal the local hashes.
- **2.2.0 preview:** pre-release "Corbie 2.2.0 (experimental preview)", tag `v2.2.0` pointing to `a8d64b5`. Development history; keep it unchanged and do not delete it. The in-app updater skips pre-releases.

**What works** (exact builds and numbers: `README.md` → [What has been tested](README.md#what-has-been-tested), `CHANGELOG.md` → *Verified*)

- The effect, hidden-stays-hidden, hand seal and F11: **[verified 2026-12-16]** in one live test (preview build `2.2.0+a8d64b5`, one laptop, one room, built-in webcam, about 16 minutes). 27 transitions (21 by seal, 6 by F11) all completed, no automatic reappearance, about 30 fps (average 29.9), no frozen output.
- Installer: **[verified 2026-12-16]** install of 1.0.0 over the preview, uninstall, and a fresh install on the owner's PC (Vision 2.1.1 installed there) each ended in the expected state. The installed program lists *Corbie Virtual Camera* in Windows and in Edge (1280×720, 30 fps), shows "Corbie 1.0.0" in Settings, and an F11 vanish and return ran in a short scripted test. The real "Check now" showed "You have the latest version (1.0.0)".
- Unit tests: 148 desktop + 11 protocol pass **[verified 2026-12-16 at `5d6666c`; not re-run since, only documentation changed afterwards]**.
- Zoom, Microsoft Teams, Discord, Telegram Desktop and Google Meet worked with Corbie **[reported by the owner on 2026-12-16, not observed by Claude]**, using the *preview* build before the camera was renamed; app versions were not recorded.

**State of the owner's PC** **[verified 2026-12-16, read again after the release]:** Corbie 1.0.0 (in `C:\Program Files\Corbie`) and Vision 2.1.1 are both installed, and the shared camera registration points to Corbie's `softcam.dll`, which is byte-identical to the one in this repository. So a build from source there needs **no** `regsvr32`; never run the installed Corbie and a build from source at the same time; if the camera's registration or name breaks, run Corbie's installer again.

**Broken or limited** (full list: `README.md` → [Known limitations](README.md#known-limitations))

- **Faint traces follow the hands while hidden.** Seen live and measured (section 7). Not solved and not claimed solved anywhere.
- **Calibration can fail.** The first attempt failed in the live test, the second worked. The reason is unknown: the trigger log records the calibration phase, not the message shown to the user.
- **The virtual camera driver is shared with Vision** (same filter CLSID, same `softcam.dll`). The two programs must not run at the same time. Installing, repairing or uninstalling Vision can reset the camera's name to "DirectShow Softcam" or remove it; running Corbie's installer again restores it. A separate identity would need a rebuilt Softcam; the repository holds only the binary (`third_party/softcam`), the MIT-licensed source is upstream.
- Output is fixed at 1280×720, 30 fps. DirectShow only, so 64-bit applications only. Tested on Windows 11 x64 only. Installer and executables are not code-signed. The plate is a still picture, so things that move in the empty room look frozen. The hand seal can miss or misfire; F11 is the reliable fallback. ONNX Runtime's Windows trace events are not switched off. In a dim room the built-in webcam itself delivered only about 10 fps (measured; camera-limited).
- The optional Android app (`src/Vision.Mobile`) was never built or tested here and still carries the original project's package id. Vision 3.0.0 (Linux port, shared core, its own gesture trigger) is **not** merged.

## 3. GIT STATE

Captured on 2026-12-16 **before this file was committed**: the commit that adds it follows `be09156` directly and contains only this file, so the HEAD below is its parent. Re-check before acting:

```powershell
git status -sb
git log --oneline -5
git ls-remote --heads --tags origin
```

| Item | State **[verified 2026-12-16 with `git` and `git ls-remote`]** |
|---|---|
| Repository | <https://github.com/jxctrl/Corbie>, public, GPL-3.0, default branch `corbie`, no longer a fork (GitHub API: `fork: false`) |
| Branch and HEAD | `corbie`, `be091568c31b5ffc26dc3a86f6807e54f7a8cf4a` "docs: say the five apps were checked with the preview build, before the camera was renamed" (the parent of the commit that adds this file) |
| Remote sync | tracks `origin/corbie`, 0 ahead, 0 behind; GitHub's `corbie` is the same commit |
| Latest release tag | `v1.0.0`, annotated (`c49fafc`), points to `be09156`, exists on GitHub |
| Uncommitted changes | none at capture, apart from this new file |
| Other remote refs | `main` and `dev` = `0074e05` (the original project's Vision 3.0.0, kept unchanged); tags `v2.1.0` `d0bd0a6`, `v2.1.1` `52cf8d0`, `v2.2.0` `a8d64b5`, `v3.0.0` `0074e05` |
| History | 13 commits since the fork point `6a6ce0f`, all with GitHub no-reply author and committer e-mails; 123 files changed (+10,602, −1,331) |

Order of the later commits: `a8d64b5` (the preview, tag `v2.2.0`), then `fecc5f3` (test only), `4f27b0f` and `53cef6c` (docs), **`5d6666c` (the 1.0.0 change: camera name, version, installer script, tests)**, then five documentation-only commits `ecac7e1`, `ca3b1a5`, `1e22863`, `6e3bbff`, `be09156`.

**Traps**

- **In the original working copy only:** local `main` is `6a6ce0f` (the old fork point), while `origin/main` is `0074e05`. Work on `corbie`; never push that local `main`.
- **In the original working copy only:** the tags `v0.1.0` and `v2.0.0` (the original project's) exist locally but no longer on GitHub. They disappeared from GitHub after the repository left the fork network, cause unknown **[not verified]**. Never push or delete them without approval. The same copy lacks `v2.2.0`, which exists on GitHub because the release created it (`git fetch --tags` brings it in).
- Remote `upstream` is the original Vision with its push URL set to `DISABLED`. Keep it that way.
- No history rewrite, no force-push, no deleting branches, tags or commits.
- A fresh clone has no commit identity: use the owner's GitHub no-reply address, never a personal e-mail.

## 4. FILES INVOLVED

Paths are relative to the repository root. The program lives in `src/Vision.Desktop/` (namespace `Vision.Desktop`).

**Behaviour**

| File | What it does |
|---|---|
| `Effects/Teleport/TeleportEffect.cs` | State machine `Visible, Vanishing, Gone, Appearing`; raises an event with old state, new state and the reason after every change (these become the `state` lines of the trigger log) |
| `Effects/Teleport/TeleportController.cs` | Turns a trigger (seal, hotkey, F11, window button) into an outcome; refuses when there is no plate or no compositor (`TeleportReadiness`) |
| `Effects/Teleport/Styles/CrowSwarmTeleportStyle.cs`, `Effects/Teleport/Crows/*` | Karasu Bunshin 3D crow swarm: Direct3D 11 instanced renderer, procedural crow model, flock logic. `CrowTeleportStyle.cs` is the 2D sprite fallback; the other styles come from Vision |
| `Effects/Concealment/PlateConcealment.cs` | Replaces the whole person region with the clean plate (matte widened, region grown through pixels that differ from the plate, feathered outer edge, gain and offset fitted far from the person, residual on a ring). Tunables at the top; computes the `leak` value |
| `Effects/Concealment/RoomCalibration.cs`, `RoomPlate.cs` | Empty-room calibration (phases Idle, WaitingForEmptyFrame, Capturing, Building, Done, Failed) and the stored per-camera plate |
| `Effects/Concealment/InpaintConcealment.cs`, `PushPull.cs` | `InpaintConcealment` comes from Vision 2.1.1 and is now used only by the offline tool; `PushPull` (push-pull interpolation) is used by `PlateConcealment` |
| `Video/FramePipeline.cs`, `BackgroundCompositor.cs`, `LatestMailbox.cs`, `OutputFormat.cs` | Camera frame to virtual camera: one processing thread fed by a "newest frame wins" mailbox; the compositor runs matting and concealment (the matte is refreshed at about 15 Hz while the effect runs or the person is hidden, `ReuseMatte`); `OutputFormat` fixes 1280×720 at 30 fps |
| `Segmentation/BackgroundMatter.cs`, `Gpu/GpuAdapters.cs` | Robust Video Matting through ONNX Runtime: GPU (DirectML, high-performance adapter) at 1280×720, CPU at 640×360 |
| `Gestures/*` | `HandTracker` (MediaPipe palm and 21 landmarks), `HandSealRecognizer` (tiger seal default, two-palms experimental, custom), `SealHoldTracker` (hold, grace, cooldown, release), `SealDetectionService` (background thread) |
| `Services/GlobalHotkeyService.cs`, `TriggerLog.cs`, `UpdateService.cs`, `StartupService.cs` | Global hotkey (configurable, default Ctrl+Shift+V) and fixed F11; opt-in diagnostics log; release check; start with Windows |
| `VirtualCam/SoftcamCamera.cs`, `SoftcamNative.cs` | Camera display name `DeviceName` and the rule `IsOwnDevice` that keeps the virtual camera (and the preview's old name "Vision Virtual Camera") out of the source list; P/Invoke into `softcam.dll` (`scCreateCamera(width, height, fps)`) |
| `Sources/LocalCamera.cs`, `Networking/*` | Webcam capture (picks the format nearest 1280×720, width up to 1920, at least 25 fps); phone-source listeners (TCP 5000, UDP 5001) opened only while the phone source is selected |
| `ViewModels/*`, `Views/MainWindow.xaml`, `Localization/*` | UI logic (`MainViewModel` writes the `perf` log line, `BackgroundsViewModel` drives calibration, `UpdatesViewModel`); 11 languages (neutral English `Strings.resx` plus cs, de, es, fr, it, ja, pl, pt, tr, zh-Hans) |
| `AppLinks.cs`, `AppPaths.cs`, `Settings/AppSettings.cs` | GitHub owner and repository used by the updater and the About link; data folder `%AppData%\Corbie` (override `CORBIE_DATA_DIR`); `settings.json` (`UpdateMode` 0 automatic, 1 notify only (default), 2 off) |
| `Assets/Models/*.onnx` | Robust Video Matting MobileNetV3 and the two MediaPipe hand models (binary files) |

**Packaging and tools**

| File | What it does |
|---|---|
| `installer/corbie.iss` | Inno Setup 6 script. AppId `{D420B81F-DBB1-4C34-8E4A-3CCAC0880397}`, administrator, `C:\Program Files\Corbie`. Runs `regsvr32 /s softcam.dll`, then the rename script; adds private-network firewall rules "Corbie (frames)" and "Corbie (discovery)"; installs the Visual C++ runtime only if missing. On uninstall: if Vision's uninstall entry and its `softcam.dll` exist, registers Vision's copy again (name returns to "DirectShow Softcam"), otherwise `regsvr32 /u`; asks whether to delete `%AppData%\Corbie`. `#define AppVersion` is only a fallback; the build script passes the version |
| `tools/Build-Installer.ps1` | Self-contained win-x64 Release publish into `artifacts\pc`, completeness check, Microsoft Visual C++ redistributable download with signature check, Inno compile, `.sha256` file |
| `tools/Rename-VirtualCamera.ps1` | Writes the camera's `FriendlyName` (64-bit registry view; this is what apps display); default "Corbie Virtual Camera"; `-NoElevate` is used by the installer |
| `tools/Vision.EffectLab/`, `tools/Vision.TestSender/` | Offline renderer and benchmark (`--conceal plate`, `--icon`, `--seal`, `--gallery`, `--bench-room`; needs a video, keep private footage local) and a fake phone sender |
| `third_party/softcam/` | `softcam.dll` (binary, MIT, unmodified, SHA-256 `2E09E397DB2534F2FB1182A4A02DF330277987391DA809E0F3C3EAA55B944BCF`) and its licence |

**Tests, configuration, documentation**

- `tests/Vision.Desktop.Tests/` (synthetic data only; `UiContractTests` reads source files through `[CallerFilePath]`) and `tests/Vision.Protocol.Tests/`.
- `Directory.Build.props` (single source of the version, copyright lines, deterministic build, `PathMap`), `global.json` (SDK 10.0.403, roll-forward latestFeature), `Vision.slnx` (everything, needs Android workloads) and `Vision.Windows.slnf` (Windows app, tools, tests), `.gitattributes` (LF in the repository, `core.autocrlf=true` on this machine), `.editorconfig`.
- `README.md` and `README.pl.md`, `CHANGELOG.md`, `docs/USAGE.md` (install and per-app camera selection), `SECURITY.md`, `CONTRIBUTING.md`, `LICENSE`, `THIRD-PARTY-NOTICES.md` (and `.pl.md`), `.github/ISSUE_TEMPLATE/*` (bug report, test report), `.github/pull_request_template.md`. There are **no CI workflows**.

**Build, test, run** (clone to a **short path**, see section 6):

```powershell
dotnet build Vision.Windows.slnf -c Release
dotnet test  Vision.Windows.slnf -c Release
powershell -ExecutionPolicy Bypass -File tools\Build-Installer.ps1   # needs Inno Setup 6; -InnoSetup <ISCC.exe> if not found
```

Running from source needs the camera registered once (administrator prompt: `regsvr32 third_party\softcam\softcam.dll`) on a PC where neither Corbie nor Vision is installed. Where one of them is installed the camera is already registered, and registering from a clone would point it at the clone's folder and reset its name (see section 2). The first `dotnet` on PATH may be runtime-only; the build script looks for an SDK by itself. Not in the repository, and possibly gone with the previous session: the build output, test scripts and notes in temporary folders. The methods are described in sections 7 and 8.

## 5. CHANGES MADE

Present in HEAD **[verified 2026-12-16: `git diff --stat 6a6ce0f..HEAD`, `git ls-files`]**. Details: `CHANGELOG.md`.

- **Clean-plate concealment:** `RoomCalibration`, `RoomPlate` and `PlateConcealment` replace the person with a recorded plate. The old classes `LearnedBackgroundConcealment` and `CleanPlateConcealment` are removed (absent from `git ls-files`). Without a plate the vanish is refused.
- **Hidden stays hidden:** a two-state controller without timers (`TeleportEffect`, `TeleportController`). Covered by `TeleportPersistenceTests` and `FramePipelineHiddenStateTests`.
- **3D crow swarm** (GPU, instanced, two levels of detail) with the original 2D sprite version kept as fallback.
- **Triggers:** hand-seal detector, configurable global hotkey, fixed F11, T key in the window; one seal gives one transition.
- **Pipeline:** "newest frame wins" mailbox (the old design halved the frame rate), matting at full 720p on the GPU, last frame re-run through the effect for slow cameras, phone listeners only on demand, built-in webcam as default source.
- **Diagnostics:** `TriggerLog` (`CORBIE_TRIGGER_LOG=1`, numbers only, never images) and `CORBIE_DATA_DIR`.
- **Updater** reads this repository's releases, skips drafts and pre-releases, and defaults to notify only.
- **Identity and packaging:** name, icon (original, from the procedural crow model), `AppLinks`, installer, `Build-Installer.ps1`, `Rename-VirtualCamera.ps1`, firewall rules, notices, `SECURITY.md`, `CONTRIBUTING.md`, `Vision.Windows.slnf`.
- **1.0.0 (`5d6666c`):** camera renamed to "Corbie Virtual Camera" (`SoftcamCamera.DeviceName`, legacy-name rule, `DefaultCameraTests`, rename script default, installer), version set to 1.0.0 in `Directory.Build.props`.
- **Documentation after the code:** `docs/USAGE.md` (new), README sections *Installation and usage* and the test results, `CHANGELOG.md` 1.0.0, all with the claim that the five apps were checked with the preview build before the rename.

## 6. FAILED ATTEMPTS

Only items with evidence. Do not repeat these.

- **FAILED: learning the empty room while the person moves** (the old concealment). It left a body-shaped smudge in the hidden picture (seen in an offline comparison on a phone-recorded clip, by eye). Replaced by the calibrated plate; the classes were removed. Do not bring back background learning while hidden.
- **FAILED: a numeric "ghost" metric computed offline.** It was too noisy to quote. The in-app `leak` value (section 7) is the yardstick now.
- **FAILED: fixing the dim-room frame drop (about 10 fps) through the camera's exposure-priority control.** The camera driver reports the control as unsupported. The experiment was removed. 720p30 holds only in good light; during transitions the last frame is re-run through the effect so the crows keep moving.
- **FAILED: applying `PathMap` (keeps build-machine folder names out of the binaries) to every project.** In a fresh clone 4 `UiContractTests` failed because `[CallerFilePath]` returned `C:\_\...`. Fixed in `a8d64b5` by leaving `*.Tests` projects out; keep the condition in `Directory.Build.props`.
- **FAILED: running or building from a deep folder.** OpenCvSharp's native library crashes (native exception, for example inside `Cv2.Resize`) on paths longer than 260 characters. Clone, build and run from a short path such as `C:\c\Corbie`.
- **FAILED: `dotnet build Vision.slnx`** without the Android (MAUI) workloads. Use `Vision.Windows.slnf`.
- **FAILED (tooling):** a scripted multi-line text replacement once missed because the file had CRLF line endings; check `git ls-files --eol <file>` first. `AutomationElement.FromHandle` threw "element not available" for Corbie's window; find the window by process id from `RootElement`. The Settings button in the left rail has the icon glyph U+E713 as its UI Automation name, not its tooltip. Windows PowerShell 5.1 reads BOM-less scripts as ANSI, so keep `.ps1` files ASCII.
- **STOPPED BY DECISION (not a failure):** an independent from-scratch application ("Exeunt": architecture proposal and feasibility spikes). The owner stopped it on 2026-12-16 in favour of Corbie. Its files are not in this repository. Editing the published 2.2.0 pre-release in place for 1.0.0 was also rejected; 1.0.0 is a separate release.

## 7. TEST RESULTS

**Performed** (all 2026-12-16, on the owner's Windows 11 laptop, one room, one person)

| Test | Build | Result |
|---|---|---|
| Unit tests (`dotnet test Vision.Windows.slnf -c Release`) | `5d6666c` | 148 desktop + 11 protocol pass; not re-run after the documentation commits |
| Release publish, installer build (Inno Setup 6.7.3) | `5d6666c` | 0 errors; installer 127,954,942 bytes; the publish output was scanned for machine and user names, 0 hits |
| Live test in the room, built-in 1280×720 webcam, about 16 minutes, numbers-only trigger log | preview `a8d64b5` | 27 transitions all completed, 0 automatic reappearances, average 29.9 fps, 0 s without output; 4 of 939 s under 25 fps (lowest 23, at the start of a vanish). Hidden: processing 15 ms average per frame (worst 18.5), during the vanish animation 18 ms (worst 25), against a 33 ms budget. **`leak` (leftover outline beside the replaced region, grey levels of 255, 0 is perfect): visible 0.7; hidden mean 1.9, 95th percentile 2.6, brief peaks of 24 to 31 while the hands moved.** Hand seals: 45 pose episodes, 23 triggers; 5 held 0.3 to 0.75 s fell short of the hold time and 15 were short flickers. Calibration: first attempt failed, second succeeded. Network: no connection one minute after start with updates off |
| Installer, uninstaller, fresh install, with Vision 2.1.1 installed | installer from `5d6666c` | 433 of 437 build files identical in the install folder (the 4 left out are debug and import files); camera registered as "Corbie Virtual Camera"; after uninstall the registration pointed to Vision's `softcam.dll` and the name was "DirectShow Softcam" again, nothing of Corbie left except `%AppData%\Corbie`; the fresh install matched the first install (state snapshots before and after) |
| Installed program smoke test (separate data folder, about 40 s, pictures not inspected) | 1.0.0 | Windows and Edge list the camera and Edge opened it at 1280×720, 30 fps (181 frames in 6 s, visible and hidden); Settings shows "Corbie 1.0.0"; F11 hid 4.4 s after the key, 15 s hidden with no automatic change, visible 4.4 s after the second press; output about 30 fps in every state (28 during the vanish, lowest second 22) |
| Update check | 1.0.0 | The real "Check now" in the installed app: "You have the latest version (1.0.0)". A mirror of `UpdateService.CheckAsync` on GitHub's live release list: 1.0.0 installed → nothing offered; 2.2.0 preview installed → nothing offered; a hypothetical 0.9.0 → offered 1.0.0. The 2.2.0 pre-release is never selected |
| Publication | 1.0.0 | Branch, tag and release read back from GitHub; public installer download hashed (matches the local build and the `.sha256` asset); the 2.2.0 release unchanged |

**Not performed, and remaining verification**

- The **renamed** camera inside Teams, Zoom, Discord, Telegram Desktop and Google Meet, each with a second participant watching the remote side (a local preview proves nothing about what the other side receives). **[not verified]** Only after that may the documentation say it was.
- Uninstall and install on a PC **without** Vision (the `regsvr32 /u` branch was reviewed, not run), and a clean machine without the .NET or Visual C++ runtimes. Windows 11 Home has no Windows Sandbox, so this needs a second PC or a virtual machine.
- A second lighting condition, 10 minutes hidden with the person out of frame, a 30-minute false-trigger check.
- Why the first calibration failed.
- Not tried at all: the Android app, code signing, merging Vision 3.0.0.
- Every new release: rebuild from the release commit, repeat the installer and smoke tests, compare asset digests, download and hash the public installer, and run the app's update check (the method is in section 8).

## 8. IMPORTANT CONSTRAINTS

**Licensing and attribution**

- Corbie is **GPL-3.0** as a whole (Vision and the Robust Video Matting model are GPL-3.0). Keep `LICENSE`, the copyright lines in `Directory.Build.props` ("Copyright © 2026 Adam Osmański. Modifications Copyright © 2026 Corbie contributors."), the README section [License and attribution](README.md#license-and-attribution), `THIRD-PARTY-NOTICES.md` and `third_party/softcam/LICENSE`. Never present the code as independently written, never change the licence, keep the original history.
- DirectML and the Visual C++ runtime are Microsoft binaries under their own terms (see the notices). No third-party artwork, logos or music; the icon and the crows are original.

**Compatibility and behaviour that must not break**

- **Hidden stays hidden.** No timer, detected person or hand, lost seal, new camera frame, end of an animation, matting or GPU failure, or compositor rebuild may restore the camera image. A failure shows the empty room, never the raw camera. Without a plate the vanish is refused. One seal gives one transition; input during an animation is ignored. F11, the hotkey, T and the window button always work. Keep `TeleportPersistenceTests` and `FramePipelineHiddenStateTests` green.
- Steady 30 fps at the virtual camera and the frame budget of 33 ms (hidden: 15 ms in the live test at 1280×720). The output size is fixed at 1280×720 today; raising it is planned work (section 9 lists what it touches), not something to avoid.
- **Same virtual camera as Vision:** filter CLSID `{AEF3B972-5FA5-4647-9571-358EB472BC9E}` and a byte-identical `softcam.dll`; this is what lets both programs coexist. Keep the installer's hand-over to Vision's copy on uninstall and the AppId.
- The version has one source, `<Version>` in `Directory.Build.props`, in the form x.y.z only.
- Keep `README.md` and `README.pl.md` in sync. New UI texts need an entry in the neutral `Strings.resx` (`UiContractTests` fails when a key used in code or XAML is missing there); the 10 other language files sit next to it. Every test claim names the exact build it was measured on and separates unit test, build, launch, live webcam, virtual camera, each call app and installer. Replayed video never proves the live camera.

**Updater and releases**

- `UpdateService.CheckAsync` skips drafts and pre-releases, takes the **first stable release in GitHub's order** that has an asset named `Corbie-Setup-x.y.z.exe` (download URL under `https://github.com/jxctrl/Corbie/releases/download/`), and offers it only if x.y.z is higher than the running version **[verified 2026-12-16: read the code and mirrored it against the live release list]**. So every release must be a **normal release flagged latest**, with `Corbie-Setup-x.y.z.exe` and its `.sha256`, numbered above 1.0.0. GitHub orders the list by the date of the tag's commit **[assumption: from GitHub's documentation, not tested here]**, so do not tag an old commit.
- Installs of the 2.2.0 preview are offered nothing until a release numbered above 2.2.0 exists; the 1.0.0 notes tell them to install by hand.
- Release recipe that worked for 1.0.0: bump the version and update `CHANGELOG.md` and the READMEs; build from a short path with `tools\Build-Installer.ps1`; test the installer; **with the owner's approval** push the branch with an explicit refspec (`git push origin corbie:corbie`) and the tag by name (`git push origin refs/tags/vX.Y.Z:refs/tags/vX.Y.Z`), never `--tags`, never force; `gh release create vX.Y.Z <installer> <installer>.sha256 --draft --verify-tag --title "Corbie X.Y.Z" --notes-file <file>`; compare GitHub's asset `digest` with the local SHA-256; **with approval** publish by PATCHing the release to `draft=false`, `prerelease=false`, `make_latest=true`; then check the public list, download and hash the installer, and run "Check now". Never edit or delete the published 1.0.0 or 2.2.0 releases.
- **The GitHub CLI is signed out** (the owner's request, its token was revoked), and its binary lived in a temporary folder. The next release needs the CLI installed again (ask first) and the owner's sign-in in the browser. Never ask for, print or store a token. Push with a one-shot helper, `git -c credential.helper= -c "credential.helper=!gh auth git-credential" push ...`, never with `gh auth setup-git`.

**Privacy**

- Never commit, publish or paste into a request: camera frames, the room plate (`%AppData%\Corbie\RoomPlates`, a picture of the owner's room; do not open it), recordings, logs (the `source` lines of `trigger-log.csv` hold the webcam's name), names or e-mail addresses, machine or device names, local user paths. Tests use synthetic data and generic device names. Keep `PathMap` for non-test projects.
- No telemetry, uploads or unapproved downloads. Corbie adds none (ONNX Runtime's own trace events are the open item).

**Working with the owner**

- Ask before: installing software, anything elevated (the UAC click is the owner's), registry or other programs' installs (Vision 2.1.1 is installed on the owner's PC and shares the camera registration, so installer tests re-point it), committing, pushing, tagging, creating or changing GitHub objects, publishing. A draft stays a draft until approved.
- Say before the camera light turns on; announce any scripted hotkey press and never simulate Ctrl+Shift+V; stop only processes you started, by process id; do not touch `%AppData%\Vision` or the owner's `%AppData%\Corbie`; for tests use `CORBIE_DATA_DIR` with a `settings.json` containing `{"UpdateMode":2}` (updates off).
- Report faithfully: separate what was tested, what is documentation only, and what could not be tested.

## 9. NEXT STEP

**Reduce the faint traces that follow the hands while Corbie is hidden**, as 1.0.1 or 1.1.0 (the third item of the owner's wish list).

*Why this and not the first wish (higher resolution):* it is the only known defect in the core promise of 1.0.0, it already has a number to measure, and it is local to `PlateConcealment.cs` and `BackgroundCompositor.cs`. A resolution change is not a small first step: `OutputFormat` feeds `scCreateCamera`, the sizes inside `PlateConcealment`, the 1280×720 setting of `BackgroundMatter` and `RoomPlate` (it accepts only plates of exactly that size, so existing plates would stop loading), and the frame budget would have to be measured again (hidden: 15 ms of 33 ms at 720p). If the owner names another wish first, follow the owner. For calibration reliability the smallest first move is to log the calibration message together with the phase (`BackgroundsViewModel.cs`, `TriggerLog.Write("calibration", ...)`).

1. **Baseline.** Run with `CORBIE_TRIGGER_LOG=1` and a temporary `CORBIE_DATA_DIR`. The `perf` lines of `trigger-log.csv` carry `in, out, replaced, proc, matting, state, plate, mismatch, leak`. The baseline is the `leak` figures in section 7.
2. **Reproduce without a camera.** Add a test next to `PlateConcealmentTests.cs`, using `SyntheticRoom`, in which a hand-sized object moves quickly across the frame while hidden, and assert on the leak. No test name mentions movement while hidden; the closest existing case is `HiddenPicture_ShowsTheEmptyRoom_WithNoBodyShapedGhost` (a still person whose matte is shrunk) **[verified: searched the test names for hand, move, motion, ghost, leak and trace]**.
3. **Test one hypothesis at a time** **[assumption: from reading the code, never tested]**: (a) while hidden the person matte is refreshed only every other frame (`BackgroundCompositor.ReuseMatte`, about 15 Hz), so a fast hand can leave the matte for a frame; (b) the replaced region, or its growth through pixels that differ from the plate, is too small (constants at the top of `PlateConcealment.cs`, for example `BodyThreshold`, `CoreRadius`, `NearRadius`; distances are in half-resolution pixels; read the code to see which does what); (c) exposure or white-balance drift between plate and live picture. Compare leak peaks and `proc` milliseconds for each.
4. Keep the existing concealment and hidden-state tests green and leave the state machine alone.

**Done when:** the synthetic test shows a lower peak with the change; hidden processing stays well inside the 33 ms budget; and a live re-test shows peaks clearly below 24 to 31 (proposed bar: under 10 **[assumption]**) with the owner seeing no trace and no automatic reappearance. The live re-test **needs the owner in front of the camera for about two minutes, hidden, with the hands moving in the frame, in the same room; say before the camera light turns on.** Everything before that runs without a camera. Then release as described in section 8, stating exactly what was measured on which build.
