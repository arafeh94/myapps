# Files: a private store with an end date

The contract between the server (`cloud/files.js`), the two SDKs and the apps. First used by VidDown (`com.arafeh.downloader`, the same name on Android
and Windows) to get a downloaded video from one device of a person to another. Any app of the store can use it later.

What an app shows about its files (title, picture, who has it) is ordinary sync. Files holds only the bytes, for 7 days at most, and tells nobody about them:
the app writes the file's id into its own item, and another device reads it there.

## 1. For an app

- The **id** is 32 hex digits, made by the app with the SDK before the upload. Keep it. Starting an upload again with the same id and the same file goes on
  where it stopped, also after the app or the device was restarted.
- Bytes go straight between the app and the server, over HTTPS. The SDK gets short-lived tickets by itself and gets new ones when they run out.
- After a break the SDK goes on by itself. Only when nothing at all moves for about a minute does it give up with `offline`; call the same again later.
- Only the same person in the same app reaches a file. A wrong id is `gone`, like one that ended.
- A file can be downloaded when all of it has arrived. Write the id into the synced item after `done`.
- Files end by themselves, `days` (1 to 7) after the upload was finished. Unfinished uploads go 24 hours after they were started.
- When a new file needs room, this app's oldest finished files go first. Their ids are in `removed`, so the app can take away their rows.
- Signing out of all devices, removing the app from the account, or deleting the account removes the files. Signing out one device doesn't.

### Android (`MyAppsCloud.kt`)

The app needs `android.permission.INTERNET`; without it every call fails with `no-internet-permission` and nothing else changes. Tickets come through My Apps.
All callbacks come on the main thread, and none after `cancel()` was called there.

```kotlin
val id = cloud.files.newId()
val going: CloudTransfer = cloud.files.upload(id, CloudSource.of(file), "video/mp4", days = 7,   // or CloudSource.of(context, uri)
    network = null,                                    // an android.net.Network: only over this one, such as the Wi-Fi a JobScheduler job or a WorkManager worker was given
    progress = { sent, all -> },                       // at most four times a second
    failed = { e: CloudException -> e.code },
    done = { f: CloudFile -> f.until; f.removed })     // until: ms, UTC
going.cancel()                                         // what has arrived stays, for 24 hours

cloud.files.download(id, to = File(dir, "video.mp4"), network = null, progress = { got, all -> }, failed = { }, done = { file -> })
cloud.files.delete(id, failed = { }, done = { })       // also stops an upload; a file that is gone counts as deleted
cloud.files.space(failed = { }) { s: CloudSpace -> s.used; s.limit; s.biggest; s.files }   // files: this person's in this app, as CloudFile
```

`CloudFile`: `id, size, type, received, done, until, removed`. A Worker or service that has to wait can use a `CountDownLatch` or `suspendCancellableCoroutine`
around it, never on the main thread. The SDK has no service of its own: keep the process alive (foreground service or worker) while something goes.

### Windows (`MyAppsCloud.cs`)

```csharp
var id = Cloud.NewFileId();
CloudFile f = await cloud.Upload(id, path, "video/mp4", 7, (sent, all) => { }, cancel);   // f.Until: DateTime in UTC; f.Removed
await cloud.Download(id, path, (got, all) => { }, cancel);                                // progress comes on a background thread, at most four times a second
await cloud.DeleteFile(id);
CloudSpace s = await cloud.GetSpace();                                                    // s.Used, s.Limit, s.Biggest, s.Files
```

They throw `CloudException` with a `Code`, and `OperationCanceledException` when cancelled.

**Both:** a download is written to `<target>.<id>.part` next to the target and gets its name when all of it is there; an existing target is replaced. The part
stays after a break or a cancel, and the next download of that id goes on from it. When the app gives up on a file it deletes the part itself. The file that is
uploaded must stay as it is until `done`: another length is noticed (`changed`), another content of the same length is not.

### Codes

| Code | Meaning | What the app does |
|---|---|---|
| `offline` | can't be reached, after the SDK tried for a while | again when there is a connection |
| `signed-out` | no account, or signed out | nothing: the app hears `signedOut` too |
| `gone` | no such file (any more): ended, removed, made room, damaged, or never this person's | take the row away, or upload again with a **new id** |
| `not-ready` | it is not all there yet | later |
| `file-too-big` | over `biggest`: 50 MB for VidDown; or over this app's whole space | don't share it |
| `full` | uploads that are not finished, or this person's other apps, take the space | later |
| `day-full` | this person sent 30 GB or got 60 GB today (UTC) | tomorrow |
| `server-full` | the server has no room for anybody now | in some hours |
| `changed` | the file on this device changed while it was sent | upload again with a new id |
| `going` | this file is already going up or coming down in this app | nothing |
| `id-used` | this id belongs to an upload with another size, type or days | a new id |
| `no-files` | Files is not open to this account, or this app has no space for files | hide sharing, and ask `space` again at the next start or sign-in: it can change. Nothing else is affected, and `delete` still works |
| `files-off` | the server has no Files (now) | as `offline` |
| `disk` | reading or writing on this device failed, usually because it is full | say so |
| `no-internet-permission`, `old-store`, `no-store` | Android: the permission is missing; My Apps is from before Files; My Apps is missing | -; "Update My Apps"; - |

