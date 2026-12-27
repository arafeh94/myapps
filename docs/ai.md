# AI for apps: the contract

An app calls `sdk.ask("...")` and the AI on the person's own PC answers, through My Apps for Windows and Relay. The AI only answers: it runs
nothing and opens no files on the PC. This page is what the server (`cloud/`), My Apps for Windows, My Apps for Android, the SDK and
`tools/publish.py` agree on. Whoever changes one of them changes this page first.

    phone:  app -> SDK -> My Apps for Android (adds the key, locks) -> server (passes on) -> My Apps for Windows (checks, unlocks) -> Relay
    PC:     app -> SDK -> My Apps for Windows (checks) -> Relay

Status, 2026-12-27: on the branch `apps-ai` the server's part for text (`cloud/ai.js`) and the publishing part of section 7 are built. Nothing is online. My Apps for Windows is being built; My Apps for Android and the SDK are not. Files are step 7.

**Who does what**
- The **server** knows who asks (the key), passes locked boxes, and keeps them in memory only. It never stores or logs them. All it stores is which PC answers.
- **My Apps for Android** locks and unlocks, and remembers which PC it trusts. The app and its SDK never see a key or a box.
- **My Apps for Windows** decides: it checks the signed declaration, the person's Allow and the day's limit before *every* question, whatever the server said.

Words: *PC* is a Windows device signed in to My Apps with "AI for apps" on. *Line* is the connection a ready PC keeps open. *Box* is a locked question or answer.

## 1. States and errors

| State | Meaning | What the app does |
|---|---|---|
| `ready` | A PC is there and the person allowed this app | ask |
| `needs-allow` | The person has not allowed it yet. `where`: `pc`, or `phone` when this phone must first accept a new PC | offer "Allow", which calls `allow` |
| `off` | The answering PC isn't there: off, asleep, offline, signed out, or "AI for apps" is off. Another PC that is on doesn't step in | say "Your PC is off" |
| `no-ai` | The PC is there, but its AI can't answer: Relay is missing or needs an update, or no AI is signed in | say "Set up AI on your PC" |
| `not-declared` | The app's release doesn't declare `ai` | hide the feature; this is a mistake of the app's maker |
| `limit` | This app asked as much as it may today | say so, try tomorrow |

When several are true, the first of these counts: `off`, `not-declared`, `no-ai`, `needs-allow`, `limit`, `ready`. `no-ai` is the PC's own state, the same for every app that is declared. It comes before `needs-allow`, because
allowing an app helps nobody while the PC has no AI, and after `not-declared`, because setting up the AI wouldn't help that app.

`ready` is what was true a moment ago. A PC that lost its power is only noticed at the first question, which then fails with `off` within 8 seconds.

Errors of one question. The SDK throws them as `CloudException.Code`, next to the codes it has already (`signed-out`, `offline`, `slow-down`, `busy`, `no-store`, ...).

| Code | Meaning | Ask again? |
|---|---|---|
| `off`, `no-ai`, `needs-allow`, `not-declared`, `limit` | as above | no; look at the state |
| `expired` | no answer within 2 minutes, or nobody fetched it within 1 minute | the person may |
| `cancelled` | the app or the person stopped it | no |
| `failed` | the AI is there but gave no good answer, or not all `parts` | the person may |
| `unreadable` | the PC couldn't open the box, usually because its key is new | My Apps gets the state again and asks once more, by itself |
| `question-too-big`, `answer-too-big` | over the limit | no |
| `too-many` | this app already has 2 questions open on this phone, or this person 4 (or answers that no app fetched yet) | when one is done |
| `gone` | the server doesn't know the question (any more), usually after a restart | see "When something breaks" |
| `given` | the answer was handed out already | the person may |
| `old-store` | My Apps on this device or the PC is from before this | say "Update My Apps" |

## 2. Limits

