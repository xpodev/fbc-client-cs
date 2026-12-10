using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

[assembly: InternalsVisibleTo("Xpo.Feedback.Tests")]

namespace Xpo.Feedback
{
    /// <summary>
    /// Client for the Xpo Feedback Center: feedback, support requests, error reports and analytics.
    /// </summary>
    /// <remarks>
    /// User-facing calls (<see cref="SendFeedbackAsync(UserFeedback)"/>, <see cref="RequestSupportAsync(SupportRequest)"/>,
    /// <see cref="UploadAttachmentAsync"/>, <see cref="GetKeyInfoAsync"/>) throw <see cref="FeedbackException"/> so your UI can react.
    /// Telemetry (<see cref="CaptureExceptionAsync"/>, <see cref="CaptureMessageAsync"/>, <see cref="Track"/>)
    /// never throws: reporting must never break your game.
    /// </remarks>
    public sealed partial class FeedbackClient : IDisposable
    {
        public const string Version = "0.2.0";
        internal const string Sdk = "xpo-feedback-csharp/" + Version;

        /// <summary>Prefix of the SDK's own log messages (they are never reported back).</summary>
        internal const string LogPrefix = "[Xpo Feedback]";

        private const int MaxQueuedEvents = 10_000;
        private const int MaxBatch = 100;

        private readonly FeedbackClientOptions _options;
        private readonly string _key;
        private readonly IFeedbackTransport _transport;
        private readonly int _batchSize;
        private readonly string _release;
        private readonly string _environment;

        private readonly object _lock = new object();
        private readonly Dictionary<string, object> _context;
        private EndUser _user;
        private readonly List<Breadcrumb> _breadcrumbs = new List<Breadcrumb>();

        private readonly List<Dictionary<string, object>> _queue = new List<Dictionary<string, object>>();
        private bool _flushRequested;
        private DateTimeOffset? _flushDueAt;
        private DateTimeOffset _flushNotBefore = DateTimeOffset.MinValue;
        private readonly object _flushLock = new object();
        private Task _flushing;

        /// <summary>Errors captured on other threads, sent from <see cref="Pump"/>.</summary>
        private readonly ConcurrentQueue<PendingError> _pendingErrors = new ConcurrentQueue<PendingError>();

        private volatile bool _closed;

        /// <summary>Waits between retries. Replaced in Unity (frame-driven) and in tests.</summary>
        internal Func<TimeSpan, Task> Delay = Task.Delay;

        /// <summary>Context read at the time of each report (Unity: the active scene).</summary>
        internal Func<IDictionary<string, object>> LiveContext;

        public FeedbackClient(FeedbackClientOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            if (string.IsNullOrWhiteSpace(options.Key)) throw new ArgumentException("A software key is required (options.Key)", nameof(options));
            if (string.IsNullOrWhiteSpace(options.BaseUrl)) throw new ArgumentException("The Feedback Center URL is required (options.BaseUrl)", nameof(options));

            _key = options.Key.Trim();
            BaseUrl = options.BaseUrl.Trim().TrimEnd('/');
            _batchSize = Math.Min(MaxBatch, Math.Max(1, options.BatchSize));
            _transport = options.Transport ?? CreateDefaultTransport();
            SessionId = NewId();

            var release = options.Release;
            var environment = options.Environment;
            var anonymousId = options.AnonymousId;
            _context = DefaultContext();
            PlatformInit(ref release, ref environment, ref anonymousId, _context);

            _release = string.IsNullOrEmpty(release) ? null : release;
            _environment = string.IsNullOrEmpty(environment) ? null : environment;
            AnonymousId = string.IsNullOrEmpty(anonymousId) ? NewId() : anonymousId;
            if (_release != null) _context["app_version"] = _release;
            if (options.Context != null)
                foreach (var pair in options.Context) _context[pair.Key] = pair.Value;

            PlatformStart();
        }