`ticket`, `offset`, `busy`, `slow-down` and `too-many` are handled inside the SDK: it asks again, or waits for its turn.

## 2. Limits

| What | Now | Where |
|---|---|---|
| One file | 50 MB for VidDown (52 428 800 bytes), 4 GB for apps without a number. For new files: bigger ones that are there or half sent stay until their end | `fileMegabytes` in `cloud/apps.json`, `FILES.biggest` in `cloud/files.js` |
| Who may use it | only chosen accounts, see section 5 | `FILES_PEOPLE` in the cluster's secret `cloud`, never in this repository |
| One app of one person | 10 GB for VidDown, 0 for apps without a number | `filesMegabytes` in `cloud/apps.json` |
| One person in all apps, when it is open to everybody | a tenth of everything: 6 GB. `limit` and `biggest` say what is left of it for this app | `FILES.fair` |
| Files of one app of a person | 500; the oldest go first | `FILES.many` |
| Everybody together | 60 GB of what really arrived | `FILES.total` |
| Free on the disk, always | 20 GB | `FILES.free` |
| One part of an upload | 8 MB | `FILES.part` |
| Uploads at once: one person / all | 2 / 40 | `FILES.up`, `FILES.upAll` |
| Downloads at once: one person / all | 3 / 60 | `FILES.down`, `FILES.downAll` |
| One person a day (UTC), sent / got | 30 GB / 60 GB. Getting is limited because the server's traffic costs money above a point | `FILES.sent`, `FILES.got` |
| A ticket | 15 minutes, for starting: a download that runs goes on | `FILES.ticket` |
| New files of a person | 200 in 10 minutes | `FILES.fresh` |
| Nothing moves | 60 seconds, then the connection ends | `FILES.quiet` |

## 3. The calls

With the app's normal key (`Authorization: Bearer ma_...`), JSON both ways, on Android through My Apps. Only GET and POST. `<id>` is 32 lower-case hex digits.

**`POST /v1/files`** `{ "id", "size", "type": "video/mp4", "days": 7 }` starts one, before any byte is sent:

    { "file": { "id", "size", "type", "received": 0, "done": false, "until": <ms> }, "removed": ["<id>", ...], "ticket": "mf_...", "part": 8388608 }

The same again gives the same file as it is now, so a lost answer costs nothing. While it isn't done, `until` is when the unfinished upload goes.

**`POST /v1/files/<id>/put`** `{}` goes on with one: the same answer, without `removed`. Without a `ticket` when it is done already.
**`POST /v1/files/<id>/get`** `{}` gives `{ "file", "ticket" }` for a download; 409 `not-ready` when it isn't all there.
**`POST /v1/files/<id>/delete`** `{}` gives `{}`, also when there is no such file.
**`GET /v1/files`** gives `{ "used", "limit", "biggest", "days": 7, "files": [ ... ] }`, the newest first. `biggest` is the most one new file may have now.

With a ticket (`Authorization: Bearer mf_...`), straight to the server. A ticket opens one file in one direction, for the device and app that asked, and ends
with their key. It is never in an address and never in a log.

**`PUT /v1/files/<id>/data`**, with `Upload-Offset: <received>` and a `Content-Length` of 1 to 8 MB. The body is the bytes from there on. The answer is
`{ "file": {...} }` with the new `received`; `done` is true after the last byte. What came before a break counts, in steps of 64 KB, so nobody needs to send a
whole part in one go. A new PUT for the same file ends the one before it. The key is looked up again
after the bytes came: when it was signed out meanwhile, nothing of that part counts (401 `ticket`). 409 `offset` when the offset isn't `received`: ask `/put` where it stands.

**`GET /v1/files/<id>/data`**, with or without `Range: bytes=<from>-` or `<from>-<to>`: 200 or 206, always `application/octet-stream`, `Content-Disposition:
attachment` and `nosniff`. A `Range` that doesn't fit, or another form of it, is 416. When the server finds damaged or cut data it breaks the connection before
the bad piece, so the answer is shorter than its `Content-Length`; afterwards the file is `gone`.

Errors are `{ "error", "code" }`: 400 (wrong question), 401 `signed-out` or `ticket`, 403 `no-files`, 404 `gone`, 409 `id-used`, `offset`, `not-ready`, 413
`file-too-big`, `full`, 416, 429 `slow-down`, `too-many`, `day-full`, 503 `busy`, `server-full`, `files-off`.

## 4. How it is kept

- `FILES_DIR/<random name>` holds pieces of 64 KB, each locked with AES-256-GCM, a new random nonce for every write and a random key for each file. That key and
  the type are locked with the account's own key, as everything else (`cloud/vault.js`). Each piece is tied to its person, app, file, length and place, so a
  piece that was changed, moved, or left out is noticed. Size and times are readable in the database (`files_items`), names are not kept at all.
