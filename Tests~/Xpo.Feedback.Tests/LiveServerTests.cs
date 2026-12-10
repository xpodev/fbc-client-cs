using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Xunit;

namespace Xpo.Feedback.Tests
{
    /// <summary>
    /// End-to-end against a running Feedback Center. Runs only when FBC_TEST_URL and
    /// FBC_TEST_KEY (a key with every capability) are set; otherwise it does nothing.
    /// </summary>
    public class LiveServerTests
    {
        [Fact]
        public async Task TalksToARealServer()
        {
            var url = Environment.GetEnvironmentVariable("FBC_TEST_URL");
            var key = Environment.GetEnvironmentVariable("FBC_TEST_KEY");
            if (string.IsNullOrEmpty(url) || string.IsNullOrEmpty(key)) return;

            using var client = new FeedbackClient(new FeedbackClientOptions { Key = key, BaseUrl = url, Release = "0.1.0-test" });
            var info = await client.GetKeyInfoAsync();
            Assert.True(info.Can("feedback"));

            client.SetUser(new EndUser("player-7", name: "Tester"));
            client.AddBreadcrumb("Opened the feedback form", "ui");
            Assert.NotNull(await client.SendFeedbackAsync(new UserFeedback("The C# SDK works! הקפיצה קשה")
            {
                Rating = 5,
                Category = "praise",
                Metadata = new Dictionary<string, object> { ["level"] = 3 },
            }));
            var sent = await client.SendFeedbackAsync(new UserFeedback("With a screenshot")
            {
                Attachments = new[] { new FileAttachment("screen.png", new byte[] { 0x89, 0x50, 0x4E, 0x47 }) },
            });
            Assert.Empty(sent.FailedAttachments);
            Assert.Equal(4, Assert.Single(sent.Attachments).Size);
            Assert.NotNull(await client.RequestSupportAsync("Purchase missing", "I bought coins but didn't get them"));
            Assert.NotNull(await client.CaptureExceptionAsync(new InvalidOperationException("Test exception from the C# SDK")));
            client.Track("sdk_test", new Dictionary<string, object> { ["ok"] = true });
            await client.FlushAsync();
            Assert.Equal(0, client.QueuedEvents);

            var bad = await Assert.ThrowsAsync<FeedbackException>(() => client.SendFeedbackAsync(new string('x', 10_001)));
            Assert.Equal(422, bad.Status);
        }
    }
}
