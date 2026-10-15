using System.Collections.Generic;
using System.Threading;
using HiroAi.Client;
using HiroAi.Streaming;

namespace HiroAi.Api
{
    /// <summary>
    /// The streaming half of <c>GET /v1/fleet/presence/stream</c>; the generated method waits for
    /// the whole (open-ended) SSE body.
    /// </summary>
    public partial class FleetApi
    {
        /// <summary>
        /// Tails fleet presence, yielding one raw SSE frame on connect and on every change until
        /// cancelled or the server closes the stream.
        /// </summary>
        public IAsyncEnumerable<(string EventName, string Data)> StreamFleetPresenceAsync(
            CancellationToken cancellationToken = default)
        {
            return SseCall.Open(this.Client, this.Configuration,
                "/v1/fleet/presence/stream", new RequestOptions(), cancellationToken);
        }
    }
}