        /// <summary>The ingestion API's base URL.</summary>
        public string BaseUrl { get; }

        /// <summary>Stable id of this player/install, sent with analytics events.</summary>
        public string AnonymousId { get; }

        /// <summary>Random id of this client's session, sent with analytics events.</summary>
        public string SessionId { get; }

        // ------------------------------------------------------------------ identity

        /// <summary>Attach a user to everything sent afterwards. Pass null to clear it.</summary>
        public void SetUser(EndUser user)
        {
            lock (_lock) _user = user;
        }

        /// <summary>Add or override one context value sent with every later report.</summary>
        public void SetContext(string key, object value)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            lock (_lock)
            {
                if (value == null) _context.Remove(key);
                else _context[key] = value;
            }
        }

        /// <summary>Add or override context sent with every later report.</summary>
        public void SetContext(IDictionary<string, object> context)
        {
            if (context == null) return;
            foreach (var pair in context) SetContext(pair.Key, pair.Value);
        }

        /// <summary>What may this key do? Useful to hide a "Contact support" button. Throws <see cref="FeedbackException"/>.</summary>
        public async Task<KeyInfo> GetKeyInfoAsync()
        {
            var data = await RequestAsync("GET", "/key", null) as Dictionary<string, object>;
            if (data == null) throw new FeedbackException("Unexpected response from the Feedback Center");
            var caps = new List<string>();
            if (data.TryGetValue("capabilities", out var raw) && raw is List<object> list)
                foreach (var c in list) caps.Add(Convert.ToString(c, CultureInfo.InvariantCulture));
            return new KeyInfo
            {
                KeyId = Str(data, "key_id"),
                Application = Str(data, "application"),
                ApplicationName = Str(data, "application_name"),
                Customer = Str(data, "customer"),
                Kind = Str(data, "kind"),
                Capabilities = caps,
            };
        }

        // ------------------------------------------------------------------ feedback & support

        /// <summary>Send feedback. Returns the new ticket's id. Throws <see cref="FeedbackException"/> on failure.</summary>
        public Task<SentItem> SendFeedbackAsync(string message, int? rating = null, string category = null) =>
            SendFeedbackAsync(new UserFeedback(message) { Rating = rating, Category = category });

        /// <summary>
        /// Send feedback, then upload its <see cref="UserFeedback.Attachments"/>. Returns the new
        /// ticket's id (it converts to a string) and what happened to each file. Throws
        /// <see cref="FeedbackException"/> if the feedback couldn't be sent; a file that fails
        /// is listed in <see cref="SentItem.FailedAttachments"/> instead.
        /// </summary>
        public async Task<SentItem> SendFeedbackAsync(UserFeedback feedback)
        {
            if (feedback == null) throw new ArgumentNullException(nameof(feedback));
            if (string.IsNullOrWhiteSpace(feedback.Message)) throw new ArgumentException("The feedback message is empty", nameof(feedback));
            if (feedback.Rating.HasValue && (feedback.Rating < 1 || feedback.Rating > 5))
                throw new ArgumentOutOfRangeException(nameof(feedback), "Rating must be between 1 and 5");
            var body = new Dictionary<string, object>
            {
                ["message"] = feedback.Message,
                ["category"] = feedback.Category,
                ["rating"] = feedback.Rating,
                ["user"] = (feedback.User ?? CurrentUser)?.ToJson(),
                ["context"] = MergeContext(feedback.Context),
                ["metadata"] = feedback.Metadata ?? new Dictionary<string, object>(),
            };
            var id = IdOf(await RequestAsync("POST", "/feedback", body));
            return await UploadAllAsync(AttachmentTarget.Feedback, id, feedback.Attachments);
        }

        /// <summary>Open a support request. Returns the new ticket's id. Throws <see cref="FeedbackException"/> on failure.</summary>
        public Task<SentItem> RequestSupportAsync(string subject, string message, EndUser user = null) =>
            RequestSupportAsync(new SupportRequest(subject, message) { User = user });

