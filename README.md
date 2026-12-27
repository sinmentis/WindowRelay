# WindowRelay

![WindowRelay](Docs/images/social-preview.png)

[![License: MS-RL](https://img.shields.io/badge/license-MS--RL-blue)](LICENSE)
![Windows 10 | 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?logo=windows)
[![Download](https://img.shields.io/badge/download-releases-2ea44f)](https://github.com/sinmentis/WindowRelay/releases)
[![Ko-fi](https://img.shields.io/badge/Ko--fi-support-FF5E5B?logo=kofi&logoColor=white)](https://ko-fi.com/sinmentis)

Watch something on your TV while you keep working on your PC.

WindowRelay puts any window (say, a browser playing a video) full screen on your TV or second
monitor. Only that app's sound goes to the TV. You control it from a small live preview on your own
screen, and your mouse pointer never shows up on the TV.

It can also keep a small always-on-top copy of any window on your screen (picture-in-picture).

## Download
Get it from [Releases](https://github.com/sinmentis/WindowRelay/releases): the installer
(`WindowRelay.msi`, per-user, no admin rights), or the portable zip (just unzip and run). Each release lists SHA-256 checksums in `SHA256SUMS.txt`.
Needs Windows 10/11 and the
[.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).
After that, the app checks for new versions itself and updates with one click
(tray menu → Check for updates).

The installer speaks the same 16 languages as the app and follows your Windows display language.
You can pick the install folder; it always installs into a folder named `WindowRelay`, so
uninstalling never touches anything else. For scripted installs:

| Goal | Command |
|---|---|
| Silent install | `msiexec /i WindowRelay.msi /qn` |
| Custom folder | `msiexec /i WindowRelay.msi /qn INSTALLFOLDER="D:\Apps\WindowRelay\"` |
| Force a language | `msiexec /i WindowRelay.msi ProductLanguage=1041` (Windows LCID, e.g. 1031 German) |
| Skip the .NET check | `msiexec /i WindowRelay.msi /qn SKIPDOTNETCHECK=1` |

If an older version reports that it cannot access `WindowRelay.exe.old` while updating,
fully quit Chrome or Edge (including background processes) and retry the update.

## How to use
1. Connect the TV and choose *Extend* (Win + P).
2. Open WindowRelay from the tray, pick a window, choose **Another screen**, pick the TV and its sound
   output, and press start.
3. Move your mouse into the preview to control the TV. Move it out to get back to your screen.
4. Press **Stop** to put everything back. By default, the window returns to the screen where the
   WindowRelay control window is and comes to the front. Turn off **Return the window to this screen
   and bring it to the front when casting stops** in Settings to restore its original position instead.

For picture-in-picture, choose **Small window** instead. Hover it for the toolbar; you can crop it,
change opacity, or Ctrl+click several windows to rotate between them.

To launch WindowRelay at sign-in, turn on **Start WindowRelay when I sign in to Windows** in Settings.
It is off by default and applies to your Windows account. If you previously added a shortcut to
the Windows Startup folder, remove it before using this setting so only one entry controls startup.
If Windows has disabled the entry, enable WindowRelay under **Windows Settings → Apps → Startup**.

Right-click the tray icon to open **Settings** or **About**, even when the main window is hidden.
Under **Settings → Hot keys**, select **Unbind** next to either shortcut to disable it.
Close Settings to save the change. To rebind it, select the shortcut field and press a new combination.

### Sound from just one browser tab (Chrome / Edge)
Windows can switch sound per app, not per tab. For Chrome and Edge, WindowRelay uses its browser
extension instead, so only the tab shown when the cast starts plays on the TV. The rest of the
browser keeps playing on your PC.

**One-time setup (per browser).** Tray menu → **Browser tab audio...** opens a guide that checks
each step live:
1. *Install the extension*: **Get from Chrome Web Store** opens the
   [WindowRelay extension](https://chromewebstore.google.com/detail/pincbjilcflkjbklinjlleemmddhojhb)
   page in that browser (Edge can install from there too); click *Add to Chrome*. Without the store,
   **Install manually** opens `chrome://extensions` and copies the bundled extension folder path:
   turn on *Developer mode*, click *Load unpacked* and paste the path.
   If you install the extension first, its setup page links to the WindowRelay download and detects the app once it runs.
2. *Let it see audio outputs*: the guide opens the extension's site settings; set *Microphone* to
   *Allow*. Browsers only reveal audio output names after this. Nothing is recorded, and it works
   without a microphone.
3. *Keyboard shortcut*: the extension's shortcut (default Alt+Shift+Y) is how WindowRelay starts a
   tab capture, since browsers require a user action. If the browser left it empty because another
   extension uses it, set any shortcut in `chrome://extensions/shortcuts`.

**Every day, only WindowRelay.** Select the TV's sound output and start casting. WindowRelay
presses the configured extension shortcut automatically; you don't need to click the Chrome or
Edge toolbar. If the extension can't use the selected output, casting still shows the picture,
but browser sound stays on your PC. Click the
extension icon on the tab to see at a glance whether WindowRelay, the cast, the TV output and the tab
are ready, and to start or stop sending its audio. Stopping the cast restores local audio.

Fullscreen video on a captured tab makes the whole browser window fullscreen, so the TV shows just the video.
If the player moves the cast window to the PC screen when entering or leaving fullscreen, WindowRelay moves it back to the selected display.

## Good to know
- Outside Chrome and Edge, sound is switched per app, not per window.
- Sound switching uses an undocumented Windows feature and could break after a Windows update.
- DRM video (Netflix etc.) may show black in the preview. The TV itself is fine.
- Admin windows can't be controlled unless WindowRelay also runs as admin.

## Build
```
dotnet build src\WindowRelay\WindowRelay.csproj -c Release
```

Run the app tests with `dotnet run --project tests\WindowRelay.Tests\WindowRelay.Tests.csproj -c Release`.
Add `-- --native` on Windows to include window placement tests.

Release tags also submit the browser extension to the Chrome Web Store and Edge Add-ons once configured;
see [Docs/store-publishing.md](Docs/store-publishing.md).

## 中文
在电视上放视频，同时在电脑上干自己的事。选一个窗口投到电视（无边框铺满），只有这个程序的声音走电视；
在自己屏幕的预览画面里用鼠标操作电视，电视上看不到鼠标。也可以把任意窗口变成置顶小窗。
停止投屏后，默认将源窗口移回 WindowRelay 控制窗口当前所在的屏幕并置于前台；在设置中关闭
“停止投屏后，将窗口移到此屏幕并置于前台”，则恢复到投屏前的位置。
在设置中开启“登录 Windows 时启动 WindowRelay”即可自启，默认关闭，仅对当前 Windows 账户生效。
如果之前手动在 Windows 启动文件夹添加过快捷方式，请先移除它，避免两处分别控制自启。
在“设置 → 快捷键”中，点击任一快捷键旁的“取消绑定”，关闭设置后即保存。点击输入框可重新设置。
Windows 按程序切换声音。投屏 Chrome 或 Edge 时，WindowRelay 改用浏览器扩展，只把开始投屏时
显示的标签页声音送到电视，浏览器其他声音留在电脑上：

- **首次设置（每个浏览器一次）**：托盘菜单 →“浏览器标签页声音...”
  打开设置向导，每一步完成后会自动打勾：
  1. 安装扩展：点“从 Chrome 应用商店安装”，在该浏览器里打开
     [WindowRelay 扩展](https://chromewebstore.google.com/detail/pincbjilcflkjbklinjlleemmddhojhb)
     商店页（Edge 也能从这里装），点“添加至 Chrome”。无法访问商店时点“手动安装”：向导打开 `chrome://extensions`
     并把扩展文件夹路径复制到剪贴板，开启“开发者模式”→“加载已解压的扩展程序”→ 粘贴路径。
     如果先装了扩展，扩展的设置页会给出 WindowRelay 下载链接，App 启动后自动检测到。
  2. 允许看到声音输出：向导打开扩展的网站设置，把“麦克风”设为“允许”。浏览器只有这样才会告诉扩展声音输出的名称；
     不会录音，没有麦克风也可以。
  3. 快捷键：WindowRelay 通过扩展快捷键（默认 Alt+Shift+Y）启动标签页声音，因为浏览器要求由用户操作触发。
     如果被其他扩展占用而留空，在 `chrome://extensions/shortcuts` 随便设一个。
- **日常只用 WindowRelay**：选好电视的声音输出后开始投屏，WindowRelay 会自动触发已绑定的扩展快捷键，
  不用再点 Chrome 或 Edge 的扩展图标。如果扩展无法使用所选输出，画面照常投屏，浏览器声音留在电脑上。
  在该标签页点扩展图标，会弹出状态面板，一眼看到 WindowRelay、投屏、电视声音输出和
  这个标签页是否就绪，并可一键开始或停止发送声音；停止投屏后声音恢复到电脑。
- 正在送声音的标签页里视频全屏时，整个浏览器窗口会一起全屏，电视上只显示视频。

WindowRelay 免费开源。觉得好用的话，欢迎在 [Ko-fi](https://ko-fi.com/sinmentis) 请我喝杯咖啡。

## Support
WindowRelay is free and open source. If it's useful to you, you can
[buy me a coffee on Ko-fi](https://ko-fi.com/sinmentis) from the app's **About** dialog or the link below.

[![Support me on Ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/sinmentis)

## Credits & license
Based on [OnTopReplica](https://github.com/LorenzCK/OnTopReplica) by Lorenz Cuno Klopfenstein and
[OnTopReplicaPlus](https://github.com/K1tsune12/OnTopReplicaPlus) by K1tsune12. Not affiliated with or
endorsed by them. Licensed under [MS-RL](LICENSE).
