# Changelog

All notable changes to **Corbie**, an independently maintained project derived from [Vision](https://github.com/adamosmanski/Vision) by Adam Osmański. The entries from 2.1.1 downwards describe the original project and use its name, *Vision*; they are kept as they were.

## 1.0.0 - first official release

This is the **first official release of Corbie**, and Corbie's own numbering starts here. Early preview builds carried the number 2.2.0 (tag `v2.2.0`, published as a pre-release on 2026-12-16); that number continued Vision's 2.x numbering and is development history, not a Corbie release. In a live test on the maintainer's laptop (2026-12-16, preview build `a8d64b5`) the effect worked, hidden stayed hidden, and Corbie never brought the person back by itself; a faint trace can follow the hands while hidden. Zoom, Microsoft Teams, Discord, Telegram Desktop and Google Meet have been verified with Corbie by the maintainer (with that preview build, before the camera was renamed; the new name was checked in Windows and in a browser, not inside each of these apps). See *What has been tested* in the [README](README.md) and the [usage guide](docs/USAGE.md).

### Corbie: the project

- **New name and identity.** The program is *Corbie* (`Corbie.exe`), with its own settings and room pictures in `%AppData%\Corbie`, its own installer identity, firewall rule names and Run-key entry, so it installs **next to** Vision instead of replacing it. Code namespaces and project folders keep the `Vision.*` names to keep merging from the original project easy. The virtual camera is named **Corbie Virtual Camera**.
- **Based on Vision 2.1.1, not on 3.0.0.** Corbie branches from commit `6a6ce0f`. The original project released Vision 3.0.0 on 15 December 2026 (shared core, Linux port, its own hand-gesture trigger); that work is **not merged** into Corbie. The default branch here is `corbie`; the branches `main` and `dev` and the tags `v2.1.0`, `v2.1.1` and `v3.0.0` are the original project's and are kept unchanged; `v2.2.0` marks an early Corbie preview build and is development history, not a release.
- **Updates come from this repository.** The update check reads this repository's releases (not the original project's), skips drafts and pre-releases, and new installations default to *Notify me only*.
- **Shared virtual camera driver.** Corbie and Vision use the same Softcam filter (one fixed identity and the same DLL), so they must not run at the same time. While Corbie is installed the camera is named *Corbie Virtual Camera* for both programs. Uninstalling Corbie while Vision is installed registers Vision's copy of the driver again (tested); without Vision the uninstaller removes the camera (reviewed, not run).
- **New application icon.** The icon inherited from Vision closely resembles the Windows 11 Camera app icon, and its license could not be verified, so Corbie ships an original one instead: a crow from its own procedural model in front of a pale moon (`tools\Vision.EffectLab --icon`). The Android companion app uses the same picture.
- Licensing and attribution: GPL-3.0, original copyright notices kept, third-party notices in English (`THIRD-PARTY-NOTICES.md`; the Polish original is `THIRD-PARTY-NOTICES.pl.md`), plus `SECURITY.md` and `CONTRIBUTING.md`.

### Added