        /// <summary>
        /// Open a support request, then upload its <see cref="SupportRequest.Attachments"/>.
        /// Throws <see cref="FeedbackException"/> if the request couldn't be sent; files work
        /// as in <see cref="SendFeedbackAsync(UserFeedback)"/>.
        /// </summary>
        public async Task<SentItem> RequestSupportAsync(SupportRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (string.IsNullOrWhiteSpace(request.Subject)) throw new ArgumentException("The subject is empty", nameof(request));
            if (string.IsNullOrWhiteSpace(request.Message)) throw new ArgumentException("The message is empty", nameof(request));
            var body = new Dictionary<string, object>
            {
                ["subject"] = request.Subject,
                ["message"] = request.Message,
                ["category"] = request.Category,
                ["user"] = (request.User ?? CurrentUser)?.ToJson(),
                ["context"] = MergeContext(request.Context),
                ["metadata"] = request.Metadata ?? new Dictionary<string, object>(),
            };
            var id = IdOf(await RequestAsync("POST", "/support", body));
            return await UploadAllAsync(AttachmentTarget.Support, id, request.Attachments);
        }

        // ------------------------------------------------------------------ attachments

        /// <summary>
        /// Attach a file to feedback, a support request or an error report this key sent,
        /// using the id it returned. The key needs the "attachments" capability. Throws
        /// <see cref="FeedbackException"/> on failure.
        /// </summary>
        public async Task<Attachment> UploadAttachmentAsync(AttachmentTarget target, string itemId, FileAttachment file)
        {
            if (string.IsNullOrEmpty(itemId)) throw new ArgumentException("The item id is required", nameof(itemId));
            if (file == null) throw new ArgumentNullException(nameof(file));
            var path = "/" + FileAttachment.TargetPath(target) + "/" + Uri.EscapeDataString(itemId)
                       + "/attachments?filename=" + Uri.EscapeDataString(file.FileName);
            var data = await SendAsync(new TransportRequest
            {
                Method = "POST",
                Url = BaseUrl + "/v1" + path,
                RawBody = file.Data,
                ContentType = file.ContentType,
                Headers = new Dictionary<string, string> { ["Authorization"] = "Bearer " + _key },
                Timeout = _options.UploadTimeout,
            }) as Dictionary<string, object>;
            if (data == null) throw new FeedbackException("Unexpected response from the Feedback Center");
            return new Attachment
            {
                Id = Str(data, "id"),
                FileName = Str(data, "filename"),
                ContentType = Str(data, "content_type"),
                Size = data.TryGetValue("size", out var size) && size != null ? Convert.ToInt64(size, CultureInfo.InvariantCulture) : 0,
                Sha256 = Str(data, "sha256"),
            };
        }

        private async Task<SentItem> UploadAllAsync(AttachmentTarget target, string id, IList<FileAttachment> files)
        {
            var stored = new List<Attachment>();
            var failed = new List<FailedAttachment>();
            if (files != null && id != null)
            {
                // One at a time: the server counts files per item and rate-limits uploads.
                foreach (var file in files)
                {
                    if (file == null) continue;
                    try
                    {
                        stored.Add(await UploadAttachmentAsync(target, id, file));
                    }
                    catch (FeedbackException ex)
                    {
                        failed.Add(new FailedAttachment(file.FileName, ex));
                    }
                }
            }
            return new SentItem(id, stored, failed);
        }

        // ------------------------------------------------------------------ errors

        /// <summary>Record something that happened; the latest ones are sent with the next error report.</summary>
        public void AddBreadcrumb(string message, string category = null, string level = null, IDictionary<string, object> data = null) =>
            AddBreadcrumb(new Breadcrumb(message, category, level, data));

