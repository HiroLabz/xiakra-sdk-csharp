using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using HiroAi.Client;
using HiroAi.Model;
using HiroAi.Streaming;

namespace HiroAi.Api
{
    /// <summary>
    /// The streaming half of <c>POST /v1/agent-builder/chat/stream</c> — a hand-written companion
    /// to the generated <c>StreamChatWithBuilderV1AgentBuilderChatStreamPostAsync</c>, which
    /// buffers the whole SSE body into an untyped <c>Object</c> and is unusable for token-by-token
    /// or named-event output.
    /// </summary>
    /// <remarks>
    /// A separate file extending the already-<c>partial</c> generated <c>AgentBuilderApi</c>, not
    /// a change to <c>AgentBuilderApi.cs</c> itself — regeneration never touches this file. Not
    /// part of <c>IAgentBuilderApi</c> (that interface is fully generated too); callers use the
    /// concrete <see cref="AgentBuilderApi"/> type.
    /// <para>
    /// Unlike <c>OpenaiCompatibleApi.StreamChatCompletionsAsync</c>, the agent id here rides in
    /// the request body (<see cref="BuilderChatRequest.AgentId"/>) rather than a header, and it's
    /// genuinely optional: with none, the assistant answers about the platform and workspace
    /// instead of a specific agent. This endpoint was only ever generated for the SDK because it
    /// technically accepts API-key auth despite its <c>agent-builder</c> tag — see
    /// <c>hiro-ai-api</c>'s <c>tests/test_sdk_coverage.py</c>, <c>SDK_INCLUDED_DESPITE_TAG</c>.
    /// </para>
    /// </remarks>
    public partial class AgentBuilderApi
    {
        /// <summary>
        /// Streams a builder-chat turn, yielding one <see cref="BuilderChatEvent"/> per SSE event
        /// as it arrives.
        /// </summary>
        /// <param name="message">What to say.</param>
        /// <param name="agentId">
        /// The agent the player is looking at, so the assistant can speak about it — not "who is
        /// answering" the way <c>StreamChatCompletionsAsync</c>'s agent id is; this one means "what
        /// is open". Optional: <c>null</c>/empty answers about the platform and workspace instead.
        /// </param>
        /// <param name="threadId">The conversation so far, or <c>null</c> to start one.</param>
        /// <param name="cancellationToken">Cancellation Token to cancel the request.</param>
        /// <exception cref="NotSupportedException">
        /// This instance's transport does not implement <see cref="IStreamingClient"/>.
        /// </exception>
        /// <exception cref="HiroAi.Client.ApiException">The call failed before any event arrived.</exception>
        public async IAsyncEnumerable<BuilderChatEvent> StreamBuilderChatAsync(
            string message,
            string agentId = null,
            string threadId = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var streamingClient = this.Client as IStreamingClient;
            if (streamingClient == null)
            {
                throw new NotSupportedException(
                    "This AgentBuilderApi instance's transport does not implement IStreamingClient. "
                    + "Construct it with a transport that does (ApiClient does by default; a custom "
                    + "transport needs its own IStreamingClient implementation).");
            }

            var request = new BuilderChatRequest
            {
                Message = message,
                ThreadId = threadId,
                // "home" is the plain chat surface — the only honest choice for a caller that
                // isn't the console itself. The API rejects anything outside its four-value enum
                // with a 422, and there is no value meaning "a game".
                Surface = BuilderSurface.Home,
                AgentId = string.IsNullOrEmpty(agentId) ? (Guid?)null : Guid.Parse(agentId),
            };

            var options = new RequestOptions();
            options.HeaderParameters.Add("Content-Type", "application/json");

            if (!string.IsNullOrEmpty(this.Configuration.AccessToken)
                && !options.HeaderParameters.ContainsKey("Authorization"))
            {
                options.HeaderParameters.Add("Authorization", "Bearer " + this.Configuration.AccessToken);
            }

            options.Data = request;

            await foreach (var frame in streamingClient
                .StreamAsync("/v1/agent-builder/chat/stream", options, this.Configuration, cancellationToken)
                .ConfigureAwait(false))
            {
                if (string.IsNullOrEmpty(frame.Data))
                {
                    // "done" carries no payload worth a frame of its own; the result event already
                    // carried the answer by the time it arrives.
                    continue;
                }

                yield return BuilderChatEvent.Parse(frame.EventName, frame.Data);
            }
        }
    }
}
