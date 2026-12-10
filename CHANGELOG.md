# Changelog

## 0.2.0

- Attachments: `UserFeedback`, `SupportRequest` and `CaptureOptions` have
  `Attachments` (`FileAttachment`: bytes, text or a file from disk), uploaded once the
  item is sent. New `UploadAttachmentAsync(target, itemId, file)` to attach a file to
  an item already sent. Needs a key with the `attachments` capability.
- `SendFeedbackAsync` and `RequestSupportAsync` now return `Task<SentItem>` (`Id`,
  `Attachments`, `FailedAttachments`). It converts to the id `string`, so
  `string id = await …` keeps working; code typed as `Task<string>` needs updating.
- `TransportRequest` has `RawBody` and `ContentType` for uploads; custom transports
  must send them.
- New `UploadTimeout` option (default 2 minutes).

## 0.1.0

First release.

- `FeedbackClient` with `SendFeedbackAsync`, `RequestSupportAsync`, `CaptureExceptionAsync`,
  `CaptureMessageAsync`, `AddBreadcrumb`, `Track`, `FlushAsync` and `GetKeyInfoAsync`
- Unity 2021.3+ on every platform, WebGL included (`UnityWebRequest`); no dependencies
- Automatic reporting of uncaught exceptions, with log breadcrumbs and throttling
- `XpoFeedback.Initialize` and the no-code *Feedback Setup* component
- *Feedback Button* sample: a drop-in feedback form
- The core also runs in plain .NET through `HttpClient`