| What | Now | Where |
|---|---|---|
| Question, as the JSON inside the box | 64 KB of UTF-8 | `AI.question` in `cloud/ai.js` |
| Answer, the same | 256 KB | `AI.answer` |
| From asking to the answer | 120 s | `AI.life` |
| The PC must take a question within | 8 s | `AI.take` |
| The PC must be heard of while it works, every | 30 s (it says so every 10 s) | `AI.silent` |
| An answer waits for the app | 60 s | `AI.keep` |
| Questions open: one person (with answers that wait to be fetched) / everybody | 4 / 200 | `AI.open`, `AI.all` |
| Boxes held: one person / all together | 1 MB / 8 MB. When all of it is full, answers that nobody fetched yet give way to somebody who has less in there; they end as `expired` | `AI.share`, `AI.room` |
| Boxes over 64 KB coming in at once: one person / all together; the rest waits up to 15 s, then 503 `busy` | 0.75 MB / 4 MB, of the 14 MB that all may use | `LIMITS.oneBoxes`, `LIMITS.boxes` in `cloud/app.js` |
| A box over 64 KB has to arrive within / a smaller one | 12 s / 60 s, then 503 `busy` | `LIMITS.send` |
| Who stops reading is cut off after | 30 s | `AI.stall` |
| New questions: one app of a person / one person | 20 / 40 a minute | `AI.app`, `AI.person` |
| Questions a day, for each app by itself | one number that the person sets, 200 to begin with; the answering PC keeps and counts it | My Apps for Windows |

| Parts of one answer | 1 to 8 names, each like `[a-z][a-z0-9_]{0,31}`, none twice | the SDK, both My Apps |

Apps never write these numbers down: the state brings `limits`. The rule for parts is fixed.

## 3. The server's routes

JSON over HTTPS, `Authorization: Bearer <key>`, as for all of `/v1`. A refusal is `{ "error": "for people who read logs", "code": "..." }`. Everything is
new, so an older server answers 404 without a code: that counts as `off`. Fields and events nobody knows are ignored.

