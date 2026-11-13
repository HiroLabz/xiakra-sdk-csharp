using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using HiroAi.Client;
using HiroAi.Model;
using HiroAi.Streaming;

namespace HiroAi.Api
{
    /// <summary>
    /// The streaming half of <c>POST /v1/chat/completions</c> — a hand-written companion to the
    /// generated <see cref="ChatCompletionsV1ChatCompletionsPostAsync"/>, which buffers the whole
    /// SSE body into an untyped <c>Object</c> and is unusable for token-by-token output.
    /// </summary>
    /// <remarks>
    /// A separate file extending the already-<c>partial</c> generated <c>OpenaiCompatibleApi</c>,
    /// not a change to <c>OpenaiCompatibleApi.cs</c> itself — regeneration never touches this file.
    /// Not part of <c>IOpenaiCompatibleApi</c> (that interface is fully generated too); callers use
    /// the concrete <see cref="OpenaiCompatibleApi"/> type.
    /// </remarks>
    public partial class OpenaiCompatibleApi
    {
        // Dates inside x_hiro.event stay strings, so HiroSignal reads them unchanged.
        static readonly JsonSerializerSettings ChunkSettings = new JsonSerializerSettings
        {
            DateParseHandling = DateParseHandling.None,
        };

        /// <summary>
        /// Streams a chat completion, yielding one <see cref="ChatCompletionChunk"/> per SSE event
        /// as it arrives.
        /// </summary>
        /// <param name="chatCompletionRequest">
        /// The request. <see cref="ChatCompletionRequest.Stream"/> is forced to <c>true</c> here —
        /// calling this method already says what the caller wants, and sending a contradictory
        /// non-streaming request to an endpoint invoked for its stream would be the real surprise.
        /// </param>
        /// <param name="agentId">
        /// The platform's agent id, sent as <c>X-Hiro-Agent-Id</c> — a header, not a body field (an
        /// undocumented detail found by a sweep of the live API, matching how the existing,
        /// hand-rolled chat client already talks to this endpoint). Required: a missing header does
        /// not error, it silently answers as the workspace's default agent in nobody's chosen
        /// voice, so an empty id is refused here rather than sent.
        /// </param>
        /// <param name="cancellationToken">Cancellation Token to cancel the request.</param>
        /// <exception cref="ArgumentException"><paramref name="agentId"/> is null or empty.</exception>
        /// <exception cref="NotSupportedException">
        /// This instance's transport does not implement <see cref="IStreamingClient"/>.
        /// </exception>
        /// <exception cref="HiroAi.Client.ApiException">The call failed before any chunk arrived.</exception>
        public async IAsyncEnumerable<ChatCompletionChunk> StreamChatCompletionsAsync(
            ChatCompletionRequest chatCompletionRequest,
            string agentId,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            if (chatCompletionRequest == null)
            {
                throw new ArgumentNullException(nameof(chatCompletionRequest));
            }
            if (string.IsNullOrEmpty(agentId))
            {
                throw new ArgumentException(
                    "An agent id is required — without it this endpoint answers as the workspace's "
                    + "default agent instead of failing, which looks like success until someone "
                    + "checks whose voice the reply is actually in.",
                    nameof(agentId));
            }

            var streamingClient = this.Client as IStreamingClient;
            if (streamingClient == null)
            {
                throw new NotSupportedException(
                    "This OpenaiCompatibleApi instance's transport does not implement IStreamingClient. "
                    + "Construct it with a transport that does (ApiClient does by default; a custom "
                    + "transport needs its own IStreamingClient implementation).");
            }

            // Calling this method is the statement of intent; a caller-supplied Stream=false would
            // just be a bug we would otherwise send to the server as-is.
            chatCompletionRequest.Stream = true;

            var options = new RequestOptions();
            options.HeaderParameters.Add("Content-Type", "application/json");
            options.HeaderParameters.Add("X-Hiro-Agent-Id", agentId);

            if (!string.IsNullOrEmpty(this.Configuration.AccessToken)
                && !options.HeaderParameters.ContainsKey("Authorization"))
            {
                // Matches the generated buffered method's own auth handling exactly (see
                // OpenaiCompatibleApi.cs) — same BearerAuth scheme, same precedence.
                options.HeaderParameters.Add("Authorization", "Bearer " + this.Configuration.AccessToken);
            }

            options.Data = chatCompletionRequest;

            // No ConfigureAwait(false): under Unity the frames must keep arriving on the main
            // thread, where UnityWebRequest lives. A refused chat (402 budget_exceeded, 429
            // rate_limit_exceeded, 409 agents_paused ...) throws ApiException from the transport
            // before the first chunk, with the API's code in ApiException.HiroCode.
            await foreach (var frame in streamingClient
                .StreamAsync("/v1/chat/completions", options, this.Configuration, cancellationToken))
            {
                // The stream ends with a literal "[DONE]" line where a chunk would be, not EOF.
                if (string.IsNullOrEmpty(frame.Data) || frame.Data == "[DONE]")
                {
                    continue;
                }

                ChatCompletionChunk chunk;
                try
                {
                    chunk = JsonConvert.DeserializeObject<ChatCompletionChunk>(frame.Data, ChunkSettings);
                }
                catch (JsonException)
                {
                    // An unrecognized payload costs this one chunk, not the whole stream — a new
                    // field the server starts sending is exactly this case.
                    continue;
                }

                if (chunk != null)
                {
                    yield return chunk;
                }
            }
        }
    }
}
