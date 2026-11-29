using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using HiroAi.Streaming;

namespace HiroAi.Client
{
    /// <summary>
    /// <see cref="IStreamingClient"/> for <see cref="ApiClient"/> — the plain .NET default
    /// transport's Server-Sent-Events support.
    /// </summary>
    /// <remarks>
    /// A separate file extending the already-<c>partial</c> generated <see cref="ApiClient"/>,
    /// not a change to <c>ApiClient.cs</c> itself — regeneration never touches this file. Reuses
    /// the same private <c>_httpClient</c>/<c>_baseUrl</c> fields and <see cref="WebRequestPathBuilder"/>
    /// the generated buffered methods already use, so a streamed call is built identically to a
    /// buffered one up to the point where the response actually starts arriving.
    /// </remarks>
    public partial class ApiClient : IStreamingClient
    {
        /// <summary>
        /// How long a stream may go without a line (a frame or a keep-alive comment) before it
        /// fails with <see cref="TimeoutException"/>: 60 seconds by default, as in the other Xiakra
        /// SDKs. It is the gap between lines, never the stream's total length, and it does not run
        /// while your code is handling a frame. <see cref="Timeout.InfiniteTimeSpan"/> turns it off.
        /// </summary>
        public TimeSpan StreamIdleTimeout { get; set; } = TimeSpan.FromSeconds(60);

        static readonly JsonSerializerSettings StreamingSerializerSettings = new JsonSerializerSettings
        {
            // Matches SerializerSettings elsewhere in this SDK (see CustomJsonCodec in
            // ApiClient.cs) — camelCase for unannotated properties, explicit [JsonProperty] names
            // always win.
            ConstructorHandling = ConstructorHandling.AllowNonPublicDefaultConstructor,
            ContractResolver = new DefaultContractResolver
            {
                NamingStrategy = new CamelCaseNamingStrategy { OverrideSpecifiedNames = false }
            }
        };

        /// <inheritdoc />
        public async IAsyncEnumerable<(string EventName, string Data)> StreamAsync(
            string path,
            RequestOptions options,
            IReadableConfiguration configuration,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            if (configuration == null)
            {
                throw new ArgumentNullException(nameof(configuration));
            }

            var builder = new WebRequestPathBuilder(_baseUrl, path);
            if (options.PathParameters != null)
            {
                builder.AddPathParameters(options.PathParameters);
            }
            if (options.QueryParameters != null)
            {
                builder.AddQueryParameters(options.QueryParameters);
            }

            using var request = new HttpRequestMessage(
                options.Data != null ? HttpMethod.Post : HttpMethod.Get, builder.GetFullUri()); // every SDK stream with a body is a POST, every one without is a GET
            request.Headers.Accept.ParseAdd("text/event-stream");

            if (configuration.DefaultHeaders != null)
            {
                foreach (var header in configuration.DefaultHeaders)
                {
                    request.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }
            }

            if (options.HeaderParameters != null)
            {
                foreach (var header in options.HeaderParameters)
                {
                    foreach (var value in header.Value)
                    {
                        request.Headers.TryAddWithoutValidation(header.Key, value);
                    }
                }
            }

            if (options.Data != null)
            {
                var json = JsonConvert.SerializeObject(options.Data, StreamingSerializerSettings);
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            }

            using var response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                var errorHeaders = new Multimap<string, string>();
                foreach (var header in response.Headers)
                {
                    errorHeaders.Add(header.Key, ClientUtils.ParameterToString(header.Value));
                }
                foreach (var header in response.Content.Headers)
                {
                    errorHeaders.Add(header.Key, ClientUtils.ParameterToString(header.Value));
                }
                // The headers carry x-request-id and Retry-After for ApiException.RequestId and
                // RetryAfterSeconds, as on the buffered path.
                throw new ApiException(
                    (int)response.StatusCode,
                    $"Error calling API: {errorBody}",
                    errorBody,
                    errorHeaders);
            }

            var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
            using var reader = new StreamReader(stream);
            var accumulator = new SseEventAccumulator();
            var idleTimeout = StreamIdleTimeout;

            // netstandard2.1 has no cancellable ReadLineAsync, so a read waiting on a silent stream
            // cannot see a token. Closing the response is what ends that read: the caller's token
            // and the idle timer both close it, and the failure is reported as what caused it.
            using var idle = new CancellationTokenSource();
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, idle.Token);
            using var closeOnStop = stop.Token.Register(() => response.Dispose());

            while (true)
            {
                if (idleTimeout > TimeSpan.Zero && idleTimeout != System.Threading.Timeout.InfiniteTimeSpan)
                {
                    idle.CancelAfter(idleTimeout);
                }

                string line;
                try
                {
                    line = await reader.ReadLineAsync().ConfigureAwait(false);
                }
                catch (Exception) when (stop.IsCancellationRequested)
                {
                    line = null;
                }

                // The idle clock stops while the caller handles a frame.
                idle.CancelAfter(System.Threading.Timeout.InfiniteTimeSpan);

                if (stop.IsCancellationRequested)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    throw new TimeoutException(
                        $"The stream sent nothing for {idleTimeout.TotalSeconds:0.###} s (StreamIdleTimeout); it was closed.");
                }
                if (line == null)
                {
                    break;
                }

                // SSE lines never carry a trailing \r themselves (ReadLineAsync already splits on
                // \r\n or \n), so nothing further to trim here.
                if (accumulator.TryConsumeLine(line, out var eventName, out var data))
                {
                    yield return (eventName, data);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
        }
    }
}
