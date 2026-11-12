using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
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

        /// <summary>
        /// The company stream as typed signals: <see cref="StreamEventsAsync"/> with each
        /// <c>agent_event</c> frame read into a <see cref="HiroSignal"/>. Ends when the server sends
        /// its <c>done</c> frame (session revoked or the stream's time limit) or on cancellation;
        /// reconnect with the last <see cref="HiroSignal.Seq"/> as <paramref name="lastEventId"/>.
        /// </summary>
        /// <remarks>Frames that are not a readable signal are skipped, never thrown.</remarks>
        public IAsyncEnumerable<HiroSignal> StreamSignalsAsync(
            string lastEventId = null,
            CancellationToken cancellationToken = default)
        {
            return Signals(StreamEventsAsync(lastEventId, cancellationToken), cancellationToken);
        }

        /// <summary>
        /// One agent's stream as typed signals, the same as <see cref="StreamSignalsAsync"/>.
        /// </summary>
        public IAsyncEnumerable<HiroSignal> StreamAgentSignalsAsync(
            Guid agentId,
            string lastEventId = null,
            CancellationToken cancellationToken = default)
        {
            return Signals(StreamAgentEventsAsync(agentId, lastEventId, cancellationToken), cancellationToken);
        }

        /// <summary>The SSE event name of a signal frame on both streams.</summary>
        public const string SignalEventName = "agent_event";

        /// <summary>The SSE event name of the frame that ends both streams.</summary>
        public const string DoneEventName = "done";

        // No ConfigureAwait(false): under Unity the frames must keep arriving on the main thread,
        // where UnityWebRequest lives; a plain .NET caller has no context to return to anyway.
        static async IAsyncEnumerable<HiroSignal> Signals(
            IAsyncEnumerable<(string EventName, string Data)> frames,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            // The frames already carry the caller's token; this one only flows a token passed to
            // WithCancellation on the result.
            cancellationToken.ThrowIfCancellationRequested();
            await foreach (var frame in frames)
            {
                if (frame.EventName == DoneEventName)
                {
                    yield break;
                }
                if (frame.EventName != SignalEventName && frame.EventName != "message")
                {
                    continue;
                }
                var signal = HiroSignal.Parse(frame.Data);
                if (signal != null)
                {
                    yield return signal;
                }
            }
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
