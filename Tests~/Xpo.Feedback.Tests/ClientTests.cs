using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Xpo.Feedback.Tests
{
    public class ClientTests
    {
        private static (FeedbackClient client, FakeTransport transport) Make(Action<FeedbackClientOptions> configure = null)
        {
            var transport = new FakeTransport();
            var options = new FeedbackClientOptions
            {
                Key = "test-key",
                BaseUrl = "https://feedback.example/",
                Release = "1.4.0",
                Environment = "test",
                Transport = transport,
            };
            configure?.Invoke(options);
            var client = new FeedbackClient(options) { Delay = _ => Task.CompletedTask };
            return (client, transport);
        }

        [Fact]
        public async Task SendsFeedback()
        {
            var (client, transport) = Make(o => o.Context = new Dictionary<string, object> { ["build"] = "steam" });
            client.SetUser(new EndUser(id: "p-42", name: "Dana"));
            transport.Respond(201, "{\"id\":\"9b1\"}");

            var id = await client.SendFeedbackAsync(new UserFeedback("הקפיצה בשלב 3 קשה מדי")
            {
                Rating = 4,
                Category = "idea",
                Metadata = new Dictionary<string, object> { ["level"] = 3, ["score"] = 1250.5 },
            });

            Assert.Equal("9b1", id);
            var request = transport.Requests[0];
            Assert.Equal("POST", request.Method);
            Assert.Equal("https://feedback.example/v1/feedback", request.Url);
            Assert.Equal("Bearer test-key", request.Headers["Authorization"]);

            var body = transport.Body(0);
            Assert.Equal("הקפיצה בשלב 3 קשה מדי", body["message"]);
            Assert.Equal(4.0, body["rating"]);
            Assert.Equal("idea", body["category"]);
            var user = (Dictionary<string, object>)body["user"];
            Assert.Equal("p-42", user["id"]);
            Assert.False(user.ContainsKey("email")); // nulls are omitted
            var context = (Dictionary<string, object>)body["context"];
            Assert.Equal("1.4.0", context["app_version"]);
            Assert.Equal("steam", context["build"]);
            Assert.StartsWith("xpo-feedback-csharp/", (string)context["sdk"]);
            Assert.Equal(1250.5, ((Dictionary<string, object>)body["metadata"])["score"]);
        }

        [Fact]
        public async Task ValidatesInputBeforeSending()
        {
            var (client, transport) = Make();
            await Assert.ThrowsAsync<ArgumentException>(() => client.SendFeedbackAsync(" "));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.SendFeedbackAsync("hi", rating: 6));
            await Assert.ThrowsAsync<ArgumentException>(() => client.RequestSupportAsync("", "message"));
            Assert.Empty(transport.Requests);
        }

        [Fact]
        public async Task ServerValidationErrorsAreReadable()
        {
            var (client, transport) = Make();
            transport.Respond(422, "{\"detail\":[{\"loc\":[\"body\",\"message\"],\"msg\":\"String should have at most 10000 characters\"}]}");
            var ex = await Assert.ThrowsAsync<FeedbackException>(() => client.SendFeedbackAsync("hi"));
            Assert.Equal(422, ex.Status);
            Assert.Equal("422: message: String should have at most 10000 characters", ex.Message);
            Assert.Single(transport.Requests); // not retried
        }

        [Fact]
        public async Task RetriesServerErrorsAndRateLimits()
        {
            var (client, transport) = Make();
            transport.Respond(503);
            transport.Respond(429, "{\"detail\":\"Rate limit exceeded\"}");
            transport.Respond(201, "{\"id\":\"third-time\"}");
            Assert.Equal("third-time", await client.SendFeedbackAsync("hi"));
            Assert.Equal(3, transport.Requests.Count);
        }

        [Fact]
        public async Task GivesUpWhenOffline()
        {
            var (client, transport) = Make(o => o.Retries = 1);
            transport.Respond(0);
            transport.Respond(0);
            var ex = await Assert.ThrowsAsync<FeedbackException>(() => client.SendFeedbackAsync("hi"));
            Assert.True(ex.IsNetworkError);
            Assert.Null(ex.Status);
            Assert.Equal(2, transport.Requests.Count);
        }

        [Fact]
        public async Task DoesNotRetryAuthErrors()
        {
            var (client, transport) = Make();
            transport.Respond(401, "{\"detail\":\"Key has been revoked\"}");
            var ex = await Assert.ThrowsAsync<FeedbackException>(() => client.RequestSupportAsync("Can't log in", "Help"));
            Assert.Equal(401, ex.Status);
            Assert.Contains("revoked", ex.Message);
            Assert.Single(transport.Requests);
        }

        [Fact]
        public async Task ReadsKeyInfo()
        {
            var (client, transport) = Make();
            transport.Respond(200, "{\"key_id\":\"k1\",\"application\":\"space-miner\",\"application_name\":\"Space Miner\",\"customer\":null,\"kind\":\"public\",\"capabilities\":[\"feedback\",\"errors\"]}");
            var info = await client.GetKeyInfoAsync();
            Assert.Equal("GET", transport.Requests[0].Method);
            Assert.Null(transport.Requests[0].Body);
            Assert.Equal("space-miner", info.Application);
            Assert.Null(info.Customer);
            Assert.True(info.Can("Feedback"));
            Assert.False(info.Can("support"));
        }

        [Fact]
        public async Task CapturesExceptionsWithInnerExceptionsAndBreadcrumbs()
        {
            var (client, transport) = Make();
            client.AddBreadcrumb("Entered level 3", "navigation");
            Exception error;
            try
            {
                try
                {
                    throw new FormatException("save file 17 is corrupt");
                }
                catch (Exception inner)
                {
                    throw new InvalidOperationException("Could not load game", inner);
                }
            }
            catch (Exception ex)
            {
                error = ex;
            }

            var id = await client.CaptureExceptionAsync(error, new CaptureOptions { Level = ErrorLevel.Fatal });
            Assert.Equal("ok", id);
            Assert.EndsWith("/v1/errors", transport.Requests[0].Url);
            var body = transport.Body(0);
            Assert.Equal("InvalidOperationException", body["type"]);
            Assert.Equal("Could not load game", body["message"]);
            Assert.Equal("fatal", body["level"]);
            Assert.Equal("1.4.0", body["release"]);
            Assert.Equal("test", body["environment"]);
            Assert.Contains("--- Caused by System.FormatException ---", (string)body["stacktrace"]);
            Assert.DoesNotContain("corrupt", (string)body["stacktrace"]);
            var metadata = (Dictionary<string, object>)body["metadata"];
            Assert.Equal("System.FormatException: save file 17 is corrupt", ((List<object>)metadata["inner_exceptions"])[0]);
            var crumbs = (List<object>)body["breadcrumbs"];
            Assert.Equal("Entered level 3", ((Dictionary<string, object>)crumbs[0])["message"]);
        }

        [Fact]
        public async Task CaptureNeverThrows()
        {
            var (client, transport) = Make(o => o.Retries = 0);
            transport.Respond(0);
            Assert.Null(await client.CaptureMessageAsync("Low memory", ErrorLevel.Warning));
            Assert.Equal("warning", transport.Body(0)["level"]);
            Assert.Null(await client.CaptureExceptionAsync(null));
        }

        [Fact]
        public async Task KeepsOnlyTheLatestBreadcrumbs()
        {
            var (client, transport) = Make(o => o.MaxBreadcrumbs = 3);
            for (var i = 0; i < 10; i++) client.AddBreadcrumb("step " + i);
            await client.CaptureMessageAsync("x");
            var crumbs = (List<object>)transport.Body(0)["breadcrumbs"];
            Assert.Equal(3, crumbs.Count);
            Assert.Equal("step 7", ((Dictionary<string, object>)crumbs[0])["message"]);
        }

        [Fact]
        public async Task ErrorsCapturedOnOtherThreadsAreSentByPump()
        {
            var (client, transport) = Make();
            client.AddBreadcrumb("before");
            await Task.Run(() => client.EnqueueError("NullReferenceException", "Object reference not set", "Player.Update ()", ErrorLevel.Error));
            Assert.Empty(transport.Requests);
            client.Pump(DateTimeOffset.UtcNow);
            await WaitFor(() => transport.Requests.Count == 1);
            var body = transport.Body(0);
            Assert.Equal("NullReferenceException", body["type"]);
            Assert.Equal("Player.Update ()", body["stacktrace"]);
            Assert.Single((List<object>)body["breadcrumbs"]);
        }

        [Fact]
        public async Task BatchesAnalytics()
        {
            var (client, transport) = Make(o => o.BatchSize = 3);
            client.SetUser(new EndUser("p-1"));
            client.Track("level_started", new Dictionary<string, object> { ["level"] = 1 });
            client.Track("level_started", new Dictionary<string, object> { ["level"] = 2 });
            client.Pump(DateTimeOffset.UtcNow);
            Assert.Empty(transport.Requests); // not full, not due yet

            client.Track("level_failed", userId: "other");
            client.Pump(DateTimeOffset.UtcNow);
            await WaitFor(() => transport.Requests.Count == 1);
            Assert.EndsWith("/v1/events", transport.Requests[0].Url);
            var events = (List<object>)transport.Body(0)["events"];
            Assert.Equal(3, events.Count);
            var first = (Dictionary<string, object>)events[0];
            Assert.Equal("p-1", first["user_id"]);
            Assert.Equal(client.AnonymousId, first["anonymous_id"]);
            Assert.Equal(client.SessionId, first["session_id"]);
            Assert.Equal("other", ((Dictionary<string, object>)events[2])["user_id"]);
            Assert.Equal(0, client.QueuedEvents);
        }

        [Fact]
        public async Task FlushesAfterTheInterval()
        {
            var (client, transport) = Make(o => o.FlushInterval = TimeSpan.FromSeconds(10));
            client.Track("opened_menu");
            client.Pump(DateTimeOffset.UtcNow + TimeSpan.FromSeconds(5));
            Assert.Empty(transport.Requests);
            client.Pump(DateTimeOffset.UtcNow + TimeSpan.FromSeconds(11));
            await WaitFor(() => transport.Requests.Count == 1);
        }

        [Fact]
        public async Task KeepsEventsWhileOfflineAndDropsRejectedBatches()
        {
            var (client, transport) = Make(o => o.Retries = 0);
            transport.Respond(0);
            client.Track("a");
            await client.FlushAsync();
            Assert.Equal(1, client.QueuedEvents); // kept for later

            // Offline backoff: a pump right away doesn't retry.
            client.Track("b");
            client.Pump(DateTimeOffset.UtcNow);
            Assert.Single(transport.Requests);

            transport.Respond(403, "{\"detail\":\"This key does not have the 'analytics' capability\"}");
            await client.FlushAsync();
            Assert.Equal(0, client.QueuedEvents); // rejected outright, so dropped
        }

        [Fact]
        public async Task CloseFlushesAndStopsTracking()
        {
            var (client, transport) = Make();
            client.Track("quit");
            await client.CloseAsync();
            Assert.Single(transport.Requests);
            client.Track("after");
            Assert.Equal(0, client.QueuedEvents);
        }

        [Fact]
        public void RequiresKeyAndUrl()
        {
            Assert.Throws<ArgumentException>(() => new FeedbackClient(new FeedbackClientOptions { BaseUrl = "https://x" }));
            Assert.Throws<ArgumentException>(() => new FeedbackClient(new FeedbackClientOptions { Key = "k" }));
        }

        [Fact]
        public void ThrottlesRepeatedAndExcessiveReports()
        {
            var throttle = new ReportThrottle(3, TimeSpan.FromMinutes(1));
            var t = DateTimeOffset.UtcNow;
            Assert.True(throttle.Allow("A", t));
            Assert.False(throttle.Allow("A", t.AddSeconds(1)));   // same error again
            Assert.True(throttle.Allow("B", t.AddSeconds(2)));
            Assert.True(throttle.Allow("C", t.AddSeconds(3)));
            Assert.False(throttle.Allow("D", t.AddSeconds(4)));   // 3 per minute
            Assert.True(throttle.Allow("A", t.AddSeconds(61)));   // window passed
        }

        private static async Task WaitFor(Func<bool> condition)
        {
            for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(10);
            Assert.True(condition());
        }
    }

    public class JsonTests
    {
        [Fact]
        public void SerializesWithInvariantCultureAndEscapes()
        {
            var previous = CultureInfo.CurrentCulture;
            CultureInfo.CurrentCulture = new CultureInfo("de-DE"); // decimal comma
            try
            {
                var json = Json.Serialize(new Dictionary<string, object>
                {
                    ["f"] = 1.5f,
                    ["d"] = 0.1,
                    ["nan"] = double.NaN,
                    ["n"] = null,
                    ["s"] = "quote \" slash \\ tab\t line\n\u0001 שלום",
                    ["list"] = new object[] { 1, true, "x" },
                    ["when"] = new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.FromHours(2)),
                    ["level"] = ErrorLevel.Warning,
                });
                Assert.Equal(
                    "{\"f\":1.5,\"d\":0.1,\"nan\":null,\"s\":\"quote \\\" slash \\\\ tab\\t line\\n\\u0001 שלום\",\"list\":[1,true,\"x\"],\"when\":\"2026-12-08T08:00:00.000Z\",\"level\":\"Warning\"}",
                    json);
            }
            finally
            {
                CultureInfo.CurrentCulture = previous;
            }
        }

        [Fact]
        public void ParsesWhatItWrites()
        {
            var value = (Dictionary<string, object>)Json.Parse(" {\"a\": [1, -2.5e3, \"\\u05e9\\n\", null, false, {}], \"b\": {\"c\": \"d\"}} ");
            var a = (List<object>)value["a"];
            Assert.Equal(1.0, a[0]);
            Assert.Equal(-2500.0, a[1]);
            Assert.Equal("ש\n", a[2]);
            Assert.Null(a[3]);
            Assert.Equal(false, a[4]);
            Assert.Equal("d", ((Dictionary<string, object>)value["b"])["c"]);
            Assert.Throws<FormatException>(() => Json.Parse("{\"a\":1} x"));
            Assert.Throws<FormatException>(() => Json.Parse("{\"a\""));
        }
    }
}
