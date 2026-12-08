#if UNITY_5_3_OR_NEWER
using UnityEngine;

namespace Xpo.Feedback
{
    /// <summary>
    /// No-code setup: add this component to a GameObject in your first scene and fill in the
    /// key and URL. It initializes <see cref="XpoFeedback.Client"/> in Awake.
    /// </summary>
    [AddComponentMenu("Xpo/Feedback Setup")]
    [DefaultExecutionOrder(-1000)]
    public sealed class FeedbackSetup : MonoBehaviour
    {
        [Tooltip("Public software key from the Feedback Center dashboard.")]
        [SerializeField] private string key = "";

        [Tooltip("Feedback Center URL, e.g. https://feedback.xpo.example")]
        [SerializeField] private string baseUrl = "";

        [Tooltip("Leave empty to use Application.version.")]
        [SerializeField] private string release = "";

        [Tooltip("Leave empty for editor / development / production, chosen automatically.")]
        [SerializeField] private string environment = "";

        [Header("Errors")]
        [Tooltip("Report exceptions that reach Unity's log.")]
        [SerializeField] private bool captureUnhandledExceptions = true;

        [Tooltip("Also report Debug.LogError messages and failed assertions.")]
        [SerializeField] private bool captureLogErrors = false;

        [Tooltip("Keep recent log messages as breadcrumbs for error reports.")]
        [SerializeField] private bool logBreadcrumbs = true;

        [Tooltip("Capture errors automatically while playing in the editor too.")]
        [SerializeField] private bool captureInEditor = false;

        private void Awake()
        {
            if (XpoFeedback.IsInitialized) return;
            if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(baseUrl))
            {
                Debug.LogWarning(FeedbackClient.LogPrefix + " FeedbackSetup needs a key and a URL.", this);
                return;
            }
            XpoFeedback.Initialize(new FeedbackClientOptions
            {
                Key = key,
                BaseUrl = baseUrl,
                Release = string.IsNullOrWhiteSpace(release) ? null : release,
                Environment = string.IsNullOrWhiteSpace(environment) ? null : environment,
                CaptureUnhandledExceptions = captureUnhandledExceptions,
                CaptureLogErrors = captureLogErrors,
                LogBreadcrumbs = logBreadcrumbs,
                CaptureInEditor = captureInEditor,
            });
        }
    }
}
#endif