- **Usage guide** (`docs/USAGE.md`): install, calibrate, choose **Corbie Virtual Camera** by hand in Microsoft Teams, Zoom, Discord, Telegram Desktop and Google Meet, troubleshooting, and what to expect when Vision is installed too.
- **Clean-plate room calibration.** The body is *replaced* by the real room instead of being learned around: **Calibrate empty room** (Teleport panel) asks you to leave the frame, waits until the picture is empty and still, records about 6 seconds of the empty room, builds a per-pixel median plate, stores it in `%AppData%\Corbie\RoomPlates` (one per camera) and uses it to replace the complete person region - body, hair, hands and the shadow or skin-coloured edge pixels around them - with matched sensor noise and a feather only at the outer edge. Lighting changes are followed by a gain/offset fitted far from the person plus a smooth correction around it; the stored plate is never modified by live frames. Without a plate the vanish is refused with an explanation instead of falling back to a blurred silhouette. The old "learn the room while you move" memory (which left a body-shaped smudge) is removed.
- **Hidden stays hidden.** A persistent two-state system: after the crows fly away Corbie keeps sending the empty room until a deliberate seal, **F11**, **T**, the hotkey or the Teleport button brings you back (the crows return and rebuild you). There are no timers: a person or hand being detected, a lost seal, a new camera frame, the animation ending, a segmentation/GPU failure or a compositor rebuild cannot restore the camera image. The seal detector runs while hidden; a held seal causes exactly one transition (release detection, hold time, debounce, cooldown); input during the animation is ignored. Covered by automated tests with a fake clock (60+ s hidden, clock jumps, detector flicker, a seal held for 30 s, seal and hotkey at the same moment).
- **3D crow swarm for Karasu Bunshin.** The person darkens into ink and bursts into hundreds of animated 3D crows (instanced GPU rendering with wing flapping, motion blur and two levels of detail) that swirl in front of and behind the body, then scatter and reveal the room; the reappearance is the exact reverse. Crow count and the red flash are adjustable. If no Direct3D 11 device is available, the original 2D sprite version of the effect is used.
- **Hand seal.** Start the teleport (and bring yourself back) by holding a hand seal in front of the camera: tiger seal by default, an experimental two-palms seal, or one you record yourself. Detection runs locally on the CPU (MediaPipe hand models through ONNX Runtime) with a hold time, a short grace period, a cooldown and a release requirement, and shows its progress indicator in the preview only (never in the video sent to other applications).
- **Global hotkey and F11 backup.** A configurable system-wide hotkey (default **Ctrl+Shift+V**) plus a fixed second global hotkey, **F11** (a checkbox in the Teleport panel turns it off), both next to **T** in the window. Registration failures are shown in the panel. Ctrl+Shift+V is "paste as plain text" in many applications, and F11 is full screen in browsers; change or disable them if you need those shortcuts.
- **Windows installer.** `tools\Build-Installer.ps1` publishes a self-contained win-x64 Release build and compiles `installer\corbie.iss` into `Corbie-Setup-<version>.exe` (+ SHA-256 file): Start menu and desktop shortcuts, a Start menu uninstall entry, the Microsoft Visual C++ runtime installed only if the PC lacks a recent one, administrator rights only for registering the virtual camera, firewall rules for the optional phone source on private networks, and an uninstaller that unregisters the virtual camera (unless Vision still needs it) and offers to delete your settings and room pictures. The installer is not code-signed.
- **`Vision.Windows.slnf`**, a solution filter that builds the Windows app, tools and tests without the Android workloads.
- **Diagnostics.** `CORBIE_TRIGGER_LOG=1` writes `trigger-log.csv` (triggers, seal detector state, frame counters; no images) and `CORBIE_DATA_DIR` selects another data folder.
- **Unit tests** (148 desktop, 11 protocol) with synthetic data only, and an offline *EffectLab* tool: `--conceal plate` renders the calibrated-plate concealment from a video's empty-room frames and reports the leak next to the former person region.

### Changed

- **Better person matting.** Background removal runs at full 1280x720 on the high-performance GPU (DirectML) with motion-adaptive temporal smoothing; the models are warmed up before first use so the first teleport does not stall the video. On the CPU it runs at 640x360.
- **Built-in webcam is the default source.** The laptop's own camera is opened on first start and whenever the remembered source is not one you picked yourself (previously it could silently fall back to the phone, or to a phone-link camera remembered from an earlier run). A source you choose is still remembered. Karasu Bunshin is the default effect on first run.
- **Steady 30 fps.** Camera frames reach one processing thread through a "newest frame wins" mailbox instead of being dropped while a frame is in flight, which had halved the output rate (about 20 fps idle, 12-15 fps during the effect, on the 1280x720 webcam). The status bar shows the camera size and the frames delivered to the virtual camera. During the effect the person matte is refreshed at about 15 Hz.
- **Slow cameras.** A webcam that lowers its own frame rate in a dim room (10 fps measured) no longer makes the crows stutter: while the effect runs, the last camera frame is run through the effect again at the output rate (the person matte is reused), so the flock keeps moving (about 25 fps measured at the virtual camera with a 10 fps camera). Outside the transitions the output still follows the camera, so in dim light it is the camera's own 10 fps.
- **Phone input on demand.** The TCP listener (port 5000) and the discovery responder (UDP 5001) are opened only while *Phone (Wi-Fi)* is the selected source; a webcam-only session opens no network port.
- **Virtual camera name.** The installer renames the virtual camera from "DirectShow Softcam" to "Corbie Virtual Camera"; `tools\Rename-VirtualCamera.ps1` does the same for source builds (needs administrator rights). The app never offers its own virtual camera as an input (it would feed back); the name the early preview used, "Vision Virtual Camera", is recognised as well.

### Removed

- The old "learned room" concealment (`LearnedBackgroundConcealment`, `CleanPlateConcealment`), replaced by the calibrated plate.

### Verified (2026-12-16)

