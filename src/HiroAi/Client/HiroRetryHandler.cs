using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace HiroAi.Client
{
    /// <summary>
    /// A <see cref="DelegatingHandler"/> that gives the .NET <see cref="ApiClient"/> the
    /// TypeScript SDK's retries and idempotency keys (see <see cref="HiroRetryPolicy"/>).
    /// </summary>
    /// <remarks>
    /// Opt-in: put it in the <see cref="HttpClient"/> the generated API classes are built with.
    /// <code>
    /// var http = new HttpClient(new HiroRetryHandler(new HttpClientHandler()));
    /// using var agent = new AgentApi(http, configuration);
    /// </code>
    /// Retries 429/500/502/503/504 and connection failures (<see cref="HttpRequestException"/>),
    /// only for <c>GET</c>/<c>HEAD</c> and for writes to the four idempotent routes, which it
    /// stamps with one <c>Idempotency-Key</c> per call unless the caller passed one or the body
    /// says <c>"store": false</c>. A request asking for <c>text/event-stream</c> passes through
    /// once, untouched. Cancellation and timeouts are never retried.
    /// </remarks>
    public sealed class HiroRetryHandler : DelegatingHandler
    {
        /// <summary>Retries with <see cref="HiroRetryPolicy.Default"/> around a new <see cref="HttpClientHandler"/>.</summary>
        public HiroRetryHandler() : this(new HttpClientHandler(), null)
        {
        }

        /// <summary>Retries around <paramref name="innerHandler"/>.</summary>
        /// <param name="innerHandler">The handler that sends each attempt.</param>
        /// <param name="policy">The retry budget and backoff; <see cref="HiroRetryPolicy.Default"/> when null.</param>
        public HiroRetryHandler(HttpMessageHandler innerHandler, HiroRetryPolicy policy = null) : base(innerHandler)
        {
            Policy = policy ?? HiroRetryPolicy.Default;
        }

        /// <summary>The retry budget and backoff this handler applies.</summary>
        public HiroRetryPolicy Policy { get; }

        /// <summary>
        /// How a backoff is waited out; <see cref="Task.Delay(TimeSpan, CancellationToken)"/> by
        /// default. Replaceable so a test can record the waits instead of sleeping through them.
        /// </summary>
        public Func<TimeSpan, CancellationToken, Task> Sleep { get; set; } = Task.Delay;

        /// <inheritdoc />
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (IsStream(request))
            {
                return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            }

            var method = request.Method.Method;
            var path = request.RequestUri == null ? string.Empty : request.RequestUri.AbsolutePath;
            var key = HeaderValue(request, HiroRetryPolicy.IdempotencyHeader);

            if (!HiroRetryPolicy.IsReplayableMethod(method) && HiroRetryPolicy.HonoursIdempotency(path)
                && string.IsNullOrEmpty(key))
            {
                var body = await JsonBodyOf(request).ConfigureAwait(false);
                if (HiroRetryPolicy.ShouldStampIdempotencyKey(method, path, body, key))
                {
                    key = HiroRetryPolicy.NewIdempotencyKey();
                    request.Headers.Remove(HiroRetryPolicy.IdempotencyHeader);
                    request.Headers.TryAddWithoutValidation(HiroRetryPolicy.IdempotencyHeader, key);
                }
            }

            var replayable = HiroRetryPolicy.IsReplayable(method, path, key);
            if (replayable && request.Content != null)
            {
                // A multipart upload reads its file stream once; buffering lets every attempt
                // send the same bytes.
                await request.Content.LoadIntoBufferAsync().ConfigureAwait(false);
            }

            for (var attempt = 0; ; attempt++)
            {
                HttpResponseMessage response;
                try
                {
                    response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
                }
                catch (HttpRequestException) when (replayable && Policy.CanRetry(attempt)
                                                   && !cancellationToken.IsCancellationRequested)
                {
                    await Sleep(Policy.GetDelay(attempt, null), cancellationToken).ConfigureAwait(false);
                    continue;
                }

                var status = (int)response.StatusCode;
                if (!replayable || !HiroRetryPolicy.IsRetryableStatus(status) || !Policy.CanRetry(attempt))
                {
                    return response;
                }

                var delay = Policy.GetDelay(attempt, RetryAfterOf(response));
                response.Dispose();
                await Sleep(delay, cancellationToken).ConfigureAwait(false);
            }
        }

        static bool IsStream(HttpRequestMessage request)
        {
            return request.Headers.Accept.Any(accept =>
                string.Equals(accept.MediaType, "text/event-stream", StringComparison.OrdinalIgnoreCase));
        }

        static string HeaderValue(HttpRequestMessage request, string name)
        {
            System.Collections.Generic.IEnumerable<string> values;
            return request.Headers.TryGetValues(name, out values) ? values.FirstOrDefault() : null;
        }

        static async Task<string> JsonBodyOf(HttpRequestMessage request)
        {
            var content = request.Content;
            var mediaType = content?.Headers.ContentType?.MediaType;
            if (content == null || !string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            return await content.ReadAsStringAsync().ConfigureAwait(false);
        }

        static string RetryAfterOf(HttpResponseMessage response)
        {
            System.Collections.Generic.IEnumerable<string> values;
            if (response.Headers.TryGetValues(HiroRetryPolicy.RetryAfterHeader, out values))
            {
                var raw = values.FirstOrDefault();
                if (!string.IsNullOrEmpty(raw))
                {
                    return raw;
                }
            }
            var delta = response.Headers.RetryAfter?.Delta;
            return delta.HasValue
                ? delta.Value.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : null;
        }
    }
}
