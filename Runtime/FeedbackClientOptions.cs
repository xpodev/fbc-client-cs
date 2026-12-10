using System;
using System.Collections.Generic;

namespace Xpo.Feedback
{
    /// <summary>Settings for a <see cref="FeedbackClient"/>.</summary>
    public sealed class FeedbackClientOptions
    {
        /// <summary>Required. The software key from the Feedback Center dashboard (a public key for games).</summary>
        public string Key { get; set; }

        /// <summary>Required. The ingestion API's base URL, e.g. https://feedback.xpo.example</summary>
        public string BaseUrl { get; set; }

        /// <summary>Your game's version. In Unity it defaults to <c>Application.version</c>.</summary>
        public string Release { get; set; }

        /// <summary>
        /// E.g. "production" or "staging". In Unity it defaults to "editor" in the editor,
        /// "development" in development builds and "production" otherwise.
        /// </summary>
        public string Environment { get; set; }

        /// <summary>Extra context sent with every report.</summary>
        public IDictionary<string, object> Context { get; set; }

        /// <summary>Timeout of each HTTP attempt. Default 10 seconds.</summary>
        public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(10);

        /// <summary>Timeout of each attachment upload attempt. Default 2 minutes.</summary>
        public TimeSpan UploadTimeout { get; set; } = TimeSpan.FromMinutes(2);

        /// <summary>Extra attempts on network errors, HTTP 429 and 5xx. Default 2.</summary>
        public int Retries { get; set; } = 2;

        /// <summary>Breadcrumbs kept for the next error report. Default 50.</summary>
        public int MaxBreadcrumbs { get; set; } = 50;

        /// <summary>Analytics events are sent when this many are queued (max 100). Default 20.</summary>
        public int BatchSize { get; set; } = 20;

        /// <summary>…or after this long, whichever comes first. Default 10 seconds.</summary>
        public TimeSpan FlushInterval { get; set; } = TimeSpan.FromSeconds(10);

        /// <summary>
        /// Stable anonymous id for analytics. In Unity it is generated once and kept in
        /// PlayerPrefs; elsewhere it is random per client unless you set it.
        /// </summary>
        public string AnonymousId { get; set; }

        /// <summary>Custom HTTP transport (tests, proxies). Leave null for the default.</summary>
        public IFeedbackTransport Transport { get; set; }

        // ------------------------------------------------------------------ Unity only

        /// <summary>Unity: report exceptions that reach Unity's log (uncaught exceptions). Default true.</summary>
        public bool CaptureUnhandledExceptions { get; set; } = true;

        /// <summary>Unity: also report <c>Debug.LogError</c> and failed assertions as errors. Default false.</summary>
        public bool CaptureLogErrors { get; set; }

        /// <summary>Unity: keep recent <c>Debug.Log</c> / warnings / errors as breadcrumbs. Default true.</summary>
        public bool LogBreadcrumbs { get; set; } = true;

        /// <summary>
        /// Unity: capture exceptions automatically in the editor too. Default false, so
        /// development doesn't fill the dashboard. Explicit calls always work.
        /// </summary>
        public bool CaptureInEditor { get; set; }

        /// <summary>
        /// Unity: at most this many automatic error reports per minute. The same error is
        /// reported at most once a minute, so an exception thrown every frame doesn't
        /// exhaust the key's rate limit. Default 10.
        /// </summary>
        public int MaxAutomaticReportsPerMinute { get; set; } = 10;
    }
}
