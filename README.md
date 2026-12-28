# My Apps

A private app store for my own apps. One server, and a native app for each platform.

| Part | Where |
|---|---|
| `app/` | The Android store (Kotlin, Compose) |
| `windows/` | The Windows store (C#, WPF, one small .exe) |
| `server/` | Lists and serves apps (Node, MySQL). It can't be published to over the web |
| `cloud/` | Accounts, devices and sync, for the SDK. `sh deploy/cloud.sh` puts it on ocivm0; the first time, run `~/apps/myapps/setup-cloud.sh` there afterwards |
| `tools/publish.py` | Builds, signs and publishes an app over SSH |
| `deploy/` | How the server runs on ocivm0 |
| `skill/publish-app/` | The skill that teaches agents to publish |
| `store/` | How My Apps itself looks in the store |

The SDK that other apps include is its own project: https://github.com/arafeh94/myapps-sdk. Keep it in `~/Projects/myapps-sdk`, or set
`MYAPPS_SDK`; its full tests are here, because they need the server: `python cloud/test/sdk-windows/run.py` (.NET Framework and .NET 8) and
`python cloud/test/sdk-android/run.py` (on this PC, no phone).

Address: https://apps.ngrol.de. Anyone can open it and download; only publishing is private, over SSH.
The older one, https://ocivm0.tail663633.ts.net:10000 (Tailscale Funnel), must stay: apps from before 2026-12-29 use it (Android My Apps 1.6, the SDK, and My Apps for Windows before 1.11.1 for accounts and sync), and newer ones for Windows when the first can't be reached. So does the short link https://is.gd/appstor.
My Apps 1.0 still uses the old Tailscale-only port 8445, so keep both.
A new device opens `/get/android` or `/get/windows` once. After that, My Apps updates itself.

## Data

HeatWave MySQL, reached from ocivm0. Its address is in `deploy/local.env`, which stays on this PC (see `local.env.example`). The database is shared with other apps, so every table starts
with `playstore_`: `playstore_apps`, `playstore_releases` (one row per app, platform and version).
App files and pictures are in `/srv/myapps/data` on ocivm0.

## Work on it

```
cd server && npm install && npm test              # in memory; set DB_HOST, DB_USER ... to test on a real MySQL
gradlew testDebugUnitTest assembleDebug -Pserver=http://10.0.2.2:8099    # the emulator's name for this PC
```

On a test phone, with a pretend Google and no real account. Each run gets a phone of its own from `~/Projects/tools/android-emulator` and stops it at the end:

```
python cloud/test/ai-android/run.py               # "AI for apps" through Android itself, about a minute
python cloud/test/joint/run.py --relay <folder>   # the whole way, with My Apps for Windows and Relay too, about 8 minutes
```

To look or tap yourself: `phone.py get`, then `drive.py <id> "open com.arafeh.myapps" read`, and `phone.py stop <id>`. Both have `--help`. What the runs tap is in
`cloud/test/sign-in.txt` and `cloud/test/joint/*.txt`, one step on a line, and `drive.py <id> --file` does it alone. `cloud/test/testphone.py` is for a new test.

```
dotnet build windows -c Release                  # windows/bin/Release/MyApps.exe
python windows/test/run.py --shots pictures      # installs, updates, tampering, every screen; nothing touches your own apps
```

The Windows tests use a separate build (`-c Test`) that only knows a temporary folder, a test registry key, a throwaway signing
key and a local server. Opening the normal `MyApps.exe` installs it, so don't open it just to look. Set `JSQR` to the folder of the
npm package `jsqr` to have the scan codes read back too.

The app targets SDK 36 on purpose: see the comment in `app/build.gradle.kts`.

## The launcher in the Windows store

Home shows what the Start menu has, without uninstallers, help pages and doubles; one click opens an app. The list is read in the background and kept in
`%LOCALAPPDATA%\MyApps\apps.json`. "Often used" and "Recent" in the menu are what Windows itself notes; My Apps only adds when it opened something itself (the last 20). An app that is taken out of either list stays out, until it is brought back in Settings, What shows. The menu shows your own apps and "Pinned", or one long list of all apps from A to Z; it is made once after the start and then only shown and hidden, so it opens at once. "Recent" is off until it is switched on in Settings: the last six, without what is pinned and without games. Nothing is pinned by itself, and Settings, What shows, hides apps and groups. Command prompts with something set up are only in the search.
Apps that did not come from the store are removed by Windows, on its own page. The button in the left corner of the taskbar (Windows 11, off until switched on in Settings; beside Start or Widgets when they are there) is
a small window of My Apps over the taskbar: nothing goes into Explorer. The taskbar owns it, so it also stays when Start opens and Windows lifts the taskbar above everything; it has its own thread, because an owned window shares the taskbar's keys and clicks. The menu slides up from behind the taskbar as one window. It hides with the taskbar and when there is no free place.

The windows are glass in the colour of the wallpaper (`Glass.cs`, `Theme.cs`). Windows makes the blur; the app reads the wallpaper once, and again when Windows
says it changed, and makes the tint as strong as the text needs (4.5:1 on the brightest place). Without transparency effects, on battery saver, in high contrast or on
an old Windows the same colours are solid. `Motion.cs` moves things only when Windows' "Animation effects" is on, and nothing waits for it.

## How the Windows store installs

Everything is for one user, in `%LOCALAPPDATA%\Programs`, without admin rights. `publish.py` signs a short text for each release
(package, version, SHA-256, how and where to install) with the key below, and the app has the public certificate built in
(`windows/art/release.pem`). It hides releases whose signature is wrong and checks the file before running or copying it, so a
break-in on the server can't put a program on a PC. The installed version is read from the .exe itself.

A Windows app can be sent in three shapes, and the person sees no difference (for packages, see below):

- **One .exe.** The store puts it in place (`copy`), or it installs itself (`self`).
- **A folder** (`folder`), packed as one zip. The store unpacks the new version beside the old one, closes the app, and swaps the two folders in
  one step. A list in the app's folder (`.myapps`) says which files are the app's. Everything else is the person's: it moves along with an
  update and stays after an uninstall. If the PC is switched off in the middle, the next start puts it right.
- **An installer** (`setup` or `msi`), for apps that need one. The store starts it, checks that the app is there, and later starts the app's
  own uninstaller. It can't undo what an installer did, so prefer a folder.

**An app in a Windows package** (`package` with `exe`, an MSIX). Windows installs it only when it trusts the certificate that signed it, for the whole PC. The first
time, the store therefore starts Windows' own `certutil` as administrator, and Windows asks the person. The certificate and the names of what the app needs
from Microsoft (.NET 8, Windows App Runtime) are in the signed text; what is missing comes from winget. The store notes which copies it installed
(`packages.txt`) and updates only those: a copy from somewhere else is updated from there. A package that runs is never updated by itself, only when the
person or the app asks (`update`, in `docs/sdk.md`), and an app that would lose work holds the event `Local\MyApps.Busy.<package>` meanwhile. My Apps before
1.11 doesn't show such a release, and goes on with an older one. Removing it is left to Windows, which also deletes the app's data.

**A package from its own page** (`package` with `get`) isn't sent at all. The release is signed like the others, but only says how to know the app: its package
family, the program inside it and the page it comes from. The store lists it, offers that page (Get), sees which version is there, opens it, and lets it
sign in, however it was installed. It never installs, updates or removes it: the app updates itself, and Windows removes it. My Apps before 1.4 doesn't show
these apps.

It updates apps after five minutes without mouse or keyboard, and never one whose window is open.
A raised `<Version>` in `windows/MyApps.csproj` is a new version of the store. Settings, log: `%LOCALAPPDATA%\MyApps`.

## Signing key

`~/.android/myapps-release.jks` and `myapps-release.password`. Every app in the store is signed with it.
Without it no installed app can be updated, so keep a copy somewhere other than this PC.

Put a new version of the server or the web version online with `sh deploy/server.sh`. The web version is `server/web/`.

## Licence

MIT, see `LICENSE`. The font in `server/web/inter.woff2` is Inter, under the SIL Open Font License 1.1.
