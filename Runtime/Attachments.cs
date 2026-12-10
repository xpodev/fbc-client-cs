using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Xpo.Feedback
{
    /// <summary>What a file can be attached to.</summary>
    public enum AttachmentTarget
    {
        Feedback,
        Support,

        /// <summary>An error report: use the event id <see cref="FeedbackClient.CaptureExceptionAsync"/> returned.</summary>
        Errors,
    }

    /// <summary>
    /// A file to attach to feedback, a support request or an error report: a screenshot,
    /// a log, a save file, a replay. The key needs the "attachments" capability.
    /// </summary>
    public sealed class FileAttachment
    {
        /// <param name="fileName">The name shown in the dashboard, e.g. "screenshot.png".</param>
        /// <param name="data">The file's bytes.</param>
        /// <param name="contentType">Media type; guessed from the file name when null.</param>
        public FileAttachment(string fileName, byte[] data, string contentType = null)
        {
            if (string.IsNullOrWhiteSpace(fileName)) throw new ArgumentException("A file name is required", nameof(fileName));
            FileName = fileName;
            Data = data ?? throw new ArgumentNullException(nameof(data));
            ContentType = string.IsNullOrWhiteSpace(contentType) ? GuessContentType(fileName) : contentType;
        }

        public string FileName { get; }
        public byte[] Data { get; }
        public string ContentType { get; }

        /// <summary>Text, sent as UTF-8.</summary>
        public static FileAttachment FromText(string fileName, string text, string contentType = null)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            if (string.IsNullOrWhiteSpace(contentType))
            {
                var guessed = GuessContentType(fileName);
                if (guessed == "application/octet-stream") contentType = "text/plain; charset=utf-8";
                else contentType = guessed.StartsWith("text/", StringComparison.Ordinal) ? guessed + "; charset=utf-8" : guessed;
            }
            return new FileAttachment(fileName, Encoding.UTF8.GetBytes(text), contentType);
        }

        /// <summary>Read a file from disk (not available on WebGL). The name defaults to the path's last part.</summary>
        public static FileAttachment FromFile(string path, string fileName = null, string contentType = null)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("A path is required", nameof(path));
            // Shared read/write, so a log the game (or Unity) is still writing can be read.
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var copy = new MemoryStream())
            {
                stream.CopyTo(copy);
                return new FileAttachment(fileName ?? Path.GetFileName(path), copy.ToArray(), contentType);
            }
        }

        private static readonly Dictionary<string, string> KnownTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".png"] = "image/png",
            [".jpg"] = "image/jpeg",
            [".jpeg"] = "image/jpeg",
            [".gif"] = "image/gif",
            [".webp"] = "image/webp",
            [".txt"] = "text/plain",
            [".log"] = "text/plain",
            [".csv"] = "text/csv",
            [".json"] = "application/json",
            [".xml"] = "application/xml",
            [".zip"] = "application/zip",
            [".gz"] = "application/gzip",
            [".pdf"] = "application/pdf",
            [".mp4"] = "video/mp4",
            [".wav"] = "audio/wav",
        };

        internal static string GuessContentType(string fileName)
        {
            var ext = Path.GetExtension(fileName ?? "");
            return ext.Length > 0 && KnownTypes.TryGetValue(ext, out var type) ? type : "application/octet-stream";
        }

        internal static string TargetPath(AttachmentTarget target)
        {
            switch (target)
            {
                case AttachmentTarget.Feedback: return "feedback";
                case AttachmentTarget.Support: return "support";
                case AttachmentTarget.Errors: return "errors";
                default: throw new ArgumentOutOfRangeException(nameof(target));
            }
        }
    }

    /// <summary>A file the Feedback Center stored.</summary>
    public sealed class Attachment
    {
        public string Id { get; internal set; }
        public string FileName { get; internal set; }
        public string ContentType { get; internal set; }
        public long Size { get; internal set; }
        public string Sha256 { get; internal set; }
    }

    /// <summary>A file that could not be attached, and why.</summary>
    public sealed class FailedAttachment
    {
        internal FailedAttachment(string fileName, FeedbackException error)
        {
            FileName = fileName;
            Error = error;
        }

        public string FileName { get; }
        public FeedbackException Error { get; }
    }

    /// <summary>
    /// The id of the feedback or support request that was sent, and what happened to its
    /// files. Converts to the id <c>string</c>, so <c>string id = await client.SendFeedbackAsync(…)</c> works.
    /// </summary>
    public sealed class SentItem
    {
        internal SentItem(string id, IReadOnlyList<Attachment> attachments, IReadOnlyList<FailedAttachment> failed)
        {
            Id = id;
            Attachments = attachments;
            FailedAttachments = failed;
        }

        /// <summary>The new ticket's id.</summary>
        public string Id { get; }

        /// <summary>The files that were stored.</summary>
        public IReadOnlyList<Attachment> Attachments { get; }

        /// <summary>
        /// The files that were not stored, each with its error. The item itself was sent,
        /// so a failed file never throws.
        /// </summary>
        public IReadOnlyList<FailedAttachment> FailedAttachments { get; }

        public static implicit operator string(SentItem item) => item?.Id;

        public override string ToString() => Id;
    }
}
