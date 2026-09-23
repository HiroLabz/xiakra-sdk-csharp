using System.Collections.Generic;
using Newtonsoft.Json;

namespace HiroAi.Streaming
{
    /// <summary>
    /// One <c>chat.completion.chunk</c> frame from <c>POST /v1/chat/completions</c>'s SSE stream.
    /// </summary>
    /// <remarks>
    /// Hand-written, not generated: the OpenAPI spec describes this endpoint's buffered response,
    /// not its streamed chunk shape, so OpenAPI Generator has nothing to derive a typed model from
    /// (its own generated method returns a bare <c>Object</c> — see
    /// <c>Api/OpenaiCompatibleApi.cs</c>'s buffered method). Mirrors the private nested classes
    /// <c>dojo-game-app</c>'s <c>HiroAgentChat.cs</c> already defined by hand for this exact shape,
    /// promoted here to a real, shared SDK type instead of being redefined per consumer.
    /// </remarks>
    public sealed class ChatCompletionChunk
    {
        /// <summary>One choice per requested completion — in practice always exactly one here.</summary>
        [JsonProperty("choices")]
        public List<ChatCompletionChunkChoice> Choices { get; set; }

        /// <summary>Set only when the run failed mid-stream; <c>null</c> on an ordinary chunk.</summary>
        [JsonProperty("error")]
        public ChatCompletionChunkError Error { get; set; }
    }

    /// <summary>One entry of <see cref="ChatCompletionChunk.Choices"/>.</summary>
    public sealed class ChatCompletionChunkChoice
    {
        /// <summary>The incremental piece of the answer this chunk carries.</summary>
        [JsonProperty("delta")]
        public ChatCompletionChunkDelta Delta { get; set; }
    }

    /// <summary>The token(s) one chunk adds to the answer.</summary>
    public sealed class ChatCompletionChunkDelta
    {
        /// <summary>
        /// The text to append, or <c>null</c> on the opening chunk (carries only the role) and the
        /// closing one (carries only a finish reason) — both ordinary, not errors.
        /// </summary>
        [JsonProperty("content")]
        public string Content { get; set; }
    }

    /// <summary>
    /// An error delivered inside an otherwise successful stream — arrives mid-stream after a clean
    /// 200, distinct from an HTTP-level failure (which surfaces as <see cref="HiroAi.Client.ApiException"/>
    /// instead, before any chunk is ever seen).
    /// </summary>
    public sealed class ChatCompletionChunkError
    {
        /// <summary>A short machine-readable reason, alongside <see cref="Message"/>.</summary>
        [JsonProperty("code")]
        public string Code { get; set; }

        /// <summary>The human-readable failure reason.</summary>
        [JsonProperty("message")]
        public string Message { get; set; }
    }
}
