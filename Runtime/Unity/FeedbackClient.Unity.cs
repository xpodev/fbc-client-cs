#if UNITY_5_3_OR_NEWER
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Xpo.Feedback
{
    // Unity integration: platform defaults, frame-driven pumping and log capture.
    public sealed partial class FeedbackClient
    {
        private const string AnonymousIdPref = "xpo-feedback-anonymous-id";

        private ReportThrottle _throttle;
        private bool _captureExceptions;
        private bool _captureLogErrors;
        private bool _logBreadcrumbs;
        private bool _logHooked;

        private static IFeedbackTransport CreateDefaultTransport() => new UnityWebRequestTransport();

        private static Dictionary<string, object> DefaultContext() =>
            new Dictionary<string, object> { ["sdk"] = Sdk };

        partial void PlatformInit(ref string release, ref string environment, ref string anonymousId, Dictionary<string, object> context)
        {
            // Everything below must run on the main thread, and so must the constructor.
            FeedbackRunner.Ensure();
            Delay = FeedbackRunner.Delay;

            if (string.IsNullOrEmpty(release)) release = Application.version;
            if (string.IsNullOrEmpty(environment))
                environment = Application.isEditor ? "editor" : Debug.isDebugBuild ? "development" : "production";

            context["platform"] = Application.platform.ToString();
            context["os"] = SystemInfo.operatingSystem;
            context["device_model"] = SystemInfo.deviceModel;
            context["device_type"] = SystemInfo.deviceType.ToString();
            context["graphics"] = SystemInfo.graphicsDeviceName;
            context["memory_mb"] = SystemInfo.systemMemorySize;
            context["screen"] = Screen.width + "x" + Screen.height;
            context["locale"] = Application.systemLanguage.ToString();
            context["unity_version"] = Application.unityVersion;
            if (!string.IsNullOrEmpty(Application.identifier)) context["app_id"] = Application.identifier;

            if (string.IsNullOrEmpty(anonymousId)) anonymousId = StoredAnonymousId();

            // The scene at the time of each report, like a web page's URL.
            LiveContext = () => FeedbackRunner.IsMainThread
                ? new Dictionary<string, object> { ["scene"] = SceneManager.GetActiveScene().name }
                : null;

            var automatic = !Application.isEditor || _options.CaptureInEditor;
            _captureExceptions = _options.CaptureUnhandledExceptions && automatic;
            _captureLogErrors = _options.CaptureLogErrors && automatic;
            _logBreadcrumbs = _options.LogBreadcrumbs;
            _throttle = new ReportThrottle(_options.MaxAutomaticReportsPerMinute, TimeSpan.FromMinutes(1));
        }

        partial void PlatformStart()
        {
            FeedbackRunner.Register(this);
            if (_captureExceptions || _captureLogErrors || _logBreadcrumbs)
            {
                Application.logMessageReceivedThreaded += OnLogMessage;
                _logHooked = true;
            }
        }

        partial void PlatformStop()
        {
            FeedbackRunner.Unregister(this);
            if (_logHooked)
            {
                Application.logMessageReceivedThreaded -= OnLogMessage;
                _logHooked = false;
            }
        }

        partial void PlatformLogWarning(string message)
        {
            Debug.LogWarning(message);
        }

        private static string StoredAnonymousId()
        {
            try
            {
                var id = PlayerPrefs.GetString(AnonymousIdPref, "");
                if (!string.IsNullOrEmpty(id)) return id;
                id = Guid.NewGuid().ToString("N");
                PlayerPrefs.SetString(AnonymousIdPref, id);
                PlayerPrefs.Save();
                return id;
            }
            catch (Exception)
            {
                return Guid.NewGuid().ToString("N");
            }
        }

        // Called on whatever thread logged; only cheap, thread-safe work here.
        private void OnLogMessage(string condition, string stackTrace, LogType type)
        {
            if (_closed || condition == null || condition.StartsWith(LogPrefix, StringComparison.Ordinal)) return;
            try
            {
                if (type == LogType.Exception)
                {
                    if (_captureExceptions) CaptureLogged(condition, stackTrace, ErrorLevel.Error, parseType: true);
                    return;
                }

                if (_logBreadcrumbs)
                    AddBreadcrumb(new Breadcrumb(condition, "log", LogLevelName(type)));

                if (_captureLogErrors && (type == LogType.Error || type == LogType.Assert))
                    CaptureLogged(condition, stackTrace, ErrorLevel.Error, parseType: false);
            }
            catch (Exception)
            {
                // Never let reporting break logging.
            }
        }

        private void CaptureLogged(string condition, string stackTrace, ErrorLevel level, bool parseType)
        {
            if (!_throttle.Allow(condition + "\n" + stackTrace, DateTimeOffset.UtcNow)) return;
            string errorType = null;
            var message = condition;
            if (parseType) SplitException(condition, out errorType, out message);
            EnqueueError(errorType, message, stackTrace, level);
        }

        /// <summary>"NullReferenceException: Object reference not set…" → type and message.</summary>
        internal static void SplitException(string condition, out string type, out string message)
        {
            var colon = condition.IndexOf(": ", StringComparison.Ordinal);
            var candidate = colon > 0 ? condition.Substring(0, colon) : condition;
            if (candidate.Length > 0 && candidate.IndexOf(' ') < 0 && candidate.EndsWith("Exception", StringComparison.Ordinal))
            {
                type = candidate;
                message = colon > 0 ? condition.Substring(colon + 2) : "";
                return;
            }
            type = null;
            message = condition;
        }

        private static string LogLevelName(LogType type)
        {
            switch (type)
            {
                case LogType.Warning: return "warning";
                case LogType.Error:
                case LogType.Assert:
                case LogType.Exception: return "error";
                default: return "info";
            }
        }
    }
}
#endif
