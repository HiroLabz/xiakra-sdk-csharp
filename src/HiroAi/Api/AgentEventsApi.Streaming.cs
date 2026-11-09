using System;
using System.Collections.Generic;
using System.Threading;
using HiroAi.Client;
using HiroAi.Streaming;

namespace HiroAi.Api
{
    /// <summary>
    /// The streaming halves of <c>GET /v1/events/stream</c> and
    /// <c>GET /v1/agents/{agent_id}/events/stream</c>; the generated methods wait for the whole
    /// (open-ended) SSE body.
    /// </summary>
    /// <remarks>
    /// Each frame's <c>Data</c> is an <c>AgentEventOut</c> whose <c>seq</c> equals the SSE event id,
    /// so pass the last <c>seq</c> seen as <c>lastEventId</c> to resume.
    /// </remarks>
    public partial class AgentEventsApi
    {
        /// <summary>
        /// Tails every signal in the workspace (event name <c>agent_event</c>) until cancelled or the
        /// server closes the stream. Without <paramref name="lastEventId"/> the stream starts live.
        /// </summary>
        public IAsyncEnumerable<(string EventName, string Data)> StreamEventsAsync(
            string lastEventId = null,
            CancellationToken cancellationToken = default)
        {
            return SseCall.Open(this.Client, this.Configuration,
                "/v1/events/stream", Options(lastEventId), cancellationToken);
        }

        /// <summary>
        /// Tails one agent's signals, the same frames as <see cref="StreamEventsAsync"/>.
        /// </summary>
        public IAsyncEnumerable<(string EventName, string Data)> StreamAgentEventsAsync(
            Guid agentId,
            string lastEventId = null,
            CancellationToken cancellationToken = default)
        {
            var options = Options(lastEventId);
            options.PathParameters.Add("agent_id", ClientUtils.ParameterToString(agentId));
            return SseCall.Open(this.Client, this.Configuration,
                "/v1/agents/{agent_id}/events/stream", options, cancellationToken);
        }

        static RequestOptions Options(string lastEventId)
        {
            var options = new RequestOptions();
            if (lastEventId != null)
            {
                options.HeaderParameters.Add("Last-Event-ID", lastEventId);
            }
            return options;
        }
    }
}
