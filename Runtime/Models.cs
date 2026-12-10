using System;
using System.Collections.Generic;

namespace Xpo.Feedback
{
    /// <summary>Severity of an error report.</summary>
    public enum ErrorLevel
    {
        Fatal,
        Error,
        Warning,
        Info,
    }

    /// <summary>
    /// The person using your software. All fields are optional. With a public key this is
    /// self-reported: the dashboard shows it, but nobody verified it.
    /// </summary>
    public sealed class EndUser
    {
        public EndUser(string id = null, string email = null, string name = null)
        {
            Id = id;
            Email = email;
            Name = name;
        }

        public string Id { get; set; }
        public string Email { get; set; }
        public string Name { get; set; }

        internal Dictionary<string, object> ToJson() =>
            new Dictionary<string, object> { ["id"] = Id, ["email"] = Email, ["name"] = Name };
    }

    /// <summary>Feedback from a player or user: a message, an optional category and a 1–5 rating.</summary>
    public sealed class UserFeedback
    {
        public UserFeedback(string message)
        {
            Message = message;
        }

        /// <summary>Required, up to 10,000 characters.</summary>
        public string Message { get; set; }

        /// <summary>Free text up to 64 characters, e.g. "bug", "idea", "praise".</summary>
        public string Category { get; set; }

        /// <summary>Optional, 1 to 5.</summary>
        public int? Rating { get; set; }

        /// <summary>Overrides the client's current user for this report.</summary>
        public EndUser User { get; set; }

        /// <summary>Merged on top of the client's context.</summary>
        public IDictionary<string, object> Context { get; set; }

        /// <summary>Anything else worth keeping with the report (level, score, save slot…).</summary>
        public IDictionary<string, object> Metadata { get; set; }

        /// <summary>Files uploaded once the feedback is sent. The key needs the "attachments" capability.</summary>
        public IList<FileAttachment> Attachments { get; set; }
    }

    /// <summary>A support request. Include a way to reach the user (<see cref="User"/>'s email).</summary>
    public sealed class SupportRequest
    {
        public SupportRequest(string subject, string message)
        {
            Subject = subject;
            Message = message;
        }

        /// <summary>Required, up to 255 characters.</summary>
        public string Subject { get; set; }

        /// <summary>Required, up to 20,000 characters.</summary>
        public string Message { get; set; }

        public string Category { get; set; }
        public EndUser User { get; set; }
        public IDictionary<string, object> Context { get; set; }
        public IDictionary<string, object> Metadata { get; set; }

        /// <summary>Files uploaded once the request is sent. The key needs the "attachments" capability.</summary>
        public IList<FileAttachment> Attachments { get; set; }
    }

    /// <summary>Options for <see cref="FeedbackClient.CaptureExceptionAsync"/> and <see cref="FeedbackClient.CaptureMessageAsync"/>.</summary>
    public sealed class CaptureOptions
    {
        public ErrorLevel? Level { get; set; }

        /// <summary>Group reports by this key instead of by stack trace.</summary>
        public string Fingerprint { get; set; }

        public EndUser User { get; set; }
        public IDictionary<string, object> Context { get; set; }
        public IDictionary<string, object> Metadata { get; set; }

        /// <summary>Files (a log, a save file, a screenshot) uploaded once the error is sent. A file that fails is only logged.</summary>
        public IList<FileAttachment> Attachments { get; set; }
    }

    /// <summary>Something that happened before an error; the latest ones are sent with the next error report.</summary>
    public sealed class Breadcrumb
    {
        public Breadcrumb(string message, string category = null, string level = null, IDictionary<string, object> data = null)
        {
            Message = message;
            Category = category;
            Level = level;
            Data = data;
            Timestamp = DateTimeOffset.UtcNow;
        }

        public string Message { get; set; }
        public string Category { get; set; }
        public string Level { get; set; }
        public IDictionary<string, object> Data { get; set; }
        public DateTimeOffset Timestamp { get; set; }

        internal Dictionary<string, object> ToJson() =>
            new Dictionary<string, object>
            {
                ["message"] = Message,
                ["category"] = Category,
                ["level"] = Level,
                ["data"] = Data,
                ["timestamp"] = Timestamp,
            };
    }

    /// <summary>What a software key may do. See <see cref="FeedbackClient.GetKeyInfoAsync"/>.</summary>
    public sealed class KeyInfo
    {
        public string KeyId { get; internal set; }

        /// <summary>The software's slug, e.g. "space-miner".</summary>
        public string Application { get; internal set; }

        public string ApplicationName { get; internal set; }

        /// <summary>The customer the key belongs to, or null.</summary>
        public string Customer { get; internal set; }

        /// <summary>"public" or "protected".</summary>
        public string Kind { get; internal set; }

        /// <summary>Any of "feedback", "support", "errors", "analytics", "attachments".</summary>
        public IReadOnlyList<string> Capabilities { get; internal set; } = Array.Empty<string>();

        /// <summary>Whether the key has a capability, e.g. <c>info.Can("support")</c>.</summary>
        public bool Can(string capability)
        {
            foreach (var c in Capabilities)
                if (string.Equals(c, capability, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }

    /// <summary>
    /// A request failed. <see cref="Status"/> is the HTTP status code, or null when the
    /// server couldn't be reached.
    /// </summary>
    public sealed class FeedbackException : Exception
    {
        public FeedbackException(string message, int? status = null, Exception inner = null)
            : base(message, inner)
        {
            Status = status;
        }

        /// <summary>HTTP status code, or null when the server couldn't be reached (offline, timeout).</summary>
        public int? Status { get; }

        /// <summary>True when the server couldn't be reached at all.</summary>
        public bool IsNetworkError => Status == null;
    }
}
