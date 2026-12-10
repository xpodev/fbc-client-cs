# com.xpo.feedback: C# client for the Xpo Feedback Center

Send **player feedback**, **support requests**, **crash/error reports** and **usage
analytics** from Unity games and .NET software to the Xpo Feedback Center.

- Unity 2021.3 LTS or newer, on every platform: Windows, macOS, Linux, Android, iOS,
  WebGL and consoles. Requests use `UnityWebRequest`.
- No dependencies: no Newtonsoft, no UI packages
- A drop-in **Feedback button** sample, or use your own UI
- Uncaught exceptions are reported automatically, with recent log lines as breadcrumbs
- Reporting never throws, so it can't break your game
- The same core also runs in plain .NET (tools, servers) through `HttpClient`

> Other languages: [Python](https://github.com/xpodev/fbc-client-py) ·
> [TypeScript](https://github.com/xpodev/fbc-client-ts)

## Contents

- [Installation](#installation)
- [Quick start](#quick-start)
- [A feedback button](#a-feedback-button)
- [Keys](#keys)
- [Configuration](#configuration)
- [Feedback and support requests](#feedback-and-support-requests)
- [Errors and crashes](#errors-and-crashes)
- [Attachments](#attachments)
- [Analytics](#analytics)
- [Threads, async and platforms](#threads-async-and-platforms)
- [Error handling](#error-handling)
- [Privacy](#privacy)
- [Limits](#limits)
- [API reference](#api-reference)
- [Outside Unity](#outside-unity)
- [Development](#development)
- [Versioning](#versioning)

## Installation

In Unity open **Window › Package Manager › + › Add package from git URL…** and enter:

```
https://github.com/xpodev/fbc-client-cs.git#v0.2.0
```

Or add it to `Packages/manifest.json`:

```json
{
  "dependencies": {
    "com.xpo.feedback": "https://github.com/xpodev/fbc-client-cs.git#v0.2.0"
  }
}
```

Unity needs `git` on the machine. Always pin a release tag (see
[CHANGELOG.md](CHANGELOG.md) for the latest), so every machine and build server gets the
same code. To try unreleased changes, use `#main` instead, and update with **Update** in
the Package Manager.

## Quick start

**Without code:** add an empty GameObject to your first scene, add the **Xpo › Feedback
Setup** component, and fill in the key and the Feedback Center URL. It creates the
shared client in `Awake` and keeps it for the whole game.

**With code:**

```csharp
using UnityEngine;
using Xpo.Feedback;

public class Bootstrap : MonoBehaviour
{
    void Awake()
    {
        XpoFeedback.Initialize(new FeedbackClientOptions
        {
            Key = "<public software key from the Feedback Center dashboard>",
            BaseUrl = "https://feedback.xpo.example",
        });
    }
}
```

Then, anywhere:

```csharp
await XpoFeedback.Client.SendFeedbackAsync("The boss in level 3 is too hard", rating: 3, category: "idea");
XpoFeedback.Client.Track("level_completed", new Dictionary<string, object> { ["level"] = 3, ["seconds"] = 184 });
```

Uncaught exceptions in builds are now reported automatically, and `Release` defaults to
**Player Settings › Version** (`Application.version`).

## A feedback button

### The ready-made one

In the Package Manager, select **Xpo Feedback › Samples › Feedback Button › Import**.
Then add the **Xpo › Feedback Button** component to any GameObject (for example the one
with *Feedback Setup*).

Players get a **Feedback** button in a screen corner (and the **F8** key) that opens a
form with a category (Bug / Idea / Other), a message and an optional 1–5 rating. While
it's open the game is paused (`Time.timeScale = 0`) and the cursor is unlocked; both are
restored afterwards. Everything is configurable in the Inspector: labels, categories,
corner, hotkey, rating, pausing and UI scale. Set **Show Button** off to open it only
from your own pause menu:

```csharp
public FeedbackButton feedbackButton;   // assign in the Inspector
public void OnFeedbackMenuItem() => feedbackButton.Open();
```

Add game state to every submission:

```csharp
feedbackButton.BeforeSend += feedback =>
    feedback.Metadata["level"] = LevelManager.Current.Name;
```

The form is drawn with Unity's immediate-mode GUI, so it works in any project, but it
looks plain. For a form in your game's style, build your own:

### Your own UI

Any button works. Call the client from its click handler. With uGUI and TextMeshPro:

```csharp
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Xpo.Feedback;

public class FeedbackForm : MonoBehaviour
{
    public TMP_InputField message;
    public Slider rating;          // 0 = no rating, 1–5
    public Button sendButton;
    public TMP_Text status;

    public async void Send()        // hook up to the Send button's OnClick
    {
        sendButton.interactable = false;
        status.text = "Sending…";
        try
        {
            await XpoFeedback.Client.SendFeedbackAsync(new UserFeedback(message.text)
            {
                Rating = rating.value > 0 ? (int)rating.value : (int?)null,
                Category = "in-game",
                Metadata = new Dictionary<string, object> { ["level"] = SceneManager.GetActiveScene().name },
            });
            status.text = "Thanks for your feedback!";
            message.text = "";
        }
        catch (FeedbackException e) when (e.IsNetworkError)
        {
            status.text = "You seem to be offline. Please try again later.";
        }
        catch (FeedbackException)
        {
            status.text = "Couldn't send your feedback. Please try again later.";
        }
        finally
        {
            sendButton.interactable = true;
        }
    }
}
```

`async void` is right for Unity event handlers. Catch everything you care about inside
it, as above.

## Keys

Create a key for your game in the Feedback Center dashboard (**Software › your game ›
Create key**). Games run on players' machines, where anyone can extract strings from
the build, so use a **public** key. Public keys are rate limited per player IP
(60 requests/min by default), and their submissions are marked *Public*
(unverified). Never ship a protected key in a game.

A key has fixed **capabilities** (`feedback`, `support`, `errors`, `analytics`).
Hide UI for what it can't do:

```csharp
var info = await XpoFeedback.Client.GetKeyInfoAsync();
supportButton.SetActive(info.Can("support"));
```

## Configuration

| `FeedbackClientOptions` | Default | |
|---|---|---|
| `Key` | (required) | Software key |
| `BaseUrl` | (required) | e.g. `https://feedback.xpo.example` |
| `Release` | `Application.version` | Sent with errors and as `context.app_version` |
| `Environment` | `editor` / `development` / `production` | From the editor and *Development Build* flag |
| `Context` | | Extra context sent with every report |
| `Timeout` | 10 s | Per HTTP attempt |
| `UploadTimeout` | 2 min | Per attachment upload attempt |
| `Retries` | 2 | Extra attempts on network errors, HTTP 429 and 5xx (0.5 s, 1 s, … up to 4 s) |
| `MaxBreadcrumbs` | 50 | Kept for the next error report |
| `BatchSize` / `FlushInterval` | 20 / 10 s | Analytics are sent when either is reached |
| `AnonymousId` | stored in PlayerPrefs | Stable per install, for counting unique players |
| `CaptureUnhandledExceptions` | `true` | Report exceptions that reach Unity's log |
| `CaptureLogErrors` | `false` | Also report `Debug.LogError` and failed assertions |
| `LogBreadcrumbs` | `true` | Keep recent log messages as breadcrumbs |
| `CaptureInEditor` | `false` | Automatic capture in the editor (explicit calls always work) |
| `MaxAutomaticReportsPerMinute` | 10 | Caps automatic reports; the same error is sent at most once a minute |
| `Transport` | `UnityWebRequestTransport` | Replace for tests or proxies |

**Context sent automatically:** `platform` (e.g. `WindowsPlayer`, `Android`), `os`,
`device_model`, `device_type`, `graphics`, `memory_mb`, `screen`, `locale`,
`unity_version`, `app_id`, `app_version`, `sdk`, and `scene` (the active scene when
each report is sent). Add your own with `Context`, `SetContext("key", value)`, or the
`Context` of a single call.

**The player.** `SetUser(new EndUser(id: "steam:7656…", name: "Dana"))` attaches a
player to everything sent afterwards; `SetUser(null)` clears it. With a public key this
is shown as self-reported.

## Feedback and support requests

```csharp
// Simple
string id = await client.SendFeedbackAsync("Love the new map!", rating: 5);

// Everything
await client.SendFeedbackAsync(new UserFeedback("Crafting menu is confusing")
{
    Category = "ux",
    Rating = 2,
    User = new EndUser(email: "dana@example.com"),
    Metadata = new Dictionary<string, object> { ["inventory_items"] = 132 },
});

// Support requests need a way to reach the player
await client.RequestSupportAsync(new SupportRequest("Purchase not received", "I bought 500 gems but…")
{
    User = new EndUser(email: emailField.text, name: nameField.text),
    Category = "purchases",
});
```

Both return the new ticket's id and throw `FeedbackException` on failure (see
[Error handling](#error-handling)). They appear in the dashboard's **Feedback** and
**Support** inboxes. To send a screenshot, log or save file with them, see
[Attachments](#attachments).

## Errors and crashes

**Automatic.** With `CaptureUnhandledExceptions` (the default) every exception that
reaches Unity's log is reported: uncaught exceptions in `Update`, coroutines,
`async void` methods and event handlers, as well as `Debug.LogException`. Reports
include the stack trace, the scene, the device and the last log lines as breadcrumbs.
The same error is sent at most once a minute, and at most 10 automatic reports a minute
in total, so an exception thrown every frame doesn't exhaust the key's rate limit.
Automatic capture is off in the editor unless `CaptureInEditor` is set.

Native crashes (the engine itself crashing) never reach C#, so they can't be reported.

**Manual.**

```csharp
try
{
    SaveSystem.Load(slot);
}
catch (Exception e)
{
    _ = XpoFeedback.Client.CaptureExceptionAsync(e, new CaptureOptions
    {
        Metadata = new Dictionary<string, object> { ["slot"] = slot },
    });
    ShowLoadError();
}

XpoFeedback.Client.CaptureMessageAsync("Shader fallback used", ErrorLevel.Warning);
XpoFeedback.Client.AddBreadcrumb("Bought item sword_02", category: "shop");
```

Don't also `Debug.LogException` an exception you capture yourself, or it's reported
twice. Inner exceptions' stack traces are included; their messages go to
`metadata.inner_exceptions`, so variable text doesn't split one problem into many
issues. Pass `Fingerprint` to group reports your own way.

## Attachments

Feedback, support requests and error reports can carry files: a screenshot, the player
log, a save file, a replay. **The key needs the `attachments` capability**, which is
off unless someone turns it on when creating the key in the dashboard. Without it every
upload fails with 403.

Set `Attachments` and the client uploads each file after the item is sent:

```csharp
// A screenshot of the moment the player opened the form. Capture it before showing the
// form, at the end of a frame.
private byte[] _screenshot;

private IEnumerator CaptureThenOpenForm()
{
    yield return new WaitForEndOfFrame();
    var texture = ScreenCapture.CaptureScreenshotAsTexture();
    _screenshot = texture.EncodeToPNG();
    Destroy(texture);
    form.SetActive(true);
}

public async void Send()
{
    var sent = await XpoFeedback.Client.SendFeedbackAsync(new UserFeedback(message.text)
    {
        Attachments = new[]
        {
            new FileAttachment("screenshot.png", _screenshot),
            FileAttachment.FromFile(Path.Combine(Application.persistentDataPath, "save1.dat")),
        },
    });
    if (sent.FailedAttachments.Count > 0)
        status.text = "Sent, but the screenshot couldn't be attached.";
}
```

A `FileAttachment` is a file name, its bytes and an optional content type (guessed from
the file name: `.png`, `.jpg`, `.txt`, `.log`, `.json`, `.zip` and others). Use
`FileAttachment.FromText("notes.txt", text)` for text (sent as UTF-8) and
`FileAttachment.FromFile(path)` to read a file from disk (not on WebGL, which has no
file system access).

The item is sent first. If it fails, the call throws (or, for errors, returns `null`)
and no files are sent. Once it is stored, the files are uploaded one at a time. A file
that fails doesn't throw, because the item itself was sent. `SendFeedbackAsync` and
`RequestSupportAsync` return a `SentItem`: its `Id` is the ticket id (it also converts
to a `string`, so `string id = await client.SendFeedbackAsync(…)` still works),
`Attachments` lists the files stored and `FailedAttachments` the ones that weren't, each
with its `FeedbackException`. `CaptureOptions.Attachments` works the same for errors;
a file that fails is only logged:

```csharp
_ = XpoFeedback.Client.CaptureExceptionAsync(e, new CaptureOptions
{
    Attachments = new[] { FileAttachment.FromFile(Application.consoleLogPath) },
});
```

To attach a file later, send the item without attachments and upload to the id it
returned:

```csharp
string id = await client.SendFeedbackAsync("Crashed after the boss fight");
Attachment stored = await client.UploadAttachmentAsync(AttachmentTarget.Feedback, id, new FileAttachment("run-42.replay", replayBytes));
```

`UploadAttachmentAsync` takes `AttachmentTarget.Feedback`, `Support` or `Errors` (with
the event id `CaptureExceptionAsync` returned) and throws `FeedbackException`. Only the
key that sent an item can attach files to it.

The server limits each file to 25 MB, each item to 5 files, and uploads to the first
day after the item was sent (default settings; see [Limits](#limits)). Each upload
attempt may take `UploadTimeout` (2 minutes by default). A custom `Transport` must send
`TransportRequest.RawBody` with its `ContentType` for uploads to work.

## Analytics

```csharp
client.Track("level_started", new Dictionary<string, object> { ["level"] = 4, ["difficulty"] = "hard" });
```

`Track` queues the event and returns immediately. Events are sent in batches, when
`BatchSize` are waiting or after `FlushInterval`, and also when the app goes to the
background (mobile) or quits. If the player is offline they stay queued (up to 10,000)
and are retried later; a batch the server rejects outright (for example, the key lacks
`analytics`) is dropped. `await client.FlushAsync()` sends everything now. Events are
kept in memory only, so events queued when the game is killed are lost.

## Threads, async and platforms

- **Create the client on the main thread** (for example in `Awake`). After that, every
  method can be called from any thread: web requests are always started on the main
  thread, and retries are timed by the frame loop. That's why it works on WebGL, and
  why it ignores `Time.timeScale`.
- Awaited calls made on the main thread continue on the main thread (Unity's
  synchronization context), so it's safe to touch UI after `await`.
- **WebGL:** the browser sends an `Origin` header. If the key has *allowed origins*,
  add the origin your game is hosted on. CORS is already open on the ingestion API.
- **Enter Play Mode Options** with domain reload disabled is supported: the shared
  client is reset at the start of each play session.

## Error handling

| Method | On failure |
|---|---|
| `SendFeedbackAsync`, `RequestSupportAsync`, `UploadAttachmentAsync`, `GetKeyInfoAsync` | Throw `FeedbackException` (invalid arguments throw `ArgumentException` before sending; a failed attachment of `SendFeedbackAsync` or `RequestSupportAsync` is listed in `FailedAttachments` instead) |
| `CaptureExceptionAsync`, `CaptureMessageAsync` | Return `null` and log a warning (a failed attachment is only logged) |
| `Track`, `FlushAsync`, `AddBreadcrumb` | Never throw |

`FeedbackException.Status` is the HTTP status, or `null` (`IsNetworkError`) when the
server couldn't be reached:

| Status | Meaning |
|---|---|
| `null` | Offline, timeout, DNS failure (already retried) |
| 401 | Missing, invalid or revoked key |
| 403 | The key lacks the capability, the WebGL origin isn't allowed, or an attachment came more than a day after its item |
| 404 | Attaching to an item that doesn't exist or was sent with another key |
| 409 | The item already has the most attachments allowed |
| 413 | Request, or attached file, too large |
| 422 | Invalid input; the message names the field |
| 429 | Rate limited (already retried) |
| 5xx | Server problem (already retried) |

## Privacy

The SDK sends what you pass it plus the device context listed under
[Configuration](#configuration). It stores one random id in PlayerPrefs
(`xpo-feedback-anonymous-id`) and nothing else. If your game needs consent for
analytics, call `Track` only after the player agrees, and set
`CaptureUnhandledExceptions = false` until then if crash reports need consent too.

## Limits

Enforced by the server (HTTP 422 when exceeded).

| Field | Limit |
|---|---|
| Feedback message | 10,000 characters |
| Support subject / message | 255 / 20,000 characters |
| Category | 64 characters |
| Rating | 1–5 |
| Error message / stack trace | 10,000 / 200,000 characters (the SDK truncates) |
| Breadcrumbs per report | 200 (the SDK keeps 50 by default) |
| Events per batch / event name | 100 / 128 characters |
| Attachment size | 25 MB per file (default server setting) |
| Attachments per item | 5 (default server setting) |
| Attaching after sending | Within a day (default server setting) |
| Attachment uploads | 30 per minute per key, and per player's address for public keys (default server setting) |

**Hebrew and other right-to-left text** is sent and stored correctly, and the dashboard
shows it properly. Inside the game, Unity's built-in text (IMGUI, the sample button,
legacy `Text`) doesn't lay out right-to-left text, so Hebrew typed into the sample form
appears reversed while typing. If your players write in Hebrew or Arabic, build the
form with TextMeshPro and an RTL text component.

## API reference

**`XpoFeedback`** (static): `Initialize(options)`, `Initialize(key, baseUrl)`,
`Client`, `IsInitialized`, `Initialized` (event), `Shutdown()`.

**`FeedbackClient`**

| Member | |
|---|---|
| `SendFeedbackAsync(string message, int? rating, string category)` / `SendFeedbackAsync(UserFeedback)` | `Task<SentItem>` ticket id and attachments |
| `RequestSupportAsync(string subject, string message, EndUser user)` / `RequestSupportAsync(SupportRequest)` | `Task<SentItem>` ticket id and attachments |
| `UploadAttachmentAsync(AttachmentTarget, string itemId, FileAttachment)` | `Task<Attachment>` (`Id`, `FileName`, `ContentType`, `Size`, `Sha256`) |
| `GetKeyInfoAsync()` | `Task<KeyInfo>` (`Application`, `Kind`, `Capabilities`, `Can(…)`) |
| `CaptureExceptionAsync(Exception, CaptureOptions)` | `Task<string>` event id or null |
| `CaptureMessageAsync(string, ErrorLevel, CaptureOptions)` | `Task<string>` event id or null |
| `AddBreadcrumb(message, category, level, data)` | |
| `Track(name, properties, userId)` | Queued |
| `FlushAsync()` / `CloseAsync()` / `Dispose()` | |
| `SetUser(EndUser)` / `SetContext(key, value)` / `SetContext(dictionary)` | |
| `AnonymousId`, `SessionId`, `BaseUrl`, `QueuedEvents` | |

**Components:** `FeedbackSetup` (no-code initialization) and, from the sample,
`FeedbackButton` (`Open()`, `Close()`, `Toggle()`, `IsOpen`, `BeforeSend`).

## Outside Unity

The `Runtime` folder (except `Runtime/Unity`) is plain C# (.NET Standard 2.0). Outside
Unity it uses `HttpClient` and a background timer, so it also works in .NET tools,
launchers and game servers. Include the `.cs` files in your project; with a protected
key on a server you control, reports are marked *Verified*.

## Development

```bash
cd "Tests~"
dotnet test Xpo.Feedback.Tests                        # unit tests (plain .NET 8)
dotnet build UnityCompileCheck                        # compile against Unity 2021.3 assemblies
python3 meta_files.py                                 # add .meta files for new files
FBC_TEST_URL=http://localhost:8000 FBC_TEST_KEY=<key> dotnet test Xpo.Feedback.Tests   # against a real server
```

Unity requires a `.meta` file next to every file and folder of a package installed
from git; CI fails when one is missing (`meta_files.py --check`). Folders ending in
`~` (`Tests~`, `Samples~`) aren't imported by Unity.

The live tests need a Feedback Center to talk to. Run one from the (private)
[feedback-center](https://github.com/xpodev/feedback-center) repository and create a
public key with every capability for `FBC_TEST_KEY`.

## Versioning

Releases are tagged `vX.Y.Z`; see [CHANGELOG.md](CHANGELOG.md). Always pin a tag when
installing. The client talks to the Feedback Center's `/v1` API, which only changes in
backward-compatible ways, so older clients keep working against newer servers.

To release: bump `version` in `package.json` and `FeedbackClient.Version`, add a
CHANGELOG entry, and tag the commit `vX.Y.Z`.
