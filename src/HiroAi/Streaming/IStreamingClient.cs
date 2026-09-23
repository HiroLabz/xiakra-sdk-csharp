using System.Collections.Generic;
using System.Threading;
using HiroAi.Client;

namespace HiroAi.Streaming
{
    /// <summary>
    /// Contract for Server-Sent-Events RESTful API interactions.
    /// </summary>
    /// <remarks>
    /// Hand-written, not generated — OpenAPI Generator's csharp-netcore templates have no concept
    /// of a streamed response; <see cref="ISynchronousClient"/> and <see cref="IAsynchronousClient"/>
    /// are both "send request, get one <see cref="ApiResponse{T}"/> back" shaped. This sits beside
    /// them as a third transport role, using the same <see cref="RequestOptions"/>/
    /// <see cref="IReadableConfiguration"/> inputs so request-building (headers, body) stays
    /// identical to the buffered path — only the response side differs.
    /// <para>
    /// Deliberately endpoint-agnostic: raw <c>(event, data)</c> SSE frames, not any particular
    /// chunk type. A typed operation method (e.g. <c>OpenaiCompatibleApi.StreamChatCompletionsAsync</c>)
    /// is what turns these into something like <c>ChatCompletionChunk</c> — this interface has no
    /// opinion about that, so it is reusable for any future streaming endpoint.
    /// </para>
    /// </remarks>
    public interface IStreamingClient
    {
        /// <summary>
        /// Opens a streamed call to <paramref name="path"/>, yielding one frame per dispatched
        /// SSE event as it arrives.
        /// </summary>
        /// <param name="path">The relative path to invoke.</param>
        /// <param name="options">The request parameters to pass along to the client.</param>
        /// <param name="configuration">Per-request configurable settings.</param>
        /// <param name="cancellationToken">Cancellation Token to cancel the request.</param>
        /// <returns>
        /// An async sequence of <c>(EventName, Data)</c> pairs. <c>EventName</c> is <c>"message"</c>
        /// for an unnamed event (no <c>event:</c> field), matching how the SSE spec itself treats a
        /// missing event name.
        /// </returns>
        IAsyncEnumerable<(string EventName, string Data)> StreamAsync(
            string path,
            RequestOptions options,
            IReadableConfiguration configuration,
            CancellationToken cancellationToken = default);
    }
}
