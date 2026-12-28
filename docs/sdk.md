# My Apps SDK: design

Status, 2026-12-27: live, for Windows and Android. Built: the server (`cloud/`), the Windows SDK (its own
project, github.com/arafeh94/myapps-sdk), sign-in and the account page in My Apps for Windows and Android, the Android SDK, and ClipVault's
sync on both. The Android sign-in was tested with a stand-in for Google only. On Android there is no Google push yet: apps listen while they are on
the screen, through `CloudProvider` in My Apps. Not built: push, Notify, services that apps add themselves.
Being built: AI for apps, answered by the person's own PC. Its contract is `docs/ai.md`; the server's part is `cloud/ai.js`.
Built but not online yet: Files, a private store with an end date. Its contract is `docs/files.md`; the server's part is `cloud/files.js`.

    APPS  ->  SDK (Android, Windows)  ->  OCIVM0, one door  ->  SERVICES

Apps only know the SDK. The SDK has one connection to the door on ocivm0. The door checks who is calling and passes
the request to a service. Services are separate and can be added or restarted on their own.

| Service | What it gives an app | Sign-in | When |
|---|---|---|---|
| Updates | New versions (the store does this today) | no | exists |
| Account | Sign in, my devices, sign out a lost one | - | first |
| Sync | Send and receive only what changed | yes | first |
| Notify | Messages to my other devices | yes | second |
| Files | Big files for the person's other devices, for 7 days at most | yes | built |

## Decided by the user
- The drawing above: apps, SDK for Android and Windows, ocivm0 in the middle, services behind it.
- There is a sign-in, with Google. (The store itself stays open: browse, download and update without an account.)
- Only My Apps signs in with Google. Other apps have "Sign in with My Apps": My Apps asks the person once and gives the app
  its own key. So signing in needs My Apps on the device; after that the app talks to the server by itself.
- ClipVault syncs only this way. Its API key, passphrase, Push and Pull go away.
- Signing in with Google is enough on a new device. No recovery code and no approval from another device; the other
  devices only show "Laptop was added", with a button to sign it out.
- ClipVault's data is encrypted with a random key for each account. The server keeps those keys, locked with a master key
  that is outside the database. So a copy of the database can't be read, but someone who takes over the server or the
  person's Google account could read the data. The user knows and accepts this. The email address is never the key.

## Assumed until the user says otherwise
- Every app's data is encrypted the same way.
- 100 MB for each app of a person. It is a ceiling: nothing is reserved. `cloud/apps.json` can give one app another one:
  `{ "package": "com.arafeh.crew", "megabytes": 200 }` in place of its name.
- Sleeping Android phones are woken with Google's push service, which only carries "something changed".
- When two devices change the same item, the newer change wins.
- An app asks for sign-in only when a feature needs it.

## How it works
- **Sign-in:** Android uses the system's Google sheet; Windows opens the browser and comes back to the app (PKCE, local
  address). The server checks Google's token once, then gives the device its own key. Keys are stored only as hashes
  and can be cancelled one device at a time. Google is asked only for the id, name and email address.
- **One sign-in per device:** My Apps holds it. Another app asks My Apps, the person allows it once, and that app gets a
  key that reaches only its own data. Without My Apps, the app offers to
  get it.
- **Sync:** every change gets the next number for that person and app. A device sends changes, is told "something
  changed", and asks for everything after the last number it has. Missed signals therefore lose nothing. Changes made
  offline wait on the device. Deleted items leave a marker, so an old device can't bring them back.
- **Limits:** a size limit for each item and app, and a limit on requests, because anyone can make an account. See below.
- **Data:** HeatWave, database `apps`, tables `account_*` and `sync_*`. The public store's login can't read them.

## Limits

| What | Now | Where |
|---|---|---|
| An item | 4 MB of UTF-8 (512 KB before December 2026) | `LIMITS.item` in `cloud/app.js` |
| One app of one person | 100 MB | `LIMITS.app`, or `cloud/apps.json` |
| What an app sends at once | 25 MB, because a byte can take six in JSON. All other questions: 64 KB | `LIMITS.body` |
| One page of changes | 4 MB, or one item | `LIMITS.page` |
| Worked on at once | 20 MB; the rest waits its turn, up to 15 seconds, then hears `busy` (503) and tries again | `LIMITS.busy` |

