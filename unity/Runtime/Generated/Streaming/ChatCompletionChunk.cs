using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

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
    /// <para>
    /// Hiro's own additions ride in <see cref="XHiro"/>: an agent signal arrives as its own chunk
    /// with an empty delta and <c>x_hiro.event</c> (read it as <see cref="Signal"/>), a paused turn
    /// sets <c>x_hiro.status</c>/<c>interrupt</c>, and a cached answer sets <c>x_hiro.cache</c>.
    /// </para>
    /// </remarks>
    public sealed class ChatCompletionChunk
    {
        /// <summary>The completion id (<c>chatcmpl-…</c>), the same on every chunk of one answer.</summary>
        [JsonProperty("id")]
        public string Id { get; set; }

        /// <summary>Always <c>chat.completion.chunk</c>.</summary>
        [JsonProperty("object")]
        public string Object { get; set; }

        /// <summary>Unix seconds when the answer started.</summary>
        [JsonProperty("created")]
        public long? Created { get; set; }

        [JsonProperty("model")]
        public string Model { get; set; }

        /// <summary>One choice per requested completion — in practice always exactly one here.</summary>
        [JsonProperty("choices")]
        public List<ChatCompletionChunkChoice> Choices { get; set; }

        /// <summary>Set only when the run failed mid-stream; <c>null</c> on an ordinary chunk.</summary>
        [JsonProperty("error")]
        public ChatCompletionChunkError Error { get; set; }

        /// <summary>Hiro's extension of the chunk; <c>null</c> on a plain text chunk.</summary>
        [JsonProperty("x_hiro")]
        public ChatCompletionChunkHiro XHiro { get; set; }

        /// <summary>The agent signal this chunk carries (<c>x_hiro.event</c>), or <c>null</c>.</summary>
        [JsonIgnore]
        public HiroSignal Signal => XHiro?.Signal;

        /// <summary>The first choice's text delta, or <c>null</c>.</summary>
        [JsonIgnore]
        public string Content => Choices != null && Choices.Count > 0 ? Choices[0]?.Delta?.Content : null;

        /// <summary>The first choice's finish reason (<c>stop</c>, <c>length</c> …) on the last chunk, else <c>null</c>.</summary>
        [JsonIgnore]
        public string FinishReason => Choices != null && Choices.Count > 0 ? Choices[0]?.FinishReason : null;
    }

    /// <summary>One entry of <see cref="ChatCompletionChunk.Choices"/>.</summary>
    public sealed class ChatCompletionChunkChoice
    {
        [JsonProperty("index")]
        public int? Index { get; set; }

        /// <summary>The incremental piece of the answer this chunk carries.</summary>
        [JsonProperty("delta")]
        public ChatCompletionChunkDelta Delta { get; set; }

        /// <summary>Set on the final chunk only (<c>stop</c>, <c>length</c> …).</summary>
        [JsonProperty("finish_reason")]
        public string FinishReason { get; set; }
    }

    /// <summary>The <c>delta</c> of a <see cref="ChatCompletionChunkChoice"/>.</summary>
    public sealed class ChatCompletionChunkDelta
    {
        /// <summary><c>assistant</c> on the first chunk, else <c>null</c>.</summary>
        [JsonProperty("role")]
        public string Role { get; set; }

        /// <summary>
        /// The next fragment of the reply's text; <c>null</c> on chunks that carry none (the role
        /// chunk, a signal chunk, the finish chunk).
        /// </summary>
        [JsonProperty("content")]
        public string Content { get; set; }
    }

    /// <summary>The <c>error</c> object of a <see cref="ChatCompletionChunk"/>.</summary>
    public sealed class ChatCompletionChunkError
    {
        /// <summary>The API's error code, e.g. <c>plugin_execution_error</c>.</summary>
        [JsonProperty("code")]
        public string Code { get; set; }

        [JsonProperty("message")]
        public string Message { get; set; }

        /// <summary>OpenAI's error type, e.g. <c>server_error</c>.</summary>
        [JsonProperty("type")]
        public string Type { get; set; }
    }

    /// <summary>The <c>x_hiro</c> extension of a streamed chat chunk.</summary>
    /// <remarks>
    /// The nested objects stay raw <see cref="JObject"/>s on the wire model so a field the server
    /// adds or reshapes later can never fail the whole chunk; read them through
    /// <see cref="Signal"/> and <see cref="ToInterrupt"/>.
    /// </remarks>
    public sealed class ChatCompletionChunkHiro
    {
        HiroSignal signal;
        bool signalRead;

        /// <summary>One agent signal (activity, plan.updated, needs_input, approval, blocked, run.ended …).</summary>
        [JsonProperty("event")]
        public JObject Event { get; set; }

        /// <summary><c>exact</c> or <c>semantic</c> when the answer was replayed from the response cache.</summary>
        [JsonProperty("cache")]
        public string Cache { get; set; }

        /// <summary>The run's status when it paused instead of finishing, e.g. <c>needs_input</c>.</summary>
        [JsonProperty("status")]
        public string Status { get; set; }

        /// <summary>The pause: question, options and, for an approval, the token and link.</summary>
        [JsonProperty("interrupt")]
        public JObject Interrupt { get; set; }

        /// <summary>The conversation the paused turn ran in.</summary>
        [JsonProperty("conversation_id")]
        public string ConversationId { get; set; }

        /// <summary>The thread the paused turn ran in.</summary>
        [JsonProperty("thread_id")]
        public string ThreadId { get; set; }

        /// <summary><see cref="Event"/> read as a typed signal, or <c>null</c>.</summary>
        [JsonIgnore]
        public HiroSignal Signal
        {
            get
            {
                if (!signalRead)
                {
                    signal = HiroSignal.FromJson(Event);
                    signalRead = true;
                }
                return signal;
            }
        }

        /// <summary><see cref="Interrupt"/> as the generated model, or <c>null</c> when absent or unreadable.</summary>
        public HiroAi.Model.Interrupt ToInterrupt()
        {
            if (Interrupt == null)
            {
                return null;
            }
            try
            {
                return Interrupt.ToObject<HiroAi.Model.Interrupt>();
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }
}
