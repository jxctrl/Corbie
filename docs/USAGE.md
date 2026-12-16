# Corbie: installation and usage guide

This guide takes you from the download to your first video call with Corbie. You do not need to program or to type commands. Every step is written for a first-time user.

> **The one step people miss.** Corbie does **not** switch the camera inside Microsoft Teams, Zoom, Discord, Telegram or Google Meet by itself. After you have installed Corbie, you must open the video settings of your call app and choose **Corbie Virtual Camera** there, by hand. Details for each app are in [step 4](#4-choose-corbie-virtual-camera-in-your-call-app-by-hand).

**Contents:** [1. What you need](#1-what-you-need) · [2. Install Corbie](#2-install-corbie) · [3. Start Corbie and calibrate your room](#3-start-corbie-and-calibrate-your-room-once) · [4. Choose Corbie Virtual Camera in your call app](#4-choose-corbie-virtual-camera-in-your-call-app-by-hand) ([Teams](#microsoft-teams) · [Zoom](#zoom) · [Discord](#discord) · [Telegram](#telegram-desktop) · [Google Meet](#google-meet)) · [5. Vanish and return during a call](#5-vanish-and-return-during-a-call) · [6. If something does not work](#6-if-something-does-not-work) · [7. Corbie and the original Vision](#7-corbie-and-the-original-vision-on-the-same-pc) · [8. Uninstall](#8-uninstall)

## How it fits together

```
your webcam ─► Corbie (on your PC) ─► Corbie Virtual Camera ─► Teams / Zoom / Discord / Telegram / Google Meet
```

Corbie reads your real webcam, adds the crow effect, and publishes the result as a second, virtual camera named **Corbie Virtual Camera**. Your call app never talks to your real webcam. It talks to the virtual camera. That is why you have to choose the virtual camera in the call app.

## 1. What you need

- A Windows 11 PC, 64-bit (see [Requirements](../README.md#requirements) in the main README).
- A webcam. The built-in one is fine.
- A call app: the desktop app of Microsoft Teams, Zoom, Discord or Telegram, or Google Meet in a web browser.
- Administrator permission, once, when you install. The installer registers the virtual camera for the whole PC.

## 2. Install Corbie

1. **Quit your call apps completely before you install.** Closing the window may not be enough: Teams, Zoom, Discord and Telegram can keep running in the notification area (click the **^** at the right end of the taskbar to see hidden icons). Right-click the app's icon there and choose **Quit** or **Exit**. Also close your browser. If you are unsure, restart the PC first and install before you open anything else.
2. Download `Corbie-Setup-1.0.0.exe` from the [Releases page](https://github.com/jxctrl/Corbie/releases) (under **Assets**).
3. *Optional, recommended:* check that the file is the one that was published. Open PowerShell in the download folder and run `Get-FileHash .\Corbie-Setup-1.0.0.exe -Algorithm SHA256`. The value must match the SHA-256 in the release notes.
4. Run the installer. Windows SmartScreen may say **"Windows protected your PC"**, because the installer is **not code-signed**. Choose **More info**, then **Run anyway**. Windows then asks for administrator permission: choose **Yes**.
5. Follow the installer. At the end, leave **Launch Corbie** ticked.

Corbie is installed to `C:\Program Files\Corbie`, with a Start menu entry and an optional desktop icon. If you have the original Vision installed, Corbie does not replace it ([more](#7-corbie-and-the-original-vision-on-the-same-pc)). If you installed the early preview of Corbie (it was numbered 2.2.0), run this installer over it; your settings and room pictures are kept.

## 3. Start Corbie and calibrate your room (once)

1. Start **Corbie** from the Start menu. You see your webcam picture in the Corbie window. If the wrong camera is shown, pick your webcam in the camera list.
2. Calibrate once: open the **Teleport** panel and press **Calibrate empty room**. Step completely out of the picture and keep the room still. Corbie records about 6 seconds. Short Windows sounds tell you when it starts and whether it worked. Step back in when it says *Done*. If it fails, press the button again. The full description is in the README under [First-time setup](../README.md#first-time-setup-calibrate-the-empty-room).
3. **Keep Corbie running** while you are in a call. Start it before you open your call app.

## 4. Choose Corbie Virtual Camera in your call app (by hand)

This is the step that makes Corbie's picture appear in your call. It is the same idea in every app: open the app's **video** or **camera** settings, find the **Camera** drop-down, and pick the right entry.

**Rules that apply to every app**

- Pick **Corbie Virtual Camera**.
- Do **not** pick *Integrated Camera*, *HD Webcam*, *USB camera*, *Windows Virtual Camera*, *OBS Virtual Camera* or any other entry. Those show your real webcam or something else, **not** Corbie's picture.
- Opening Corbie does not change the camera in other apps. You choose it yourself, once per app.
- When you choose it, the app's preview shows Corbie's picture: you, and after you vanish, the empty room.
- Most apps remember your choice. If an app starts with your normal webcam again (for example after an update, or because it started while Corbie was not running), choose **Corbie Virtual Camera** again.
- A webcam can be used by one program at a time. Corbie uses your real webcam, so the call app must use **Corbie Virtual Camera** and never the real webcam at the same time.
- The menu names below come from each vendor's own documentation (for Telegram Desktop, from its interface texts). Apps change their menus often, so a name may differ slightly in your version or language. If your screen looks different, look for the words **Settings**, **Video** or **Camera**. No screenshots are included, because they would go out of date.

### Microsoft Teams

For the desktop app (new Teams).

1. Open Teams. At the top of the window, next to your profile picture, click **Settings and more** (the three dots **⋯**), then **Settings**.
2. In the list on the left, click **Devices**.
3. In the video settings, open the **Camera** drop-down and choose **Corbie Virtual Camera**.
4. Join or start your meeting and turn your camera on. In a meeting you can open the same settings from the **More** (**⋯**) menu of the meeting toolbar; the menu names differ a little between versions.

### Zoom

For the Zoom desktop app (Zoom Workplace).

*Before a meeting:*

1. Open Zoom and click your **profile picture** (top right), then **Settings**.
2. Click **Video** (called **Video & effects** in recent versions).
3. Open the **Camera** drop-down and choose **Corbie Virtual Camera**. The preview shows Corbie's picture.

*During a meeting:*

1. At the bottom left, click the small **up arrow (^)** next to **Start Video** / **Stop Video**.
2. Under **Select a Camera**, click **Corbie Virtual Camera**. (Or choose **Video Settings**, then the **Camera** drop-down.)
3. Make sure your video is on (**Start Video**).

### Discord

For the Discord desktop app.

1. At the bottom left, next to your name, click the **gear icon (User Settings)**.
2. In the list on the left, click **Voice & Video**.
3. Scroll to **Video Settings**. Open the **Camera** drop-down and choose **Corbie Virtual Camera**.
4. Click **Test Video** to see Corbie's picture.
5. Join a voice channel or a call and click the camera button to turn your video on.

### Telegram Desktop

For the Telegram Desktop app on Windows (the app installed on your PC, not the phone or web app).

1. Click the **menu button (☰)** at the top left of the window, then **Settings**.
2. Click **Speakers and Camera**.
3. Open the **Camera** drop-down and choose **Corbie Virtual Camera**. A preview shows Corbie's picture.
4. Start a video call and turn your video on (**Start Video**).

### Google Meet

In a desktop web browser at [meet.google.com](https://meet.google.com). Use a current Chromium-based browser such as Google Chrome or Microsoft Edge. Other browsers were not tested.

1. Start or join a meeting. If the browser asks to use your camera, choose **Allow**. (If you chose *Block* earlier, click the camera icon at the right end of the address bar and allow it.)
2. On the "Ready to join?" screen, below the preview, click the **small arrow next to the camera button** and choose **Corbie Virtual Camera**.
   Or click **More options (⋮)** at the top right of the preview, then **Settings**, then **Video**, and choose **Corbie Virtual Camera** in the **Camera** drop-down.
3. In a meeting, use the **arrow next to the camera button** in the bottom bar, or **More options (⋮)**, then **Settings**, then **Video**, then **Camera**.
4. Meet remembers the camera in your browser. If you use another browser or profile, repeat the step there.

## 5. Vanish and return during a call

With Corbie running and your call app showing **Corbie Virtual Camera**:

- **Hand seal** (default: the tiger seal, held for about 0.6 seconds) or **F11** makes you vanish: crows pour out of your silhouette and fly away, and the call shows the empty room. You stay hidden for as long as you like.
- The same seal or **F11** brings you back. Corbie never brings you back on its own.
- **Ctrl+Shift+V** (configurable) and the **T** key or **Teleport** button in the Corbie window do the same.
- In a web browser, **F11** normally means full screen. While Corbie runs, it takes F11 for itself; you can untick **Also use F11 as a backup shortcut** in the Teleport panel.

More: [Vanish and return](../README.md#vanish-and-return) and [Known limitations](../README.md#known-limitations) in the README. In particular, a faint trace can follow your hands while you are hidden.

## 6. If something does not work

| What you see | What to do |
|---|---|
| **Corbie Virtual Camera is not in the list** | Make sure Corbie is installed (Start menu). Quit the call app completely (also from the notification area) and open it again; if in doubt, restart the PC. Only 64-bit apps see the camera, and some Microsoft Store apps may not list this kind of camera at all. If the list shows **DirectShow Softcam** instead, run the Corbie installer again. |
| **The call shows my normal webcam, not Corbie's picture** | You picked the wrong entry. Open the camera list again and choose **Corbie Virtual Camera**. |
| **The picture is black, or the camera "is not working"** | Start Corbie first and check that it shows your picture. Then choose **Corbie Virtual Camera** in the call app again. |
| **"Camera is in use by another app"** | Corbie holds your real webcam. In the call app choose **Corbie Virtual Camera**, never the real webcam, and close other programs that use the webcam. |
| **The app forgot my choice** | Choose **Corbie Virtual Camera** again. Some apps reset the camera after an update or when it was not available at start. |
| **I upgraded from the early preview and the app shows my normal webcam** | The preview named the camera *Vision Virtual Camera*. Apps that remembered that name fall back to your webcam. Choose **Corbie Virtual Camera** once. |
| **I am hidden and want to come back** | Make the seal again (relax your hands first) or press **F11**, **T**, or the hotkey. |

## 7. Corbie and the original Vision on the same PC

Corbie is derived from [Vision](https://github.com/adamosmanski/Vision) and uses the **same virtual camera driver** (the Softcam DirectShow filter, one file with one fixed identity). That has consequences if both are installed:

- Corbie installs next to Vision and does not replace it. **Do not run both at the same time.**
- While Corbie is installed, the shared virtual camera is named **Corbie Virtual Camera** in every app, including in Vision. In Vision's own camera list, never choose it as Vision's *input*: that would feed the picture back into itself.
- **Uninstalling Corbie** while Vision is installed registers Vision's own copy of the driver again, so that Vision's camera goes back to its original registration and name (*DirectShow Softcam*); this was tested. Without Vision, the uninstaller removes the virtual camera (this case could not be tested; see [What has been tested](../README.md#what-has-been-tested)).
- **Uninstalling or repairing Vision** while Corbie is installed removes or renames the shared camera. Run the Corbie installer again to bring it back.

## 8. Uninstall

Open **Settings → Apps → Installed apps → Corbie → Uninstall**. The uninstaller removes the program, the shortcuts and the firewall rules, and asks whether to delete your settings and the saved room picture in `%AppData%\Corbie` (by default they are kept). Quit your call apps first, as for the installation.

## What has been verified

Corbie has been verified by its maintainer with Zoom, Microsoft Teams, Discord, Telegram Desktop and Google Meet, using the early preview build, before the camera was renamed to Corbie Virtual Camera (see [What has been tested](../README.md#what-has-been-tested) in the README for the exact scope and the known limits). The steps in this guide come from the apps' documentation, not from screenshots of your version, so tell us through the [Issues page](https://github.com/jxctrl/Corbie/issues) if a menu name is wrong. **Do not attach camera images, room pictures or recordings.**