        /// <summary>Record something that happened; the latest ones are sent with the next error report.</summary>
        public void AddBreadcrumb(Breadcrumb breadcrumb)
        {
            if (breadcrumb?.Message == null) return;
            breadcrumb.Message = Truncate(breadcrumb.Message, 2000);
            lock (_lock)
            {
                _breadcrumbs.Add(breadcrumb);
                var max = Math.Max(0, Math.Min(200, _options.MaxBreadcrumbs));
                if (_breadcrumbs.Count > max) _breadcrumbs.RemoveRange(0, _breadcrumbs.Count - max);
            }
        }

        /// <summary>Report an exception. Never throws; returns the event id, or null if it couldn't be sent.</summary>
        public Task<string> CaptureExceptionAsync(Exception exception, CaptureOptions options = null)
        {
            if (exception == null) return Task.FromResult<string>(null);
            var metadata = options?.Metadata != null ? new Dictionary<string, object>(options.Metadata) : new Dictionary<string, object>();
            var inner = new List<object>();
            for (var e = exception.InnerException; e != null && inner.Count < 10; e = e.InnerException)
                inner.Add($"{e.GetType().FullName}: {e.Message}");
            if (inner.Count > 0 && !metadata.ContainsKey("inner_exceptions")) metadata["inner_exceptions"] = inner;
            var payload = ErrorPayload(
                exception.GetType().Name,
                exception.Message,
                StackTraceOf(exception),
                options?.Level ?? ErrorLevel.Error,
                options,
                metadata,
                DateTimeOffset.UtcNow,
                SnapshotBreadcrumbs());
            return SendErrorAsync(payload, options?.Attachments);
        }

        /// <summary>Report a notable condition that isn't an exception. Never throws.</summary>
        public Task<string> CaptureMessageAsync(string message, ErrorLevel level = ErrorLevel.Info, CaptureOptions options = null)
        {
            if (string.IsNullOrEmpty(message)) return Task.FromResult<string>(null);
            var payload = ErrorPayload(null, message, null, options?.Level ?? level, options, options?.Metadata, DateTimeOffset.UtcNow, SnapshotBreadcrumbs());
            return SendErrorAsync(payload, options?.Attachments);
        }

        private async Task<string> SendErrorAsync(Dictionary<string, object> payload, IList<FileAttachment> attachments = null)
        {
            string id;
            try
            {
                id = IdOf(await RequestAsync("POST", "/errors", payload));
            }
            catch (Exception ex)
            {
                LogWarning("could not report an error: " + ex.Message);
                return null;
            }
            try
            {
                var sent = await UploadAllAsync(AttachmentTarget.Errors, id, attachments);
                foreach (var failed in sent.FailedAttachments)
                    LogWarning("could not attach " + failed.FileName + " to an error report: " + failed.Error.Message);
            }
            catch (Exception ex)
            {
                LogWarning("could not attach files to an error report: " + ex.Message);
            }
            return id;
        }

        private Dictionary<string, object> ErrorPayload(
            string type,
            string message,
            string stacktrace,
            ErrorLevel level,
            CaptureOptions options,
            IDictionary<string, object> metadata,
            DateTimeOffset timestamp,
            List<object> breadcrumbs)
        {
            return new Dictionary<string, object>
            {
                ["type"] = string.IsNullOrEmpty(type) ? null : Truncate(type, 255),
                ["message"] = message == null ? null : Truncate(message, 10_000),
                ["stacktrace"] = string.IsNullOrEmpty(stacktrace) ? null : Truncate(stacktrace, 200_000),
                ["level"] = LevelName(level),
                ["fingerprint"] = options?.Fingerprint,
                ["release"] = _release,
                ["environment"] = _environment,
                ["timestamp"] = timestamp,
                ["breadcrumbs"] = breadcrumbs,
                ["user"] = (options?.User ?? CurrentUser)?.ToJson(),
                ["context"] = MergeContext(options?.Context),
                ["metadata"] = metadata ?? new Dictionary<string, object>(),
            };
        }

