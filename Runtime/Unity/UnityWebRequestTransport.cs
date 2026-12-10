#if UNITY_5_3_OR_NEWER
using System;
using System.Text;
using System.Threading.Tasks;
using UnityEngine.Networking;

namespace Xpo.Feedback
{
    /// <summary>
    /// Default transport in Unity. Uses UnityWebRequest, which works on every platform
    /// (including WebGL, where HttpClient doesn't). Requests always start on the main
    /// thread, so the client can be called from any thread.
    /// </summary>
    public sealed class UnityWebRequestTransport : IFeedbackTransport
    {
        public Task<TransportResponse> SendAsync(TransportRequest request)
        {
            var tcs = new TaskCompletionSource<TransportResponse>();
            FeedbackRunner.RunOnMainThread(() => Start(request, tcs));
            return tcs.Task;
        }

        private static void Start(TransportRequest request, TaskCompletionSource<TransportResponse> tcs)
        {
            UnityWebRequest www = null;
            try
            {
                www = new UnityWebRequest(request.Url, request.Method)
                {
                    downloadHandler = new DownloadHandlerBuffer(),
                    timeout = Math.Max(1, (int)Math.Ceiling(request.Timeout.TotalSeconds)),
                };
                if (request.RawBody != null)
                {
                    var type = request.ContentType ?? "application/octet-stream";
                    www.uploadHandler = new UploadHandlerRaw(request.RawBody) { contentType = type };
                    www.SetRequestHeader("Content-Type", type);
                }
                else if (request.Body != null)
                {
                    www.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(request.Body)) { contentType = "application/json" };
                    www.SetRequestHeader("Content-Type", "application/json");
                }
                if (request.Headers != null)
                    foreach (var header in request.Headers)
                        www.SetRequestHeader(header.Key, header.Value);

                var pending = www;
                www.SendWebRequest().completed += _ =>
                {
                    try
                    {
                        tcs.TrySetResult(ToResponse(pending));
                    }
                    finally
                    {
                        pending.Dispose();
                    }
                };
            }
            catch (Exception ex)
            {
                www?.Dispose();
                tcs.TrySetResult(new TransportResponse { Status = 0, Error = ex.Message });
            }
        }

        private static TransportResponse ToResponse(UnityWebRequest www)
        {
            // No HTTP response at all: offline, DNS failure, timeout, blocked by CORS.
            if (www.result == UnityWebRequest.Result.ConnectionError || www.responseCode == 0)
                return new TransportResponse { Status = 0, Error = www.error ?? "No response" };
            return new TransportResponse
            {
                Status = (int)www.responseCode,
                Body = www.downloadHandler?.text,
            };
        }
    }
}
#endif
