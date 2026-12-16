# Security policy

## Supported versions

Only the latest release receives fixes.

| Version | Supported |
|---|---|
| 1.0.x | yes |
| 2.2.0 early preview build | no, please update to the latest release |
| the original Vision project (any version, including 3.x) | no, see the original repository |

## Reporting a vulnerability

Please **do not open a public issue** for a security problem.

Use GitHub's private reporting: open the repository's **Security** tab and choose **Report a vulnerability**. If that option is not available, open a public issue that says only that you have a security report and ask for a private way to send it. Do not put details in the issue.

Please include what you found, how to reproduce it, the affected version, and the impact you see. **Never attach camera images, room pictures, recordings or the contents of `%AppData%\Corbie\RoomPlates`.** This is a volunteer project: reports are read as soon as possible, without a guaranteed response time.

## What is worth reporting

- **The installer** runs with administrator rights. It writes to `C:\Program Files\Corbie`, registers the DirectShow virtual camera filter machine-wide, can install Microsoft's Visual C++ runtime, and adds Windows Firewall rules for private networks (used only by the optional phone source).
- **The update check** asks the GitHub API for the latest non-draft, non-pre-release release of this repository (so a pre-release is never offered as an update). The downloaded installer is compared with the size and, when GitHub provides one for the asset, the SHA-256 digest before it is started. The default mode of a new installation only *notifies*; *Automatic* is opt-in and runs the installer elevated when Corbie exits. The check can be switched off (*Off*) in the Updates panel.
- **Local files**: settings and the empty-room picture (a photo of your room) in `%AppData%\Corbie`. The optional diagnostic log (`CORBIE_TRIGGER_LOG=1`) records events and timings, never image data.
- **The optional phone source** opens a TCP listener (port 5000) and a UDP discovery responder (port 5001) only while *Phone (Wi-Fi)* is the selected source. The installer's Windows Firewall rules for them apply to the *private* network profile only. The frame stream is not encrypted or authenticated, so use it only on a network you trust.
- **The virtual camera driver** (Softcam) is third-party code.

## Privacy by design

All video processing happens on your computer. Corbie sends no video anywhere and has no telemetry. The only outgoing connection is the optional update check.

## Known security notes

- The installer and the executables are **not code-signed**, so Windows SmartScreen may warn. Compare the SHA-256 of the installer with the value in the release notes.
- Only download installers from this repository's Releases page.