- `received` moves only after the bytes are on the disk (`fsync`), so a crash costs at most the last part.
- Rows go first, then the file on the disk. When the server starts, and every 10 minutes, everything that ended goes, and every file on the disk without a row.
- If its folder or tables are missing, Files is off and says so in the log; accounts and sync go on.

## 5. The way from the internet

Tailscale Funnel ends TLS on ocivm0 and passes `/v1` to the pod. Looked up in the source of the installed version (1.106.6, `ipn/ipnlocal/serve.go`): its web
server sets no limit for the size of a request and no time limit for reading, writing or a whole answer, and it streams both ways. It writes `X-Forwarded-For`
itself, and what a caller puts there is thrown away. So 8 MB parts and downloads of an hour pass. What limits is:
- Funnel's own speed, which Tailscale doesn't promise. Measured from outside: 2.8 MB/s down, so 1 GB takes about 6 minutes. Sending was not measured.
- Our server, which gives one request 5 minutes to come in. For 8 MB that needs 28 KB/s; a slower line is cut and goes on with what arrived.

**The deployment needs, once:**
1. A folder on ocivm0 for the pod's user (1001): `install -d -m 700 /srv/myapps/files`. `deploy/cloud.sh` makes it. It is its own volume, `/files`, next to
   the read-only code, and not inside `/srv/myapps/data`, which the store shows to everybody.
2. Rights of the database login on the new tables `files_items` and `files_days`: run `~/apps/myapps/setup-cloud.sh` again. Until then Files is off.
3. Who may use it: `setup-cloud.sh` asks that too. Until it is answered, nobody may.
4. My Apps for Android with the new calls in `CloudProvider.kt`; 1.6 or newer; older ones make the SDK say `old-store`.

**Who may use Files** is `FILES_PEOPLE`: Google addresses with commas between them; `*` is everybody, empty or missing is nobody. It is kept only in the
cluster's secret `cloud`, and its addresses are never logged. To change it, run `setup-cloud.sh` again and type the whole list; Enter leaves it as it is, `-` is nobody.
- The server compares it with the address Google last confirmed for the account, from its last sign-in, capital letters or not. It looks at every new ticket
  and at the list of files. Write the address as My Apps shows it: for Gmail, `a.b@` and `ab@` are two different entries here.
- Somebody who is taken off gets no new tickets. Their files stay until they end, at most 7 days, and they can still delete them.
- Open to everybody, ten accounts can still fill the server, each with its fair part. A list is what really keeps strangers out.

**Is it on?** `curl https://ocivm0.tail663633.ts.net:10000/v1/files/00000000000000000000000000000000/data` needs no key. `ticket`: Files is on. `files-off`: the
folder or the database rights are missing. `Not found`: the server is from before Files.

**Memory:** files hardly add anything at rest, and about 1.5 MB for each one on its way. With every place of sync, AI and Files taken at once
(`ONLY=three node cloud/test/load-ai.js`) it was 415 MB at most of the pod's 1024. `kubectl top` can show more after big files: that is the disk's cache, which is given back.
At the speed of the way from the internet Files takes next to nothing from sync and AI. With 100 MB/s, only possible inside the server's network, sync drops to about a third, and waits up to 17 seconds.

## 6. Trying it without the real server

The real server on this PC with a stand-in for Google, its own database (needs `mysqld` on the PATH) and a temporary folder, all gone when it stops:

    cd cloud && npm ci && node test/files-server.js          # http://127.0.0.1:8098, and its control at 8097

- `GET http://127.0.0.1:8097/key?who=ann&machine=pc&app=com.arafeh.downloader` gives `{ "key", "name", "email" }`: what My Apps does after "Allow". The same
  `who` with another `machine` is the same person's second device.
- `/down` and `/up` break the connection and bring it back; `/break` only breaks it once. `/files-end?who=ann` ends all of a person's files now. `/files-small?megabytes=20` changes the space
  of VidDown for new files. `/files-biggest?megabytes=50` sets the most for one file, as the real server has it; here it
  is 4 GB at the start. `/files-people?list=bob@example.com` opens Files only to those, so everybody
  else gets `no-files` (the address of `who` is `<who>@example.com`); without `list` to everybody again, as at the start. Here the fair part is off. `/errors` shows what went wrong in the server. `/quit` stops it.

**Windows:** set `CloudOptions.Server` to `http://127.0.0.1:8098`. Signing in needs My Apps: `python cloud/test/stand-in/build.py <folder>` makes a small
`MyApps.exe` that says yes for a person. Start `<folder>\MyApps.exe ann pc com.arafeh.downloader`, and set `CloudOptions.MyApps` to its path and `MyAppsPipe` to
`MyApps.stand-in`. Another person or machine: start it with other names, one at a time.

**Android:** copy `cloud/test/sdk-android/src/test/java/TestDoor.kt` into the app's debug sources and make the Cloud with `door = TestDoor("ann", "phone")`; set
`cloud.files.server = "http://10.0.2.2:8098"` (the PC, seen from the emulator), then call `door.allow()` on a background thread and `cloud.signedIn(null)`. The debug build needs a
network security config that allows cleartext for `10.0.2.2`. The SDK takes an address without HTTPS only for this PC and the emulator's.
