using System.Collections.Generic;
using Newtonsoft.Json;

namespace HiroAi.Streaming
{
    /// <summary>
    /// One frame from <c>POST /v1/agent-builder/chat/stream</c>'s SSE stream.
    /// </summary>
    /// <remarks>
    /// Hand-written, not generated — same reason as <c>ChatCompletionChunk</c>: the OpenAPI spec
    /// describes this endpoint's request, not its streamed event shapes. Mirrors the private
    /// nested classes <c>dojo-game-app</c>'s <c>HiroBuilderChat.cs</c> already defined by hand for
    /// this exact protocol, promoted here to shared SDK types.
    /// <para>
    /// Unlike <c>ChatCompletionChunk</c> (one unnamed event shape), this endpoint dispatches seven
    /// distinct <em>named</em> events (<c>status</c>, <c>token</c>, <c>result</c>, <c>thinking</c>,
    /// <c>tool</c>, <c>needs_input</c>, <c>error</c>; <c>done</c> carries no payload worth typing).
    /// C# has no true union type, so this reads like a small tagged union instead: check
    /// <see cref="EventName"/>, then read whichever one typed property is non-null for that kind —
    /// exactly the discrimination <c>HiroBuilderChat.cs</c>'s own <c>switch</c> already does today,
    /// centralized here instead of redefined by every consumer.
    /// </para>
    /// </remarks>
    public sealed class BuilderChatEvent
    {
        /// <summary>The SSE event's name — one of <c>status</c>, <c>token</c>, <c>result</c>,
        /// <c>thinking</c>, <c>tool</c>, <c>needs_input</c>, <c>error</c>, or <c>done</c>.</summary>
        public string EventName { get; }

        /// <summary>Non-null only when <see cref="EventName"/> is <c>"status"</c>.</summary>
        public BuilderChatStatus Status { get; }

        /// <summary>Non-null only when <see cref="EventName"/> is <c>"token"</c>.</summary>
        public BuilderChatToken Token { get; }

        /// <summary>Non-null only when <see cref="EventName"/> is <c>"result"</c>.</summary>
        public BuilderChatResult Result { get; }

        /// <summary>Non-null only when <see cref="EventName"/> is <c>"thinking"</c>.</summary>
        public BuilderChatThinking Thinking { get; }

        /// <summary>Non-null only when <see cref="EventName"/> is <c>"tool"</c>.</summary>
        public BuilderChatTool Tool { get; }

        /// <summary>Non-null only when <see cref="EventName"/> is <c>"needs_input"</c>.</summary>
        public BuilderChatNeedsInput NeedsInput { get; }

        /// <summary>Non-null only when <see cref="EventName"/> is <c>"error"</c>.</summary>
        public BuilderChatError Error { get; }

        BuilderChatEvent(
            string eventName,
            BuilderChatStatus status = null,
            BuilderChatToken token = null,
            BuilderChatResult result = null,
            BuilderChatThinking thinking = null,
            BuilderChatTool tool = null,
            BuilderChatNeedsInput needsInput = null,
            BuilderChatError error = null)
        {
            EventName = eventName;
            Status = status;
            Token = token;
            Result = result;
            Thinking = thinking;
            Tool = tool;
            NeedsInput = needsInput;
            Error = error;
        }

        /// <summary>
        /// Parses one SSE frame into the matching typed payload, or <c>null</c> if
        /// <paramref name="data"/> isn't valid JSON for the shape <paramref name="eventName"/>
        /// implies — the caller's own <c>await foreach</c> just sees one fewer event rather than
        /// the whole stream dying over a payload that doesn't parse.
        /// </summary>
        public static BuilderChatEvent Parse(string eventName, string data)
        {
            switch (eventName)
            {
                case "status": return new BuilderChatEvent(eventName, status: Read<BuilderChatStatus>(data));
                case "token": return new BuilderChatEvent(eventName, token: Read<BuilderChatToken>(data));
                case "result": return new BuilderChatEvent(eventName, result: Read<BuilderChatResult>(data));
                case "thinking": return new BuilderChatEvent(eventName, thinking: Read<BuilderChatThinking>(data));
                case "tool": return new BuilderChatEvent(eventName, tool: Read<BuilderChatTool>(data));
                case "needs_input": return new BuilderChatEvent(eventName, needsInput: Read<BuilderChatNeedsInput>(data));
                case "error": return new BuilderChatEvent(eventName, error: Read<BuilderChatError>(data));
                default: return new BuilderChatEvent(eventName); // "done" and anything unrecognized carry no payload
            }
        }