        /// <summary>Queue an error for <see cref="Pump"/>; safe from any thread.</summary>
        internal void EnqueueError(string type, string message, string stacktrace, ErrorLevel level)
        {
            if (_closed) return;
            _pendingErrors.Enqueue(new PendingError
            {
                Type = type,
                Message = message,
                StackTrace = stacktrace,
                Level = level,
                Timestamp = DateTimeOffset.UtcNow,
                Breadcrumbs = SnapshotBreadcrumbs(),
            });
        }

        private sealed class PendingError
        {
            public string Type;
            public string Message;
            public string StackTrace;
            public ErrorLevel Level;
            public DateTimeOffset Timestamp;
            public List<object> Breadcrumbs;
        }

        // ------------------------------------------------------------------ analytics

        /// <summary>Queue an analytics event. Events are sent in batches; never throws.</summary>
        public void Track(string name, IDictionary<string, object> properties = null, string userId = null)
        {
            if (_closed || string.IsNullOrWhiteSpace(name)) return;
            var ev = new Dictionary<string, object>
            {
                ["name"] = Truncate(name, 128),
                ["timestamp"] = DateTimeOffset.UtcNow,
                ["anonymous_id"] = AnonymousId,
                ["session_id"] = SessionId,
                ["user_id"] = userId ?? CurrentUser?.Id,
                ["properties"] = properties ?? new Dictionary<string, object>(),
            };
            lock (_lock)
            {
                _queue.Add(ev);
                if (_queue.Count > MaxQueuedEvents) _queue.RemoveRange(0, _queue.Count - MaxQueuedEvents);
                if (_queue.Count >= _batchSize) _flushRequested = true;
                else if (_flushDueAt == null) _flushDueAt = DateTimeOffset.UtcNow + _options.FlushInterval;
            }
        }

        /// <summary>Number of analytics events waiting to be sent.</summary>
        public int QueuedEvents
        {
            get
            {
                lock (_lock) return _queue.Count;
            }
        }

        /// <summary>Send all queued analytics events now. Never throws.</summary>
        public Task FlushAsync()
        {
            lock (_flushLock)
            {
                // A flush in progress drains the whole queue, including events added meanwhile.
                if (_flushing != null && !_flushing.IsCompleted) return _flushing;
                _flushing = FlushCoreAsync();
                return _flushing;
            }
        }

        private async Task FlushCoreAsync()
        {
            while (true)
            {
                List<Dictionary<string, object>> batch;
                lock (_lock)
                {
                    _flushRequested = false;
                    _flushDueAt = null;
                    if (_queue.Count == 0) return;
                    var n = Math.Min(MaxBatch, _queue.Count);
                    batch = _queue.GetRange(0, n);
                    _queue.RemoveRange(0, n);
                }
                try
                {
                    await RequestAsync("POST", "/events", new Dictionary<string, object>
                    {
                        ["events"] = batch,
                        ["context"] = MergeContext(null),
                    });
                }
                catch (FeedbackException ex) when (ex.Status >= 400 && ex.Status < 500 && ex.Status != 429)
                {
                    // Rejected outright (e.g. the key lacks "analytics"): retrying won't help.
                    LogWarning("analytics batch rejected: " + ex.Message);
                }
                catch (Exception)
                {
                    lock (_lock)
                    {
                        _queue.InsertRange(0, batch);
                        if (_queue.Count > MaxQueuedEvents) _queue.RemoveRange(0, _queue.Count - MaxQueuedEvents);
                        // Offline: try again after a while instead of on every new event.
                        _flushNotBefore = DateTimeOffset.UtcNow + _options.FlushInterval;
                        _flushDueAt = _flushNotBefore;
                    }
                    return;
                }
            }
        }

