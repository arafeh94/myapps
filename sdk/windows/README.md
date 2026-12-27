# My Apps SDK for Windows

One file: `MyAppsCloud.cs`. Add it to the app. It needs .NET Framework 4.8 and the references `System.Security` and
`System.Web.Extensions`, and it builds with the C# 5 compiler that comes with Windows.

```csharp
var cloud = new Cloud(new CloudOptions { Package = "com.arafeh.clipvault", Folder = myFolder, Log = Log });
cloud.Changed += changes => { foreach (var c in changes) if (c.Deleted) Remove(c.Id); else Put(c.Id, c.Text, c.ChangedAt); };
cloud.SendEverything += () => cloud.Save(everything.Select(x => new CloudChange { Id = x.Id, Text = x.Json, ChangedAt = x.ChangedAt }));
cloud.SignedOut += () => ShowSignedOut();
cloud.Start();

await cloud.SignIn();          // opens the browser at Google
cloud.Save("pin-42", json);    // returns at once, also offline
cloud.Delete("pin-42");
```

- Events come on a background thread.
- `Changed`: when it returns, the changes count as received. If it throws, they come again. Don't call `Save` for them.
- `SendEverything`: after signing in, the app sends all it has, each with the time it really changed. The newer one wins.
- An item is text up to 512 KB. Its id is 1 to 100 letters, digits or `_ . : -`. **Ids are not encrypted**: use random ones.
- The app must be in `cloud/apps.json`.
- Test: `python sdk/windows/test/run.py` (needs Node and `mysqld`; run `npm install` in `cloud` once).
