using System;
using System.Collections.Generic;
using System.Threading;
using HiroAi.Client;

namespace HiroAi.Streaming
{
    /// <summary>
    /// Shared plumbing for the hand-written <c>*.Streaming.cs</c> wrappers that yield raw SSE
    /// frames: the <see cref="IStreamingClient"/> check and the bearer header.
    /// </summary>
    internal static class SseCall
    {
        internal static IAsyncEnumerable<(string EventName, string Data)> Open(
            object client,
            IReadableConfiguration configuration,
            string path,
            RequestOptions options,
            CancellationToken cancellationToken)
        {
            var streamingClient = client as IStreamingClient;
            if (streamingClient == null)
            {
                throw new NotSupportedException(
                    "This API instance's transport does not implement IStreamingClient. Construct it "
                    + "with a transport that does (ApiClient does by default; a custom transport needs "
                    + "its own IStreamingClient implementation).");
            }

            if (options.Data != null)
            {
                options.HeaderParameters.Add("Content-Type", "application/json");
            }

            if (!string.IsNullOrEmpty(configuration.AccessToken)
                && !options.HeaderParameters.ContainsKey("Authorization"))
            {
                options.HeaderParameters.Add("Authorization", "Bearer " + configuration.AccessToken);
            }

            return streamingClient.StreamAsync(path, options, configuration, cancellationToken);
        }
    }
}