**Who may what:** *asking* routes take the key of an app (never My Apps' own) on an **Android** device, and reach only questions this same person, device and
app asked. *Answering* routes take only My Apps' own key on a **Windows** device, and reach only questions sent to this PC. Anything else is 403
(`not-an-app`, `use-my-apps`, `store-only`, `not-a-pc`), and a question of somebody else looks like one that doesn't exist. Ids belong to a person: two people may use the same one, and neither notices. An id that another app or phone of the same person used is 409 `id-used`.

### The PC

**`POST /v1/ai/work`** says "I am ready" and is the line: the answer is an event stream that stays open. It ends = this PC is not ready.

    { "v": 1, "key": "<the PC's public key, see The lock>", "apps": { "com.arafeh.clipvault": "ready", "com.arafeh.crew": "needs-allow" } }

`apps` has every **Android** app of the store with a good signed declaration, as `ready`, `needs-allow` or `limit`. What isn't in it is `not-declared`. At most 100.
Beside them, `"ai": false` says that this PC's AI can't answer now: every app in `apps` then gets `no-ai`, and its own state counts again later. Left out means `true`. `no-ai` is not a value inside `apps`.

| Event | Data | What the PC does |
|---|---|---|
| `ready` | `{}` | nothing; the line is open |
| `answering` | `{ "pc": "<32 hex>" }` or `{ "pc": null }` | the PC the person picked, right after `ready` and whenever it changes. `null`: nobody picked yet |
| `question` | `{ "id", "app", "left", "box" }` (`left`: milliseconds until it expires) | take it at once |
| `cancelled` | `{ "id" }` | stop the AI, forget it |
| `wants` | `{ "app", "from" }` | the person pressed Allow in an app on a phone: ask here, when it is still `needs-allow`. `from`: that phone's device id, for its name in `/v1/account`. It can be missing, or a device the PC doesn't know yet: then ask without a name |
| `replaced` | `{}` | a newer line of this same PC took over: don't connect again from this one |
| `signed-out` | `{}` | as on `/v1/listen` |

A comment line comes every 25 seconds. Nothing for 70 seconds, or an end: connect again after 1, 2, 4 ... at most 60 seconds, from 1 again after a `ready`.

**`POST /v1/ai/apps`** `{ "apps": { ... }, "ai": false }` replaces both when something changed (Allow, the switch, the limit, a new release, Relay or its sign-in; `ai` left out is `true` here too) and **every 5 minutes in any case**: a line that
was not heard of for 11 minutes is closed. 409 `off`: there is no line, so connect again.

**`POST /v1/ai/answering`** `{ "pc": "<device id>" }`: the person picked the answering PC. It may be any Windows device of theirs, also one that is off now; 404 `no-such-pc` otherwise. Works without a line. Answers `{ "answering": "<id>" }`.

**`POST /v1/ai/questions/<id>/take`** `{}` within 8 seconds, then every 10 seconds while the AI works. Answers `{ "left": 95000 }`.
- **410** with the code it ended with (`cancelled`, `expired`, `off`, `given`): stop, nobody waits for it.
- **404 `gone`:** go on. The server restarted and forgot it, and the phone may send the same id again. Finish it, but not after the time in the last `left`, and keep the answer for 2 minutes. When the id comes again as a `question`, take it and send that answer.

**`POST /v1/ai/questions/<id>/answer`** `{ "box": "..." }`, or `{ "failed": "no-ai" | "needs-allow" | "not-declared" | "limit" | "failed" | "unreadable" | "answer-too-big" }`. The first one counts; a second is 409
`answered`, a late one 410 as above, and a 404 means: keep the answer, as above. `off` is sent here too, as `{ "failed": "off" }`, when Windows is about to sleep. When there is no room for it the server waits up to 25 seconds before it reads the box, so give this request a minute; go on with `take` meanwhile. 503 `busy`: try again after a second; that counts as a sign of life, like `take`.

Turning it off, closing My Apps and going to sleep: answer `off` for what is in hand, then close the line.

### The phone

**`GET /v1/ai`** the state.

    { "state": "ready", "pc": { "id": "<32 hex>", "key": "..." }, "limits": { "question": 65536, "answer": 262144, "seconds": 120 } }

`pc` is the answering PC, with every state but `off`; then it is `null`.
With My Apps' own key, on any device, the same route gives `{ "answering": "<id>" or null, "pcs": [ { "id", "key" } ] }`: the choice, and all PCs that have a line now. The PC's settings page uses it, also while "AI for apps" is off there; names come from `/v1/account`.

**`POST /v1/ai/questions`** `{ "id": "<32 hex, new and random, lower case>", "to": "<the PC's id>", "box": "..." }`. `to` must be the answering PC, and nothing is sent when the state isn't `ready`: 409 `off` or `no-ai`, 403 `needs-allow` or `not-declared`, 429 `limit`.
It answers when there is an answer, and after 25 seconds at the latest:

    { "state": "working" }                        still waiting: GET it
    { "state": "answered", "box": "..." }         handed out once, then the server forgets it
    { "state": "failed", "code": "off" }          a code from section 1

The server may refuse before it has read the box: the state, the open questions, how often and how much. A key that was signed out while the box was coming in is 401 `signed-out`, and the question is not passed on.

The same `id` again from the same app never makes a second question: it waits for the first one.

**`GET /v1/ai/questions/<id>`** waits the same way, 25 seconds at most. A second one takes the place of the first, which hears `working`. 404 `gone`, 410 `given`.

**`DELETE /v1/ai/questions/<id>`** cancels. Always `{}`, also when it is over or never arrived; one that arrives after it was cancelled is not asked. (Of ids the server doesn't know it takes 40 a minute.)

**`POST /v1/ai/allow`** `{}` the person pressed Allow in the app: the answering PC hears `wants`, if the state is `needs-allow`. Answers `{ "state": ... }`; 3 in 10 minutes.

**`GET /v1/listen?ai=1`** is the listening of today, and also gives `event: ai` with `{ "state": "ready" }` at the start, whenever it changes, and also when another PC answers now or its key is new, with the same state again: then the phone asks for the state, which has the `pc`. **Only a listener that asks with `ai=1` ever gets it.** (The apps that are out
now would ignore it: both SDKs and both My Apps compare the lines they know and skip the rest. It is still not sent to them.)

### Several PCs
**One PC answers: the one the person picked** as "Answering PC" in My Apps for Windows. When it is off the state is `off`; another PC never takes over, and My Apps on the phone never asks a second one.
- Nobody picked yet: a PC that is alone just answers. When a second PC gets ready while the first one's line is open, the server keeps the first as the choice, so that nothing changes by itself later, not after a restart either. Both hear `answering`, and the person can pick the other.
- The choice belongs to the account, so all PCs show the same one. Every PC with "AI for apps" on keeps its line open; the ones that don't answer get no questions and no `wants`, and hear about a new choice at once.
- A new choice counts for new questions. What a PC already has, it finishes.
- When the chosen PC is signed out of My Apps, there is no choice any more.
- It is stored in one new column, `account_users.answering_pc`, the only thing of AI in the database. It has to survive a restart and be the same on all PCs, so it can't be in memory or on a PC. A column and not a table, because the server's login has rights for each table by name, and a new one would need the database's admin.

### When something breaks

| What | What happens |
|---|---|
| The phone's connection drops | The question goes on. `GET` picks the answer up for 60 seconds. If it was already sent when the line broke, it is `given`: the server can't know that it got lost, and never gives it twice |
| The app closes | My Apps on the phone cancels |
| The line drops, question not taken | It is sent again when the PC is back within the 8 seconds. The PC skips an id it already has |
| The line drops, question taken | The PC goes on, says `take` every 10 seconds, and answers with its key as usual |
| The PC sleeps or dies with a question in hand | With notice: `off` at once. Without: `off` after 30 seconds of silence, and the line is dropped |
| The answer's reply gets lost | The PC sends it again; 409 `answered` means it had arrived |
| The server restarts | It forgets all questions. The PC's lines and the phone's waiting end, both connect again. The phone hears `gone` and may send **the same id and box** again. While it hears `off`, because the PC isn't back yet, it repeats that for up to 10 seconds. The PC remembers every id for 10 minutes and its answer for 2: it never asks the AI twice for one id, but goes on or sends the answer it has. An id whose answer it no longer has: `failed` |

## 4. The lock

Only the phone and the PC can read questions and answers. The names of the app and the ids, sizes and times stay visible to the server.

**Why these pieces.** My Apps for Windows is .NET Framework 4.8, and the SDK file must also compile there with the C# 5 compiler. It has no AES-GCM and no X25519. RSA-OAEP, AES-CBC and HMAC are in .NET Framework, .NET 8 and Android, without any library. The locking is in
My Apps for Android (minSdk 26), not in the apps, so ClipVault's minSdk 21 doesn't matter; the pieces are there on 21 too. It is about 80 lines on each side. **It doesn't make the first version much heavier, so there is no simpler version without it.**

**The PC's key:** RSA with 3072 bits, exponent 65537, made once with `RSACng`, kept in My Apps' folder locked with DPAPI for this Windows user. `key` is the modulus: 384 bytes, big-endian, standard base64 (all base64 here is the standard kind, with `=`, without line breaks).

**One question.** `k` is 32 new random bytes. `where` is this text in UTF-8, with `question` or `answer` as `<what>`:

    myapps-ai 1\n<what>\n<question id>\n<app>\n<PC's device id>\n

`<app>` is the name the server knows (a test build's `.debug` is taken off, as in `Accounts.storeName`). The PC gets its own device id from `/v1/account` (`thisOne`).

    encrypt key = HMAC-SHA256(k, "<what> encrypt")          mac key = HMAC-SHA256(k, "<what> mac")
    question box = base64( 01 | RSA-OAEP(k), 384 bytes | iv, 16 bytes | AES-256-CBC, PKCS7 | mac, 32 bytes )
    answer box   = base64( 01 | iv, 16 bytes | AES-256-CBC, PKCS7 | mac, 32 bytes )
    mac = HMAC-SHA256(mac key, where + everything in the box before the mac)

- OAEP uses SHA-256 **and MGF1 with SHA-256**, no label. On Android say it, because its default for MGF1 is SHA-1: `Cipher.getInstance("RSA/ECB/OAEPwithSHA-256andMGF1Padding")` with `OAEPParameterSpec("SHA-256", "MGF1", MGF1ParameterSpec.SHA256, PSource.PSpecified.DEFAULT)`. On Windows: `RSAEncryptionPadding.OaepSHA256` with `RSACng`; `RSACryptoServiceProvider` can't.
- Check the mac before decrypting anything, comparing all 32 bytes always. Everything that goes wrong is one error, `unreadable`. The phone treats an answer it can't open as `failed`.
- Inside the question: `{ "v": 1, "text": "...", "instructions": "...", "parts": ["formal", "casual"] }`. `instructions` is optional: what the app wants, apart from `text`, which may be somebody else's words. `parts` is optional too, see below.
- Inside the answer: `{ "v": 1, "text": "..." }`, or with parts `{ "v": 1, "parts": { "formal": "...", "casual": "..." } }`. Never both.
- `docs/ai-vectors.json` has a key, a question and an answer to test against, and `cloud/test/ai-box.js` does it in JavaScript. The boxes were opened with .NET Framework 4.8's classes (C# 5 compiler), and the RSA part with Java's. Not tried on an Android phone yet.

**Answers in parts.** An app can ask for several named answers in one question, which counts as one. The server knows nothing of it.
- `parts` has 1 to 8 names, each like `[a-z][a-z0-9_]{0,31}`, none twice. What each name means the app says in `instructions`. Without `parts` everything is as before; an empty list is wrong, not "none".
- The names are all an app can choose: **it never sends a schema.** My Apps for Windows makes it, always in this form, for Relay's `schema`, and reads the reply from `json`:

      { "type": "object", "properties": { "formal": { "type": "string" }, "casual": { "type": "string" } }, "required": ["formal", "casual"], "additionalProperties": false }

- The answer has exactly the names that were asked for. One that is missing, isn't text or is only white space: the whole question is `failed`. Anything else in the reply is left out. All parts together, as JSON, keep to the limit of an answer.
- Wrong names: the SDK throws before it asks. Both My Apps check again and answer `not-understood`; in a box from a phone the PC answers `failed`. The phone also takes an answer whose names aren't the ones it asked for as `failed`.

**Noticing a swapped key.** The server hands out the PC's key, so a server that somebody took over could hand out its own and read along. So:
1. The phone remembers `id` and `key` of the PCs it uses, for each account. The very first PC that this phone ever uses, for any account, it accepts without a question. Once it has known one, an account without a list asks about its first PC too, as in 2.
   The account is Google's `sub`, which My Apps reads on the phone from its own idToken when the person signs in, never the email or anything else the server says. The list stays after signing out, so a server can't start a new one by changing the email or by signing everybody out.
   Somebody who signed in before My Apps kept the `sub` has one list without a name, and is asked once more after the next sign-in.
2. A PC with another id, or the same id with another key, is not used until the person accepts it once: `needs-allow` with `where: "phone"`. My Apps on the phone then says "Answer from a new PC?" with its code. So picking another answering PC asks once on each phone. PCs that were accepted stay accepted.
3. Both My Apps show the code of the PC's key on their AI page: six groups of four digits. Same digits = nobody in between. Comparing is optional.

       h = SHA-256("myapps ai pc key 1\n" + the 384 bytes);  group n (0 to 5) = (h[2n] * 256 + h[2n+1]) mod 10000, four digits

**It protects** the text of questions and answers against anyone who reads the server's memory, its logs or the connection, against a changed or swapped question or answer, and against a later swap of the PC's key.

**It does not protect against**
- a server already taken over the *first* time this phone meets a PC (also after My Apps' data was deleted), unless the person compares the codes;
- a taken-over server that asks questions itself in the name of an allowed app: the PC knows the app only from the server. That costs AI use, up to the day's limit; it reveals nothing of the person's, since the AI gets only the text sent and can't open anything;
- a taken-over server that holds back, repeats or refuses questions (a repeated id is not asked again while the PC remembers it);
- somebody with the PC's own key, so with this Windows login: they could also read old boxes if they had recorded them;
- the AI's maker: Relay sends the text to the model the person chose.

## 5. On the phone: SDK and My Apps for Android

Through `CloudProvider`, as today; new values for `method` in `call`. A My Apps from before this throws `IllegalArgumentException` for them: the SDK says `old-store`. `mayAsk` lets `GET /v1/listen?ai=1` through, and **no** other
`/v1/ai` address: apps never talk to those themselves.

| `method` | In | Out, in the Bundle |
|---|---|---|
| `ai-state` | | `state`, `where`, `question` and `answer` (the limits, in bytes), `offline` (true: the state is `off` because this phone can't reach the server, so nobody knows about the PC; say "No connection") |
| `ai-ask` | `arg`: the id (32 hex). `body`: a pipe with `{ "v": 1, "text", "instructions", "parts" }`, the last two optional | at once: `body`, a pipe with one JSON object when it is done: `{ "answer": "..." }`, with `parts` `{ "parts": { "<name>": "..." } }`, or `{ "error": "<code>", "message": "..." }` |
| `ai-cancel` | `arg`: the id | |
| `ai-allow` | | the same as `ai-state`. With `where: "phone"` the SDK starts the intent `com.arafeh.myapps.AI_ALLOW` |

- When the app closes the answer's pipe or dies, My Apps cancels the question.
- A question without internet ends with `offline`, not `off`.
- My Apps reads the question within 10 seconds, or it ends with `expired`.
- `state` is `signed-out` when the app has no key: signing in comes first.
- My Apps does the waiting, the trusted PC, the one retry after `unreadable` (with the state asked again and a new id), and the same id again after `gone`.

## 6. On the PC: SDK and My Apps for Windows

The pipe of `Broker.cs`: one line of JSON each way, for each connection. My Apps looks up which program asks and compares it with the signed release, as for `key`. Neither the server nor an account is needed.

    { "v": 1, "want": "ai-state", "app": "com.arafeh.clipvault" }
    { "state": "ready", "limits": { "question": 65536, "answer": 262144, "seconds": 120 } }

    { "v": 1, "want": "ai-allow", "app": "..." }                    My Apps asks the person, and answers with the state afterwards
    { "state": "ready" }

    { "v": 1, "want": "ai-ask", "app": "...", "text": "...", "instructions": "..." }
    { "answer": "..." }

    { "v": 1, "want": "ai-ask", "app": "...", "text": "...", "instructions": "...", "parts": ["formal", "casual"] }
    { "parts": { "formal": "...", "casual": "..." } }

    in both cases, as today,     { "error": "needs-allow", "message": "Allow it in My Apps first." }

- **Cancel** is hanging up, as for `key`.
- **`ai-state` comes first**, before the first `ai-ask` of a program. My Apps of today answers `not-understood`, which the SDK turns into `old-store`. It also reads only 4000 bytes: a long question sent to it blind would leave both sides waiting for each other.
- For `ai-ask` My Apps reads up to 400,000 bytes, in blocks, within 5 seconds; `question-too-big` when `text`, `instructions` and `parts` as JSON are over the limit. Everything else stays at 4000.
- The pipe has 8 places. At most 4 `ai-ask` wait at once, the next hears `too-many`: signing in must always find a place.
- A Windows app never opens the Allow window by asking, only with `ai-allow`.
- While "AI for apps" is on, My Apps stays running also without a window. With "Start with Windows" off it closes after a minute today, and phones would see `off`.

## 7. Permission

**`store/store.json`:** `"ai": ["ask"]`, beside `name`. `ask` is the only word so far; publishing refuses others. The person still has to allow each app once.

**Why not in the signed text of today.** `Trust.cs` counts its lines: one line more, or a `myapps-release 4`, and every My Apps that is installed drops that release from the store, its own update included. So the text of a release never changes, and the
declaration is a **second signed text**, the same for Windows and Android, signed by `tools/publish.py` with the store's key as today (`Sign.java`, SHA256withRSA):

    myapps-may 1\npackage=com.arafeh.clipvault\nplatform=android\nversionCode=1004000\nsha256=<of the released file>\nai=ask\n

Six lines, in this order, each ended by `\n`. `ai` has the words sorted, with commas. Without `ai` in store.json there is no such text.

**On its way:** `manifest.json` and `/api/apps` get `"may"` and `"maySignature"` in the release. Installed My Apps ignore fields they don't know (checked: `DataContractJsonSerializer`, `Model.kt`, `server/web`). The store's server only keeps and passes them on, in two new columns of `playstore_releases`, `may_text TEXT NULL` and
`may_signature VARCHAR(1024) NULL`, added the way `signed_text` was. That is the one change of a table, in the store and not in accounts: the text belongs to one release and must appear together with it. `server/publish.js` checks that package, platform, versionCode and sha256 match. **The store's server is updated before the first app is published with `ai`**: an older `publish.js` would drop it silently. The new one ends with `declared: ai=ask`.

**Who checks: the PC.** My Apps for Windows takes both lists, and for each app the newest release:
1. `may` and `maySignature` are there, and the signature is good for `release.pem`;
2. exactly the six lines, first `myapps-may 1`, and package, platform, versionCode and sha256 are those of this release;
3. `ai` has `ask`. Words it doesn't know are ignored.

Anything else, also a later `myapps-may 2`: the app is `not-declared`. **It never hides the app or its update**, unlike a bad release signature. Checked when the list is loaded, and looked up before every question.
Android apps are taken from the Android list and Windows apps from the Windows list: declaring counts for each platform, and the Allow is kept for package and platform. The PC can't see which version a phone has, so the newest release counts.

**Test versions** are not the store's copy: a Windows app is `unknown-app`, as for signing in. A developer switch in My Apps for Windows, off by default, lets a program that the person picks count as an app. Phones: only a debug My Apps takes a `.debug` app, as today, and the app's release must still declare `ai`, or be picked under the same switch.

## 8. Files (step 7, not built)

Up to 20 MB for a question, all files together, at most 10. They pass through the server's memory and are never stored. The PC pulls, so it sets the speed.

- `POST /v1/ai/questions` gets `"files": [ <size>, ... ]`, the bytes before locking. Names and types are inside the box: `"files": [ { "name", "type", "size" } ]`. The PC's `question` event has `files` too. The PC takes the question first, and asks the AI when it has all pieces.
- A piece is 256 KB of the file, the last one shorter. Locked: `iv | AES-256-CBC | mac`, keys `HMAC(k, "file encrypt")` and `HMAC(k, "file mac")`, and `where` with `<what>` = `file <file> <piece> <pieces of this file>`, all from 0 except the count. So no piece can be swapped, left out or cut.
- **Phone: `PUT /v1/ai/questions/<id>/files/<file>/<piece>`**, `application/octet-stream`, in order. `{ "next": [<file>, <piece>] }`. A piece the server already had is fine. Another one than the next: 409 `wrong-piece` with `next`.
- **PC: `GET /v1/ai/questions/<id>/files/<file>/<piece>`** waits up to 25 seconds, then 204: ask again. Asking for a piece says that all before it arrived whole; only then does the server forget them. So it can ask for the last one again.
- **Slow receiver:** the server holds 4 pieces of a question and 16 MB in all. When that is full it doesn't read the next `PUT` until there is room, at most 15 seconds, then 503 `busy`: the phone tries the same piece again.
- **Resuming:** `GET /v1/ai/questions/<id>/files` gives the phone `next`. After a restart of the server everything is `gone`: the same id starts again, and the PC asks for the first piece it misses.
- **Time:** with files a question may take 10 minutes, and ends as `expired` when no piece moved for 60 seconds. The PC's `take` every 10 seconds goes on.
- **On the PC** the pieces go to a folder of My Apps, checked piece by piece, and are deleted when the answer was delivered, at the latest after 24 hours. The AI gets the files' content from Relay, never a way to open files itself.
- **Pipe:** `"files": ["C:\\...\\a.png"]` in `ai-ask`; My Apps copies them. **Phone's provider:** `file0`, `file1`, ... as `ParcelFileDescriptor`, so nothing is copied into memory.
- Before raising 20 MB: measure `ocivm0`'s speed and the pod's memory, as `cloud/test/load.js` does for sync.
