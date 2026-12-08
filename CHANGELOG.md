# Changelog

## 0.1.0

First release.

- `FeedbackClient` with `SendFeedbackAsync`, `RequestSupportAsync`, `CaptureExceptionAsync`,
  `CaptureMessageAsync`, `AddBreadcrumb`, `Track`, `FlushAsync` and `GetKeyInfoAsync`
- Unity 2021.3+ on every platform, WebGL included (`UnityWebRequest`); no dependencies
- Automatic reporting of uncaught exceptions, with log breadcrumbs and throttling
- `XpoFeedback.Initialize` and the no-code *Feedback Setup* component
- *Feedback Button* sample: a drop-in feedback form
- The core also runs in plain .NET through `HttpClient`
