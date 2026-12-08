using System.Collections.Generic;
using System.Threading.Tasks;
using Xpo.Feedback;

namespace Xpo.Feedback.Tests
{
    /// <summary>Records requests and answers with queued responses (default: 201 with an id).</summary>
    internal sealed class FakeTransport : IFeedbackTransport
    {
        public readonly List<TransportRequest> Requests = new List<TransportRequest>();
        public readonly Queue<TransportResponse> Responses = new Queue<TransportResponse>();

        public void Respond(int status, string body = null) =>
            Responses.Enqueue(new TransportResponse { Status = status, Body = body, Error = status == 0 ? "offline" : null });

        public Task<TransportResponse> SendAsync(TransportRequest request)
        {
            lock (Requests) Requests.Add(request);
            TransportResponse response;
            lock (Responses)
                response = Responses.Count > 0 ? Responses.Dequeue() : new TransportResponse { Status = 201, Body = "{\"id\":\"ok\"}" };
            return Task.FromResult(response);
        }

        public Dictionary<string, object> Body(int index) => (Dictionary<string, object>)Json.Parse(Requests[index].Body);
    }
}
