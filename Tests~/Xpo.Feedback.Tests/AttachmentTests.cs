using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Xunit;

namespace Xpo.Feedback.Tests
{
    public class AttachmentTests
    {
        private static (FeedbackClient client, FakeTransport transport) Make(Action<FeedbackClientOptions> configure = null)
        {
            var transport = new FakeTransport();
            var options = new FeedbackClientOptions { Key = "test-key", BaseUrl = "https://feedback.example/", Transport = transport };
            configure?.Invoke(options);
            var client = new FeedbackClient(options) { Delay = _ => Task.CompletedTask };
            return (client, transport);
        }


        private static string Stored(string name, int size = 3) =>
            "{\"id\":\"att-" + name + "\",\"filename\":\"" + name + "\",\"content_type\":\"x/y\",\"size\":" + size + ",\"sha256\":\"00\"}";

        [Fact]
        public async Task UploadsAnAttachment()
        {
            var (client, transport) = Make();
            transport.Respond(201, Stored("run 42.replay", 2));

            var stored = await client.UploadAttachmentAsync(AttachmentTarget.Feedback, "item-1", new FileAttachment("run 42.replay", new byte[] { 0, 1 }));

            Assert.Equal("att-run 42.replay", stored.Id);
            Assert.Equal(2, stored.Size);
            var request = transport.Requests[0];
            Assert.Equal("POST", request.Method);
            Assert.Equal("https://feedback.example/v1/feedback/item-1/attachments?filename=run%2042.replay", request.Url);
            Assert.Equal(new byte[] { 0, 1 }, request.RawBody);
            Assert.Null(request.Body);
            Assert.Equal("application/octet-stream", request.ContentType);
            Assert.Equal("Bearer test-key", request.Headers["Authorization"]);
            Assert.Equal(TimeSpan.FromMinutes(2), request.Timeout);
        }

        [Fact]
        public void GuessesContentTypes()
        {
            Assert.Equal("image/png", new FileAttachment("Shot.PNG", new byte[0]).ContentType);
            Assert.Equal("application/x-custom", new FileAttachment("a.png", new byte[0], "application/x-custom").ContentType);
            var log = FileAttachment.FromText("game.log", "שלום");
            Assert.Equal("text/plain; charset=utf-8", log.ContentType);
            Assert.Equal(System.Text.Encoding.UTF8.GetBytes("שלום"), log.Data);
            Assert.Equal("application/json", FileAttachment.FromText("state.json", "{}").ContentType);
            Assert.Throws<ArgumentException>(() => new FileAttachment(" ", new byte[0]));
        }

        [Fact]
        public void ReadsAFileThatIsStillOpenForWriting()
        {
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "xpo-" + Guid.NewGuid().ToString("N") + ".log");
            try
            {
                using (var writer = new System.IO.FileStream(path, System.IO.FileMode.Create, System.IO.FileAccess.Write, System.IO.FileShare.Read))
                {
                    writer.Write(new byte[] { 65, 66 }, 0, 2);
                    writer.Flush();
                    var file = FileAttachment.FromFile(path);
                    Assert.Equal(new byte[] { 65, 66 }, file.Data);
                    Assert.Equal("text/plain", file.ContentType);
                    Assert.EndsWith(".log", file.FileName);
                }
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        }

        [Fact]
        public async Task SendsFeedbackThenItsFilesAndReportsFailures()
        {
            var (client, transport) = Make();
            transport.Respond(201, "{\"id\":\"fb-1\"}");
            transport.Respond(201, Stored("a.sav"));
            transport.Respond(403, "{\"detail\":\"This key does not have the 'attachments' capability\"}");

            var sent = await client.SendFeedbackAsync(new UserFeedback("Crashed")
            {
                Attachments = new[] { new FileAttachment("a.sav", new byte[] { 1 }), FileAttachment.FromText("b.log", "x") },
            });

            string id = sent;
            Assert.Equal("fb-1", id);
            Assert.Equal("fb-1", sent.ToString());
            Assert.Single(sent.Attachments);
            Assert.Equal("a.sav", sent.Attachments[0].FileName);
            var failed = Assert.Single(sent.FailedAttachments);
            Assert.Equal("b.log", failed.FileName);
            Assert.Equal(403, failed.Error.Status);
            Assert.Equal("https://feedback.example/v1/feedback/fb-1/attachments?filename=a.sav", transport.Requests[1].Url);
            Assert.Equal("https://feedback.example/v1/feedback/fb-1/attachments?filename=b.log", transport.Requests[2].Url);
        }

        [Fact]
        public async Task AttachesFilesToSupportRequests()
        {
            var (client, transport) = Make();
            transport.Respond(201, "{\"id\":\"t-9\"}");
            transport.Respond(201, Stored("save.dat"));

            var sent = await client.RequestSupportAsync(new SupportRequest("Lost save", "Help")
            {
                Attachments = new List<FileAttachment> { new FileAttachment("save.dat", new byte[] { 7 }) },
            });

            Assert.Equal("t-9", sent.Id);
            Assert.Empty(sent.FailedAttachments);
            Assert.Equal("https://feedback.example/v1/support/t-9/attachments?filename=save.dat", transport.Requests[1].Url);
        }

        [Fact]
        public async Task AttachesFilesToErrorsWithoutThrowing()
        {
            var (client, transport) = Make(o => o.Retries = 0);
            transport.Respond(201, "{\"id\":\"ev-7\",\"group_id\":\"g\"}");
            transport.Respond(413, "{\"detail\":\"too big\"}");

            var id = await client.CaptureExceptionAsync(new InvalidOperationException("boom"), new CaptureOptions
            {
                Attachments = new[] { FileAttachment.FromText("game.log", "log") },
            });

            Assert.Equal("ev-7", id);
            Assert.Equal("https://feedback.example/v1/errors/ev-7/attachments?filename=game.log", transport.Requests[1].Url);
        }

        [Fact]
        public async Task FailedUploadThrowsFeedbackException()
        {
            var (client, transport) = Make();
            transport.Respond(409, "{\"detail\":\"An item can have at most 5 attachments\"}");
            var error = await Assert.ThrowsAsync<FeedbackException>(() =>
                client.UploadAttachmentAsync(AttachmentTarget.Support, "x", new FileAttachment("a", new byte[] { 1 })));
            Assert.Equal(409, error.Status);
        }
    }
}