- **Live test, preview build `2.2.0+a8d64b5`.** One laptop, one room, built-in 1280x720 webcam, about 16 minutes: 27 vanish and return transitions (21 by hand seal, 6 by **F11**), all completed. Hidden stayed hidden (longest stretch about 5 minutes, until the program was closed) and Corbie never brought the person back by itself. About 30 fps at the virtual camera and no frozen output. Since that build, the shipped code changed only in the version number, the camera's display name (and a rule that keeps the preview's old name out of the camera list) and the installer script.
- **Zoom, Microsoft Teams, Discord, Telegram Desktop and Google Meet** have been verified with Corbie by the maintainer (reported 2026-12-16, with the preview build above; the app versions and the browser were not recorded).
- **Unit tests:** 148 desktop + 11 protocol pass on commit `5d6666c`.
- **Installer and uninstaller (1.0.0, built from commit `5d6666c`)** were run on the maintainer's PC (not a clean machine; the original Vision 2.1.1 was installed): install over the 2.2.0 preview, uninstall, then a fresh install. The installed files matched the build output (433 of 437; the 4 left out on purpose are debug files), the installed licence and third-party notices equal the repository's, and the camera was registered as *Corbie Virtual Camera*. After the uninstall the registration and name were back to Vision's own (*DirectShow Softcam*) and everything the check covers (camera registration and name, uninstall entries, the Corbie program folder, shortcuts and firewall rules, Vision's driver file) matched its state from before Corbie was installed, except for the kept data folder in `%AppData%\Corbie`. The fresh install ended in the same state as the first.
- **Installed program:** Windows and Microsoft Edge list *Corbie Virtual Camera*; Edge opened it at 1280x720, 30 fps (181 frames in 6 seconds, visible and hidden); Settings shows *Corbie 1.0.0*; F11 vanish and return worked in a short scripted run (15 s hidden, no automatic change). The pictures themselves were not inspected.

### Known issues

- **Traces can follow the hands while hidden.** The clean-plate replacement hides the person, but when the hands move in the frame a faint trace was seen following them. Not solved.
- Calibration can fail and have to be repeated (the first attempt failed in the live test).
- Corbie and the original Vision share one virtual camera registration: installing, repairing or uninstalling Vision can reset the name to *DirectShow Softcam* or remove the camera. Run Corbie's installer again to restore it.
- ONNX Runtime's Windows diagnostic trace events are not switched off; Corbie adds no telemetry of its own.

### Not verified yet

- A second lighting condition, a 10-minute hidden period out of frame, and a long false-trigger check.
- The installer on a clean machine, and installing or uninstalling Corbie on a PC without the original Vision (the uninstaller's own camera removal there, `regsvr32 /u`, was reviewed but not run).

## 2.1.1

- **Automatic updates** - the desktop app checks GitHub for a new version, downloads it in the background and installs it when you close Vision (or right away with "Install now"). The installer is verified (size and SHA-256) before running.
- **Update settings** - choose between automatic install, notify only, or no checks; "Check now" button; skip a version or hide the update bar.
- Android app unchanged and stays at 2.0.0.

## 2.1.0

- **Support link** - "Buy me a coffee" button (buycoffee.to) in the desktop Settings, plus a Support section in the README.
- **Installer** - language selection on start; updating no longer stops when Teams, Zoom or a browser is using the virtual camera (the file is replaced after a restart instead).

## 2.0.0

### Computer (Windows)

- **Computer cameras as a source** - built-in laptop cameras and USB webcams can be used alongside the phone.
- **13 teleport effects** named after their inspirations: Instant Transmission, Karasu Bunshin, Ranger Teleport (6 beam colors), Kawarimi no Jutsu, Kamui, BAMF!, Hiraishin no Jutsu, Sling Ring, Shunshin no Jutsu, Apparition, Mjölnir, Speed Force and Jack Out.
- **New interface** - custom window frame, side rail with Background, Teleport, Help and Settings panels, floating image bar (rotate left/right, mirror, reset).
- **Settings** - default mirroring per source, start with Windows, start minimized, remember last background and source, GPU/CPU for background removal.
- **11 languages** with instant switching: Polish, English, French, German, Spanish, Portuguese, Italian, Czech, Turkish, Japanese, Simplified Chinese.
- **Connection feedback** - green/red source dot in the status bar; the virtual camera pill shows *Ready* or *In use* when Teams, Zoom or another app is using it.
- When a source disconnects, the preview and the virtual camera show a black image instead of a frozen frame.
- Installer available in 10 languages.

### Phone (Android)

- **Redesigned app** - full-height preview with a floating Connect/Disconnect button.
- **Settings panel** - resolution, quality, language, quick help; close it by swiping down.
- **11 languages**, same as on the computer, with instant switching.
- **Haptic feedback** for connecting, disconnecting and other actions.
- The camera is released after disconnecting.
- Language, resolution and quality are remembered.

> Updating from 0.1: install the new versions over the old ones; settings are kept.