- **Apps never write the number down.** Every answer about sync has `"limits": { "item": 4194304 }`, and the SDK gives it as `ItemLimit` or
  `itemLimit`. A server that doesn't say it allows 512 KB. To know it before anything is sent, the SDK asks for the changes after
  9007199254740991, a number that is never reached.
- On Android the installed My Apps passes on only so much at once, and says it in the answer's Bundle as `most`. My Apps up to 1.2 doesn't, and
  takes 8 MB, so there the limit stays 512 KB until My Apps is updated.
- An item that is too big for the server of that moment waits on the device, and everything else goes on.
- When an app is full (`full`, 413), what it deleted is sent first, which makes room for the rest.
- Older versions of an app notice nothing: they ignore `limits`, and only ever get their own app's items. `/v1/account` says the limit of
  each app; its `limit` for the whole account is their sum, for My Apps up to 1.2.
- **Memory:** `node cloud/test/load.js 40` sends and gets 4 MB on 40 connections at once. Measured on Windows: about 320 MB at most, and it runs
  out of memory without the turns. The pod has 1 GB, of which Node's heap may take 256 MB. `node cloud/test/load-ai.js` measures sync together with "AI for apps", 300 people with a PC and a phone each, and who drops off in the middle.
- **Database:** an item is sent to it as hex, so 4 MB needs a `max_allowed_packet` of a little over 8 MB. When it is smaller the server starts
  with a lower limit and says so in its log. A `MEDIUMBLOB` holds 16 MB.

## How an app asks My Apps on Windows
- My Apps listens on a pipe that only this Windows user can open (`Broker.cs`). One line of JSON each way: `want` is `key`, `open` or `update`.
- `{ "v": 1, "want": "open" }` opens My Apps on the account. With `"app": "com.arafeh.retouch"` (after My Apps 1.5) it opens that app's page. The app doesn't have to
  be installed, and any program of this person may ask. An app the store doesn't have shows the store; without a connection the page comes once there is one.
  My Apps up to 1.5 ignores `app` and opens on the account, or on the store when nobody is signed in.
- `MyApps.exe --app com.arafeh.retouch` (after My Apps 1.9.0, which ignores it) does the same without the SDK, also when My Apps has to start or install itself first. It only opens the page. An app the
  store doesn't have, no connection and no list from the last time, or a name with anything but letters, digits, dots and underscores (at most 100) shows Home. A My Apps that already runs gets
  the name through the pipe, with `"else": "home"`.
- Without My Apps on the PC, the SDK opens the website: `/`, or `/app/<package>`. For an app it doesn't have, that page says so and links to all apps.
- My Apps looks up which program is asking. It must be the installed copy of that store app, at the path in the signed release. A change of
  `path` in a release therefore changes who may ask.
- An app in a Windows package (MSIX) gets a new folder with every version. Its release names the package family instead, and My Apps asks Windows
  about the process: the family must be that one, and the program must be the one the release names, in that package's own folder. The family
  alone is not enough, because Windows also gives it to other programs that the app starts, such as WebView2.
- It doesn't matter how a packaged app was installed: the copy of this person can sign in.
- `{ "v": 1, "want": "update", "app": "com.arafeh.crew" }` (from My Apps 1.11) updates an app that is on this PC to the newest version in the store. Any program of this
  person may ask. The answer comes when it is done: `ok` and `version`, or `error` and `message`. An app that updates itself is closed on the way, and started again.
- An app that would lose work when it is closed creates the event `Local\MyApps.Busy.<package>` and keeps it for that long: a packaged app is then not closed.
- The SDK does nothing with My Apps until the app calls `SignIn` or `OpenMyApps`, or asks `HasMyApps`.
- Tried from inside a real package: the pipe, `%LOCALAPPDATA%\Programs\MyApps`, DPAPI, and starting a program, which then runs outside the package.
- The SDK checks that the program at the other end is the installed My Apps, so nothing else can hand out a key to its own account.
- The SDK starts My Apps when it is not running. With "Start with Windows" off, My Apps closes again within a minute or so.

## Order
1. Door, Account and Sync, with the Windows SDK. ClipVault on two PCs is the first user.
2. The Android SDK and push, then ClipVault for Android.
3. Files, then Notify.
