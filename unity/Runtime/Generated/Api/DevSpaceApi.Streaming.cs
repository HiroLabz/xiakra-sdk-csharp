using System;
using System.Collections.Generic;
using System.Threading;
using HiroAi.Client;
using HiroAi.Streaming;

namespace HiroAi.Api
{
    /// <summary>
    /// The streaming half of <c>GET /v1/dev-space/projects/{dev_project_id}/changes/stream</c>; the
    /// generated method waits for the whole (open-ended) SSE body.
    /// </summary>
    public partial class DevSpaceApi
    {
        /// <summary>
        /// Tails a dev-space project's file changes, yielding one raw SSE frame on connect and one
        /// per write until cancelled or the server closes the stream.
        /// </summary>
        /// <param name="since">Optional <c>since</c> query value; the server defaults it to 0.</param>
        public IAsyncEnumerable<(string EventName, string Data)> StreamChangesAsync(
            Guid devProjectId,
            int? since = null,
            CancellationToken cancellationToken = default)
        {
            var options = new RequestOptions();
            options.PathParameters.Add("dev_project_id", ClientUtils.ParameterToString(devProjectId));
            if (since != null)
            {
                options.QueryParameters.Add(ClientUtils.ParameterToMultiMap("", "since", since));
            }
            return SseCall.Open(this.Client, this.Configuration,
                "/v1/dev-space/projects/{dev_project_id}/changes/stream", options, cancellationToken);
        }
    }
}
