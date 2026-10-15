using System;
using System.Collections.Generic;
using System.Threading;
using HiroAi.Client;
using HiroAi.Model;
using HiroAi.Streaming;

namespace HiroAi.Api
{
    /// <summary>
    /// The streaming halves of the workflow run endpoints; the generated methods buffer the whole
    /// SSE body into an untyped <c>Object</c>.
    /// </summary>
    public partial class WorkflowApi
    {
        /// <summary>
        /// Runs the agent's workflow (<c>POST /v1/agents/{agent_id}/workflow/stream</c>), yielding
        /// one raw SSE frame per event as it arrives.
        /// </summary>
        /// <param name="source">Optional <c>source</c> query value, as the generated method takes it.</param>
        public IAsyncEnumerable<(string EventName, string Data)> StreamWorkflowAsync(
            Guid agentId,
            WorkflowExecuteRequest workflowExecuteRequest,
            string source = null,
            CancellationToken cancellationToken = default)
        {
            var options = new RequestOptions { Data = workflowExecuteRequest };
            options.PathParameters.Add("agent_id", ClientUtils.ParameterToString(agentId));
            if (source != null)
            {
                options.QueryParameters.Add(ClientUtils.ParameterToMultiMap("", "source", source));
            }
            return SseCall.Open(this.Client, this.Configuration,
                "/v1/agents/{agent_id}/workflow/stream", options, cancellationToken);
        }

        /// <summary>
        /// Reattaches to a run (<c>GET .../workflow/executions/{execution_id}/stream</c>), replaying
        /// every buffered event after <paramref name="fromEventId"/> and then following live ones.
        /// </summary>
        public IAsyncEnumerable<(string EventName, string Data)> StreamWorkflowExecutionAsync(
            Guid agentId,
            Guid executionId,
            int? fromEventId = null,
            CancellationToken cancellationToken = default)
        {
            var options = new RequestOptions();
            options.PathParameters.Add("agent_id", ClientUtils.ParameterToString(agentId));
            options.PathParameters.Add("execution_id", ClientUtils.ParameterToString(executionId));
            if (fromEventId != null)
            {
                options.QueryParameters.Add(ClientUtils.ParameterToMultiMap("", "fromEventId", fromEventId));
            }
            return SseCall.Open(this.Client, this.Configuration,
                "/v1/agents/{agent_id}/workflow/executions/{execution_id}/stream", options, cancellationToken);
        }
    }
}
