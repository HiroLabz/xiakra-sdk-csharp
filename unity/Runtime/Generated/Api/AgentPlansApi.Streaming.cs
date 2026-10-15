using System;
using System.Collections.Generic;
using System.Threading;
using HiroAi.Client;
using HiroAi.Streaming;

namespace HiroAi.Api
{
    /// <summary>
    /// The streaming half of <c>GET /v1/agents/{agent_id}/plans/{plan_id}/ledger/stream</c>; the
    /// generated method waits for the whole (open-ended) SSE body.
    /// </summary>
    public partial class AgentPlansApi
    {
        /// <summary>
        /// Tails a plan's ledger, yielding one raw SSE frame per step transition until cancelled or
        /// the server closes the stream. An unknown or foreign plan raises <see cref="ApiException"/> (404).
        /// </summary>
        public IAsyncEnumerable<(string EventName, string Data)> StreamLedgerAsync(
            Guid agentId,
            Guid planId,
            CancellationToken cancellationToken = default)
        {
            var options = new RequestOptions();
            options.PathParameters.Add("agent_id", ClientUtils.ParameterToString(agentId));
            options.PathParameters.Add("plan_id", ClientUtils.ParameterToString(planId));
            return SseCall.Open(this.Client, this.Configuration,
                "/v1/agents/{agent_id}/plans/{plan_id}/ledger/stream", options, cancellationToken);
        }
    }
}
