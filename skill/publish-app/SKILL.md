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

One `.exe` that needs nothing else beside it, for one user, without admin rights. `store.json` also needs:

```json
"package": "com.arafeh.clipvault",
"windows": { "build": "command that makes the exe", "exe": "bin/ClipVault.exe", "install": "self", "path": "ClipVault/ClipVault.exe", "minOs": 18362 }
```

- `package`: a name that never changes. Use the same one as the Android app, if there is one.
- `build`: optional, runs in the project folder. `exe`: the file it leaves.
- `install`: `self` when opening the .exe installs or updates it (My Apps, ClipVault). `copy` when the store should close it,
  put it in place, make the Start menu shortcut and start it again. If unsure, `copy`.
- `path`: where it ends up, inside `%LOCALAPPDATA%\Programs`: one folder and one .exe. With `self` it must be exactly where the app
  installs itself, because the store reads the installed version from that file. Never change it later.
- `minOs`: the Windows build it needs: 18362 is Windows 10 (1903), 22000 is Windows 11.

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
