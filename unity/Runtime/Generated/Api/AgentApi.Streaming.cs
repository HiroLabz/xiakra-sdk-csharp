using System.Collections.Generic;
using System.Threading;
using HiroAi.Client;
using HiroAi.Model;
using HiroAi.Streaming;

namespace HiroAi.Api
{
    /// <summary>
    /// The streaming half of <c>POST /v1/agent/stream</c>; the generated
    /// <c>StreamV1AgentStreamPostAsync</c> buffers the whole SSE body into an untyped <c>Object</c>.
    /// </summary>
    public partial class AgentApi
    {
        /// <summary>
        /// Streams an agent invocation (the <c>/invoke</c> contract), yielding one raw SSE frame per
        /// named event as it arrives. Errors before the stream opens raise <see cref="ApiException"/>;
        /// failures after it opens arrive as frames.
        /// </summary>
        /// <param name="invokeRequest">The same request <c>/v1/agent/invoke</c> takes.</param>
        /// <param name="idempotencyKey">Optional <c>Idempotency-Key</c> header.</param>
        /// <param name="cancellationToken">Cancellation Token to cancel the request.</param>
        public IAsyncEnumerable<(string EventName, string Data)> StreamAgentAsync(
            InvokeRequest invokeRequest,
            string idempotencyKey = null,
            CancellationToken cancellationToken = default)
        {
            var options = new RequestOptions { Data = invokeRequest };
            if (idempotencyKey != null)
            {
                options.HeaderParameters.Add("Idempotency-Key", idempotencyKey);
            }
            return SseCall.Open(this.Client, this.Configuration, "/v1/agent/stream", options, cancellationToken);
        }
    }
}