        static T Read<T>(string json) where T : class
        {
            try
            {
                return JsonConvert.DeserializeObject<T>(json);
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }

    /// <summary>Carries the thread id for a conversation that had none.</summary>
    public sealed class BuilderChatStatus
    {
        /// <summary>The conversation this and every later event in the turn belongs to.</summary>
        [JsonProperty("thread_id")]
        public string ThreadId { get; set; }
    }

    /// <summary>One piece of the answer, for progressive display.</summary>
    public sealed class BuilderChatToken
    {
        /// <summary>The text to append.</summary>
        [JsonProperty("text")]
        public string Text { get; set; }
    }

    /// <summary>The finished answer — the authority on what was actually said, not the concatenated tokens.</summary>
    public sealed class BuilderChatResult
    {
        /// <summary>The complete answer.</summary>
        [JsonProperty("answer")]
        public string Answer { get; set; }

        /// <summary>The conversation this turn belongs to.</summary>
        [JsonProperty("thread_id")]
        public string ThreadId { get; set; }
    }

    /// <summary>What the assistant is doing right now — the only live progress signal this endpoint has.</summary>
    public sealed class BuilderChatThinking
    {
        /// <summary>A short phrase describing the current phase.</summary>
        [JsonProperty("label")]
        public string Label { get; set; }
    }

    /// <summary>A tool call starting or ending. Only <c>Phase == "start"</c> is worth showing.</summary>
    public sealed class BuilderChatTool
    {
        /// <summary>What the tool call is doing, in prose.</summary>
        [JsonProperty("title")]
        public string Title { get; set; }

        /// <summary><c>"start"</c> or <c>"end"</c>.</summary>
        [JsonProperty("phase")]
        public string Phase { get; set; }
    }

    /// <summary>
    /// The assistant stopping to ask rather than answer — a complete, successful turn with no
    /// prose in it.
    /// </summary>
    public sealed class BuilderChatNeedsInput
    {
        /// <summary>What's being asked — the flat form, preferred over <see cref="Questions"/>[0].</summary>
        [JsonProperty("question")]
        public string Question { get; set; }

        /// <summary><c>"ask_user"</c> in every observed run; not a useful discriminator.</summary>
        [JsonProperty("kind")]
        public string Kind { get; set; }

        /// <summary>The offered answers, matching <see cref="Question"/>.</summary>
        [JsonProperty("options")]
        public List<string> Options { get; set; }

        /// <summary>
        /// Further prompts beyond the first. <see cref="Question"/>/<see cref="Options"/> already
        /// duplicate <c>Questions[0]</c> and are the preferred shape to read.
        /// </summary>
        [JsonProperty("questions")]
        public List<BuilderChatQuestion> Questions { get; set; }
    }

    /// <summary>One entry of <see cref="BuilderChatNeedsInput.Questions"/>.</summary>
    public sealed class BuilderChatQuestion
    {
        /// <summary>What's being asked.</summary>
        [JsonProperty("prompt")]
        public string Prompt { get; set; }

        /// <summary>The offered answers.</summary>
        [JsonProperty("options")]
        public List<string> Options { get; set; }
    }

    /// <summary>An error delivered inside an otherwise successful stream.</summary>
    public sealed class BuilderChatError
    {
        /// <summary>A short machine-readable reason, alongside <see cref="Message"/>.</summary>
        [JsonProperty("code")]
        public string Code { get; set; }

        /// <summary>The human-readable failure reason.</summary>
        [JsonProperty("message")]
        public string Message { get; set; }
    }
}
