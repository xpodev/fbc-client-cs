using System;
using System.Collections.Generic;
using System.Threading.Tasks;

#if !UNITY_5_3_OR_NEWER
using System.Net.Http;
using System.Text;
#endif

namespace Xpo.Feedback
{
    /// <summary>An HTTP request the client wants to send.</summary>
    public sealed class TransportRequest
    {
        public string Method { get; set; }
        public string Url { get; set; }

        /// <summary>JSON body, or null for none.</summary>
        public string Body { get; set; }

        /// <summary>
        /// Binary body (an attachment upload), or null. Sent instead of <see cref="Body"/>,
        /// with <see cref="ContentType"/>. Custom transports must send it to support attachments.
        /// </summary>
        public byte[] RawBody { get; set; }

        /// <summary>Media type of <see cref="RawBody"/>.</summary>
        public string ContentType { get; set; }

        public IReadOnlyDictionary<string, string> Headers { get; set; }
        public TimeSpan Timeout { get; set; }
    }

    /// <summary>The outcome of a <see cref="TransportRequest"/>.</summary>
    public sealed class TransportResponse
    {
        /// <summary>HTTP status code, or 0 when no response arrived (offline, DNS, timeout…).</summary>
        public int Status { get; set; }

        public string Body { get; set; }

        /// <summary>Why no response arrived, when <see cref="Status"/> is 0.</summary>
        public string Error { get; set; }
    }

    /// <summary>
    /// Sends HTTP requests. The default is UnityWebRequest inside Unity (works on every
    /// platform, WebGL included) and HttpClient elsewhere. Replace it for tests or proxies.
    /// </summary>
    public interface IFeedbackTransport
    {
        /// <summary>Send the request. Must not throw: report failures with Status 0.</summary>
        Task<TransportResponse> SendAsync(TransportRequest request);
    }

#if !UNITY_5_3_OR_NEWER
    /// <summary>Default transport outside Unity (.NET 6+, .NET Framework 4.7.2+, Mono).</summary>
    public sealed class HttpClientTransport : IFeedbackTransport
    {
        private static readonly HttpClient SharedClient = new HttpClient { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
        private readonly HttpClient _http;

        public HttpClientTransport(HttpClient http = null)
        {
            _http = http ?? SharedClient;
        }

        public async Task<TransportResponse> SendAsync(TransportRequest request)
        {
            using (var cts = new System.Threading.CancellationTokenSource(request.Timeout))
            using (var message = new HttpRequestMessage(new HttpMethod(request.Method), request.Url))
            {
                if (request.RawBody != null)
                {
                    message.Content = new ByteArrayContent(request.RawBody);
                    message.Content.Headers.TryAddWithoutValidation("Content-Type", request.ContentType ?? "application/octet-stream");
                }
                else if (request.Body != null)
                    message.Content = new StringContent(request.Body, Encoding.UTF8, "application/json");
                if (request.Headers != null)
                    foreach (var header in request.Headers)
                        message.Headers.TryAddWithoutValidation(header.Key, header.Value);
                try
                {
                    using (var response = await _http.SendAsync(message, cts.Token).ConfigureAwait(false))
                    {
                        var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        return new TransportResponse { Status = (int)response.StatusCode, Body = body };
                    }
                }
                catch (OperationCanceledException)
                {
                    return new TransportResponse { Status = 0, Error = "Timed out" };
                }
                catch (Exception ex)
                {
                    return new TransportResponse { Status = 0, Error = ex.GetBaseException().Message };
                }
            }
        }
    }
#endif
}