        /// <summary>
        /// Periodic work: send errors captured on other threads and flush analytics when due.
        /// Called every frame in Unity and every second elsewhere.
        /// </summary>
        internal void Pump(DateTimeOffset now)
        {
            while (_pendingErrors.TryDequeue(out var e))
            {
                var payload = ErrorPayload(e.Type, e.Message, e.StackTrace, e.Level, null, null, e.Timestamp, e.Breadcrumbs);
                _ = SendErrorAsync(payload);
            }
            bool due;
            lock (_lock)
            {
                due = _queue.Count > 0
                      && now >= _flushNotBefore
                      && (_flushRequested || (_flushDueAt.HasValue && now >= _flushDueAt.Value));
            }
            if (due) _ = FlushAsync();
        }

        /// <summary>Flush pending analytics and stop accepting new events.</summary>
        public async Task CloseAsync()
        {
            Shutdown();
            await FlushAsync();
        }

        /// <summary>Stop the client; queued analytics are sent in the background.</summary>
        public void Dispose()
        {
            if (_closed) return;
            Shutdown();
            _ = FlushAsync();
        }

        private void Shutdown()
        {
            _closed = true;
            PlatformStop();
        }

        // ------------------------------------------------------------------ transport

        private Task<object> RequestAsync(string method, string path, object body) =>
            SendAsync(new TransportRequest
            {
                Method = method,
                Url = BaseUrl + "/v1" + path,
                Body = body == null ? null : Json.Serialize(body),
                Headers = new Dictionary<string, string> { ["Authorization"] = "Bearer " + _key },
                Timeout = _options.Timeout,
            });

        private async Task<object> SendAsync(TransportRequest request)
        {
            for (var attempt = 0; ; attempt++)
            {
                TransportResponse response;
                try
                {
                    response = await _transport.SendAsync(request) ?? new TransportResponse { Error = "No response" };
                }
                catch (Exception ex)
                {
                    response = new TransportResponse { Status = 0, Error = ex.Message };
                }

                if (response.Status >= 200 && response.Status < 300)
                {
                    if (string.IsNullOrEmpty(response.Body)) return null;
                    try
                    {
                        return Json.Parse(response.Body);
                    }
                    catch (FormatException)
                    {
                        return null;
                    }
                }

                var retryable = response.Status == 0 || response.Status == 429 || response.Status >= 500;
                if (!retryable || attempt >= Math.Max(0, _options.Retries))
                {
                    if (response.Status == 0)
                        throw new FeedbackException("Feedback Center unreachable: " + (response.Error ?? "no response"));
                    throw new FeedbackException($"{response.Status}: {DescribeError(response.Body)}", response.Status);
                }
                await Delay(Backoff(attempt));
            }
        }

        private static readonly Random Jitter = new Random();

        internal static TimeSpan Backoff(int attempt)
        {
            double jitter;
            lock (Jitter) jitter = 0.8 + Jitter.NextDouble() * 0.4;
            var ms = Math.Min(4000, 500 * Math.Pow(2, attempt)) * jitter;
            return TimeSpan.FromMilliseconds(ms);
        }

        internal static string DescribeError(string body)
        {
            if (string.IsNullOrEmpty(body)) return "request failed";
            try
            {
                if (Json.Parse(body) is Dictionary<string, object> obj && obj.TryGetValue("detail", out var detail))
                {
                    if (detail is string s) return s;
                    if (detail is List<object> items)
                    {
                        var parts = new List<string>();
                        foreach (var item in items)
                        {
                            if (!(item is Dictionary<string, object> d)) continue;
                            var msg = Str(d, "msg") ?? "invalid";
                            var loc = new List<string>();
                            if (d.TryGetValue("loc", out var l) && l is List<object> locs)
                                foreach (var p in locs)
                                    if (!"body".Equals(p)) loc.Add(Convert.ToString(p, CultureInfo.InvariantCulture));
                            parts.Add(loc.Count > 0 ? string.Join(".", loc) + ": " + msg : msg);
                        }
                        if (parts.Count > 0) return string.Join("; ", parts);
                    }
                }
            }
            catch (FormatException)
            {
                // Not JSON (e.g. a proxy's HTML error page).
            }
            return Truncate(body, 200);
        }

