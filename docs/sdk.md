# My Apps SDK: design

Status: being designed with the user since 2026-12-27. Nothing is built.

    APPS  ->  SDK (Android, Windows)  ->  OCIVM0, one door  ->  SERVICES

Apps only know the SDK. The SDK has one connection to the door on ocivm0. The door checks who is calling and passes
the request to a service. Services are separate and can be added or restarted on their own.

| Service | What it gives an app | Sign-in | When |
|---|---|---|---|
| Updates | New versions (the store does this today) | no | exists |
| Account | Sign in, my devices, sign out a lost one | - | first |
| Sync | Send and receive only what changed | yes | first |
| Notify | Messages to my other devices | yes | second |
| Files | Pictures and big files | yes | later |

## Decided by the user
- The drawing above: apps, SDK for Android and Windows, ocivm0 in the middle, services behind it.
- There is a sign-in, with Google. (The store itself stays open: browse, download and update without an account.)
- ClipVault's data is encrypted on the device, so the server can't read it. A new device is approved from one already
  in use, or with a recovery code.

## Assumed until the user says otherwise
- Other apps choose for themselves whether their data is encrypted the same way.
- Sleeping Android phones are woken with Google's push service, which only carries "something changed".
- When two devices change the same item, the newer change wins.
- An app asks for sign-in only when a feature needs it.

## How it works
- **Sign-in:** Android uses the system's Google sheet; Windows opens the browser and comes back to the app (PKCE, local
  address). The server checks Google's token once, then gives the device its own key. Keys are stored only as hashes
  and can be cancelled one device at a time. Google is asked only for the id, name and email address.
- **One sign-in per device:** My Apps holds it. Another app asks My Apps, the person allows it once, and that app gets a
  key that reaches only its own data. Without My Apps installed, the SDK signs in by itself.
- **Sync:** every change gets the next number for that person and app. A device sends changes, is told "something
  changed", and asks for everything after the last number it has. Missed signals therefore lose nothing. Changes made
  offline wait on the device. Deleted items leave a marker, so an old device can't bring them back.
- **Limits:** a size limit for each item, person and app, and a limit on requests, because anyone can make an account.
- **Data:** HeatWave, database `apps`, tables `account_*` and `sync_*`. The public store's login can't read them.

## Order
1. Door, Account and Sync, with the Windows SDK. ClipVault on two PCs is the first user.
2. The Android SDK and push, then ClipVault for Android.
3. Notify, then Files.
