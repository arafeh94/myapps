---
name: publish-app
description: Publish an app, or a new version of one, to My Apps, the user's private app store on ocivm0. Use when the user asks to publish, release, ship or upload an Android or Windows app to the store / playstore / My Apps, to add a new app to the store, to get an app onto their phone or other devices, or to see what the store has.
---

# Publish an app to My Apps

My Apps is the user's own store: https://ocivm0.tail663633.ts.net:10000. **It is public: anyone can download what you publish.**
Before an app's first publish, check that nothing private is inside it (passwords, keys, personal data).
Project: `C:\Users\Arafeh\AndroidStudioProjects\MyApps`. Publishing goes over SSH (`ssh ocivm0`) and
**only** through the command below. There is no upload address, and none may be added.

```
python C:/Users/Arafeh/AndroidStudioProjects/MyApps/tools/publish.py --list
python C:/Users/Arafeh/AndroidStudioProjects/MyApps/tools/publish.py <project folder> --notes "..." --check
python C:/Users/Arafeh/AndroidStudioProjects/MyApps/tools/publish.py <project folder> --notes "..."
```

It builds the release (for Android it runs the unit tests too), signs it with the store's key, checks everything and sends it.
A project with an Android and a Windows app also needs `--platform android` or `--platform windows`; each has its own versions.

## Steps

1. **Only publish when the user asked for it.** It reaches their devices at once.
2. **Look at `--list`.** The version code must be higher than the one in the store. Raise `versionCode` by 1 and set
   `versionName` in the project's `app/build.gradle.kts`, and commit that with the project's usual rules.
   A Windows app has no version code of its own: raise the **file version** of its .exe (1.4.2 becomes 1004002).
3. **First time for this app?** Make the `store/` folder (below).
4. **Write the notes** for the person using the app: one or two plain sentences on what they will notice.
   No commit names, file names or jargon.
5. Run with `--check`, fix what it reports, then run without it.
6. Run `--list` again and tell the user the app, version and notes. Devices notice within a day, or at once with Check now.

## The store folder of a project

| File | What |
|---|---|
| `store/store.json` | `name`, `tagline` (under 40 letters), `description` (1-3 sentences), `category` (`Games` or `Tools`), `color` |
| `store/icon.png` | 512x512, full square: the store rounds the corners |
| `store/banner.png` | 876x492, optional, but only apps with a banner show at the top of the home screen |
| `store/shot-0.png` ... `shot-9.png` | phone screenshots, optional. Real ones only, from the emulator |
| `store/windows-shot-0.png` ... | the same for the Windows app |

`color` is the app's own **dark** colour: it fills the top of its page under white text, and the command refuses light ones.
Icon and banner are a small 3D (isometric) object that stands for the app, in soft colours, on a plain background.
Look at `Stackfall/store` and `MyApps/store`, and make new ones in FigCraft (the `artcraft` skill), then show the user.

## Windows apps

For one person, without admin rights. Choose the first that fits, and put it in `store.json`:

| `install` | When | Fields |
|---|---|---|
| `copy` | one `.exe` that needs nothing beside it | `"exe": "bin/App.exe"`, `"path": "App/App.exe"` |
| `self` | one `.exe` that installs or updates itself when opened (My Apps, ClipVault) | the same |
| `folder` | an `.exe` with DLLs or data beside it (Electron, games) | `"folder": "dist/App"`, `"path": "App/App.exe"` |
| `setup`, `msi` | only when the app really needs its installer | see below |
| `package` | an MSIX that people get from its own page and that updates itself (Crew) | see below |

```json
"package": "com.arafeh.clipvault",
"windows": { "build": "command that makes the exe", "exe": "bin/ClipVault.exe", "install": "self", "path": "ClipVault/ClipVault.exe", "minOs": 18362 }
```

- `package`: a name that never changes. Use the same one as the Android app, if there is one.
- `build`: optional, runs in the project folder. `exe`: the file it leaves.
- `path`: where it ends up, inside `%LOCALAPPDATA%\Programs`: one folder and one .exe. With `self` it must be exactly where the app
  installs itself, because the store reads the installed version from that file. Never change it later.
- **Folder apps:** point `folder` at the finished app, with the `.exe` of `path` at its top. The command makes the zip: never zip it
  yourself. The store replaces the app's files on every update and keeps all others, but the app should still save its settings in
  `%APPDATA%` or `%LOCALAPPDATA%`. If the `.exe` has no file version, add `"version": "1.2"` and raise it for every release.
- **Installers:** `path` starts with `Programs`, `LocalAppData`, `ProgramFiles` or `ProgramFiles32`, such as `ProgramFiles/App/App.exe`.
  `setup` also needs `"version"` (what the installed app shows), `"arguments"` (what makes it run without questions: `/S` or `/VERYSILENT`)
  and, when known, `"uninstall"` (its key in Windows' list of apps, such as `App_is1`). An `.msi` brings its own version and key.
  Installers in Program Files ask for admin rights, so those updates wait until the person starts them.
- **Packages:** `"path"` (the program inside the package), `"family"` (`Get-AppxPackage` shows it as PackageFamilyName), `"app"` (the Application Id in
  the manifest), `"get"` (the https page people get it from) and `"version"`. Nothing is uploaded, and people don't need the store to have the app. Publish again
  only to change what the store shows, not for every version.
- Only publish apps the user may share: their own, or ones whose license allows it.
- `minOs`: the Windows build it needs: 18362 is Windows 10 (1903), 22000 is Windows 11.

## AI

`"ai": ["ask"]` in `store.json` (Android and Windows) declares that the app asks the AI on the person's PC through the SDK. It is signed in a text of its own
(`docs/ai.md`), and the PC refuses an app without it. Only add it when the app has such a feature. The store's server must have been updated for it once
(`deploy/server.sh`): when it was, the last line of publishing says `declared: ai=ask`. If it doesn't, tell the user.

## Signature

The signature covers the file, version, install mode and path. The Windows store refuses anything signed with another key.

## Rules

- **The signing key** is `~/.android/myapps-release.jks` with `myapps-release.password`. Never print, copy, commit or replace
  them. If they are missing, stop and tell the user to restore the backup: a new key means no installed app can ever
  be updated. Never use `--new-key` yourself.
- An app that is on a phone from Android Studio (debug build) can't be replaced by the store's copy. The user has to
  uninstall it first, which deletes that app's data. Say so before they do it.
- Apps that target SDK 37 can't reach local addresses without `ACCESS_LOCAL_NETWORK`. An app that talks to ocivm0 should target 36.
- Google Play Protect may offer to scan a new app. "Install without scanning" is under More details.
- Never write to the `playstore_*` tables or `/srv/myapps/data` by hand, and never touch other apps' tables in that database.
- A published version can't be changed. To fix one, publish a higher version.