        // ------------------------------------------------------------------ helpers

        private EndUser CurrentUser
        {
            get
            {
                lock (_lock) return _user;
            }
        }

        private Dictionary<string, object> MergeContext(IDictionary<string, object> extra)
        {
            Dictionary<string, object> merged;
            lock (_lock) merged = new Dictionary<string, object>(_context);
            var live = SafeLiveContext();
            if (live != null)
                foreach (var pair in live) merged[pair.Key] = pair.Value;
            if (extra != null)
                foreach (var pair in extra) merged[pair.Key] = pair.Value;
            return merged;
        }

        private IDictionary<string, object> SafeLiveContext()
        {
            try
            {
                return LiveContext?.Invoke();
            }
            catch (Exception)
            {
                return null;
            }
        }

        private List<object> SnapshotBreadcrumbs()
        {
            lock (_lock)
            {
                var list = new List<object>(_breadcrumbs.Count);
                foreach (var b in _breadcrumbs) list.Add(b.ToJson());
                return list;
            }
        }

        internal static string StackTraceOf(Exception exception)
        {
            var trace = exception.StackTrace;
            // Inner exceptions' frames are useful; their messages go to metadata, since
            // variable text in the trace would split one problem into many issues.
            for (var e = exception.InnerException; e != null; e = e.InnerException)
            {
                if (string.IsNullOrEmpty(e.StackTrace)) continue;
                trace = (trace ?? "") + "\n--- Caused by " + e.GetType().FullName + " ---\n" + e.StackTrace;
            }
            return trace;
        }

        private static string LevelName(ErrorLevel level)
        {
            switch (level)
            {
                case ErrorLevel.Fatal: return "fatal";
                case ErrorLevel.Warning: return "warning";
                case ErrorLevel.Info: return "info";
                default: return "error";
            }
        }

        private static string IdOf(object response) =>
            response is Dictionary<string, object> d ? Str(d, "id") : null;

        private static string Str(Dictionary<string, object> d, string key) =>
            d.TryGetValue(key, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        internal static string Truncate(string s, int max) =>
            s == null || s.Length <= max ? s : s.Substring(0, max);

        private static string NewId() => Guid.NewGuid().ToString("N");

        // ------------------------------------------------------------------ platform hooks

        /// <summary>Fill in platform defaults (Unity: version, environment, device info, PlayerPrefs id).</summary>
        partial void PlatformInit(ref string release, ref string environment, ref string anonymousId, Dictionary<string, object> context);

        /// <summary>Start periodic work and hooks (Unity: runner and log capture; .NET: a timer).</summary>
        partial void PlatformStart();

        partial void PlatformStop();

        partial void PlatformLogWarning(string message);

        private void LogWarning(string message) => PlatformLogWarning(LogPrefix + " " + message);

#if !UNITY_5_3_OR_NEWER
        private System.Threading.Timer _timer;

        private static IFeedbackTransport CreateDefaultTransport() => new HttpClientTransport();

        private static Dictionary<string, object> DefaultContext()
        {
            string platform = "other";
            if (System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows)) platform = "windows";
            else if (System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.OSX)) platform = "macos";
            else if (System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Linux)) platform = "linux";
            return new Dictionary<string, object>
            {
                ["platform"] = platform,
                ["os"] = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
                ["runtime"] = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
                ["locale"] = CultureInfo.CurrentUICulture.Name,
                ["sdk"] = Sdk,
            };
        }

        partial void PlatformStart()
        {
            // Thread-pool timer: doesn't keep the process alive.
            _timer = new System.Threading.Timer(_ => Pump(DateTimeOffset.UtcNow), null, 1000, 1000);
        }

        partial void PlatformStop()
        {
            _timer?.Dispose();
            _timer = null;
        }

        partial void PlatformLogWarning(string message)
        {
            System.Diagnostics.Debug.WriteLine(message);
        }
#endif
    }
}
