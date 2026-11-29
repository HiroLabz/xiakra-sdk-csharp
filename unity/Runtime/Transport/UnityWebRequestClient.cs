using System;
using System.Collections.Generic;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using HiroAi.Streaming;
using UnityEngine; // WWWForm
using UnityEngine.Networking;

namespace HiroAi.Client
{
    /// <summary>
    /// An <see cref="ISynchronousClient"/>/<see cref="IAsynchronousClient"/> implementation
    /// built on <see cref="UnityWebRequest"/> instead of <see cref="System.Net.Http.HttpClient"/>,
    /// so the generated SDK runs on WebGL (where HttpClient's socket-based transport does not
    /// work) and on every other Unity build target.
    /// </summary>
    /// <remarks>
    /// Constructed once and passed into a generated API class's alternate constructor, e.g.
    /// <c>new AgentsApi(transport, transport, configuration)</c> — see ../../README.md.
    /// <para>
    /// Reuses the exact serializer settings <c>ApiClient.SerializerSettings</c> defaults to
    /// (camelCase, explicit <c>[JsonProperty]</c> names honored, non-public default
    /// constructors allowed), so a response this transport parses matches one
    /// <see cref="ApiClient"/> would have parsed — nothing about how the generated
    /// <c>Model</c> classes deserialize changes based on which transport fetched them.
    /// </para>
    /// <para>
    /// Auth needs no special handling here: every generated operation method (e.g.
    /// <c>AgentsApi.ListAgentsV1AgentsGetAsync</c>) already adds
    /// <c>Authorization: Bearer &lt;AccessToken&gt;</c> to <see cref="RequestOptions.HeaderParameters"/>
    /// itself, before this transport is ever called — this class only has to forward whatever
    /// headers <see cref="RequestOptions"/> already carries onto the outgoing request.
    /// </para>
    /// </remarks>
    public sealed class UnityWebRequestClient : ISynchronousClient, IAsynchronousClient, IStreamingClient
    {
        static readonly JsonSerializerSettings SerializerSettings = new JsonSerializerSettings
        {
            // Matches ApiClient.SerializerSettings exactly (Client/ApiClient.cs) — generated
            // Model classes generally hide their default constructors, and unannotated
            // properties are expected to serialize camelCase with explicit [JsonProperty]
            // names taking priority.
            ConstructorHandling = ConstructorHandling.AllowNonPublicDefaultConstructor,
            ContractResolver = new DefaultContractResolver
            {
                NamingStrategy = new CamelCaseNamingStrategy
                {
                    OverrideSpecifiedNames = false
                }
            }
        };

        const string PatchVerb = "PATCH";

        #region ISynchronousClient
        // WebGL cannot block synchronously at all, and blocking Unity's main thread on any
        // other platform to fake one would be worse than refusing outright — see
        // ../../README.md ("Alternative transports and Unity").

        public ApiResponse<T> Get<T>(string path, RequestOptions options, IReadableConfiguration configuration = null)
            => throw Unsupported(UnityWebRequest.kHttpVerbGET);

        public ApiResponse<T> Post<T>(string path, RequestOptions options, IReadableConfiguration configuration = null)
            => throw Unsupported(UnityWebRequest.kHttpVerbPOST);

        public ApiResponse<T> Put<T>(string path, RequestOptions options, IReadableConfiguration configuration = null)
            => throw Unsupported(UnityWebRequest.kHttpVerbPUT);

        public ApiResponse<T> Delete<T>(string path, RequestOptions options, IReadableConfiguration configuration = null)
            => throw Unsupported(UnityWebRequest.kHttpVerbDELETE);

        public ApiResponse<T> Head<T>(string path, RequestOptions options, IReadableConfiguration configuration = null)
            => throw Unsupported(UnityWebRequest.kHttpVerbHEAD);

        public ApiResponse<T> Options<T>(string path, RequestOptions options, IReadableConfiguration configuration = null)
            => throw Unsupported("OPTIONS");

        public ApiResponse<T> Patch<T>(string path, RequestOptions options, IReadableConfiguration configuration = null)
            => throw Unsupported(PatchVerb);

        static NotSupportedException Unsupported(string verb) => new NotSupportedException(
            $"UnityWebRequestClient is async-only. A synchronous {verb} would either block Unity's "
            + "main thread (every platform but WebGL) or simply not work at all (WebGL, which cannot "
            + "block synchronously). Use the …Async methods instead.");

        #endregion

        #region IAsynchronousClient

        public Task<ApiResponse<T>> GetAsync<T>(string path, RequestOptions options, IReadableConfiguration configuration = null, CancellationToken cancellationToken = default)
            => SendAsync<T>(UnityWebRequest.kHttpVerbGET, path, options, configuration, cancellationToken);

        public Task<ApiResponse<T>> PostAsync<T>(string path, RequestOptions options, IReadableConfiguration configuration = null, CancellationToken cancellationToken = default)
            => SendAsync<T>(UnityWebRequest.kHttpVerbPOST, path, options, configuration, cancellationToken);

        public Task<ApiResponse<T>> PutAsync<T>(string path, RequestOptions options, IReadableConfiguration configuration = null, CancellationToken cancellationToken = default)
            => SendAsync<T>(UnityWebRequest.kHttpVerbPUT, path, options, configuration, cancellationToken);

        public Task<ApiResponse<T>> DeleteAsync<T>(string path, RequestOptions options, IReadableConfiguration configuration = null, CancellationToken cancellationToken = default)
            => SendAsync<T>(UnityWebRequest.kHttpVerbDELETE, path, options, configuration, cancellationToken);

        public Task<ApiResponse<T>> HeadAsync<T>(string path, RequestOptions options, IReadableConfiguration configuration = null, CancellationToken cancellationToken = default)
            => SendAsync<T>(UnityWebRequest.kHttpVerbHEAD, path, options, configuration, cancellationToken);

        public Task<ApiResponse<T>> OptionsAsync<T>(string path, RequestOptions options, IReadableConfiguration configuration = null, CancellationToken cancellationToken = default)
            => SendAsync<T>("OPTIONS", path, options, configuration, cancellationToken);

        public Task<ApiResponse<T>> PatchAsync<T>(string path, RequestOptions options, IReadableConfiguration configuration = null, CancellationToken cancellationToken = default)
            => SendAsync<T>(PatchVerb, path, options, configuration, cancellationToken);

        #endregion

        async Task<ApiResponse<T>> SendAsync<T>(
            string method,
            string path,
            RequestOptions options,
            IReadableConfiguration configuration,
            CancellationToken cancellationToken)
        {
            if (configuration == null)
            {
                throw new ArgumentNullException(nameof(configuration),
                    "UnityWebRequestClient needs a configuration — every generated operation method "
                    + "passes its own Configuration through, so this should never actually be null.");
            }

            var builder = new WebRequestPathBuilder(configuration.BasePath, path);
            if (options.PathParameters != null)
            {
                builder.AddPathParameters(options.PathParameters);
            }
            if (options.QueryParameters != null)
            {
                builder.AddQueryParameters(options.QueryParameters);
            }

            var uri = builder.GetFullUri();
            var retry = Retry;
            string stampedKey = null;
            var replayable = false;
            if (retry != null)
            {
                var key = HeaderValue(options, HiroRetryPolicy.IdempotencyHeader);
                if (!HiroRetryPolicy.IsReplayableMethod(method) && HiroRetryPolicy.HonoursIdempotency(path)
                    && string.IsNullOrEmpty(key))
                {
                    var body = options.Data == null ? null : JsonConvert.SerializeObject(options.Data, SerializerSettings);
                    if (HiroRetryPolicy.ShouldStampIdempotencyKey(method, path, body, key))
                    {
                        // One key per call, not per attempt: every retry is the same logical request.
                        stampedKey = HiroRetryPolicy.NewIdempotencyKey();
                        key = stampedKey;
                    }
                }
                replayable = HiroRetryPolicy.IsReplayable(method, path, key);
            }

            for (var attempt = 0; ; attempt++)
            {
                TimeSpan backoff;
                using (var request = BuildRequest(method, uri, options, rewindFiles: replayable))
                {
                    ApplyHeaders(request, options, configuration);
                    if (stampedKey != null)
                    {
                        request.SetRequestHeader(HiroRetryPolicy.IdempotencyHeader, stampedKey);
                    }

                    if (configuration.Timeout > TimeSpan.Zero)
                    {
                        // UnityWebRequest.timeout is whole seconds; round up so a sub-second
                        // configured timeout never becomes "no timeout at all" (0 means unlimited).
                        var seconds = (int)Math.Ceiling(configuration.Timeout.TotalSeconds);
                        request.timeout = Math.Max(seconds, 1);
                    }

                    var operation = request.SendWebRequest();

                    using (new MainThreadAbort(request, cancellationToken))
                    {
                        while (!operation.isDone)
                        {
                            await Task.Yield();
                        }
                    }

                    cancellationToken.ThrowIfCancellationRequested();

                    if (!replayable || !retry.CanRetry(attempt) || !IsTransient(request))
                    {
                        return BuildResponse<T>(request);
                    }

                    backoff = retry.GetDelay(attempt, request.GetResponseHeader(HiroRetryPolicy.RetryAfterHeader));
                }

                await WaitOnMainThreadAsync(backoff, cancellationToken);
            }
        }

        /// <summary>
        /// Retries and automatic <c>Idempotency-Key</c>s for the buffered calls, with the rules of
        /// <see cref="HiroRetryPolicy"/>; null (the default) sends every request exactly once, as
        /// before.
        /// </summary>
        /// <remarks>
        /// Set <c>Retry = HiroRetryPolicy.Default</c> to retry 429/500/502/503/504 and connection
        /// failures for <c>GET</c>/<c>HEAD</c> and the four idempotent writes (invoke, resume,
        /// workflow execute, documents/extract), which then carry one generated key per call. The
        /// backoff waits on the main thread (<c>Task.Yield</c>, no timer), so it also works on
        /// WebGL, and a cancelled token ends it. Streams (<see cref="StreamAsync"/>) are never
        /// retried.
        /// </remarks>
        public HiroRetryPolicy Retry { get; set; }

        static bool IsTransient(UnityWebRequest request)
        {
            return request.result == UnityWebRequest.Result.ConnectionError
                || HiroRetryPolicy.IsRetryableStatus((int)request.responseCode);
        }

        static async Task WaitOnMainThreadAsync(TimeSpan delay, CancellationToken cancellationToken)
        {
            var until = DateTime.UtcNow + delay;
            while (DateTime.UtcNow < until)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await Task.Yield();
            }
            cancellationToken.ThrowIfCancellationRequested();
        }

        static string HeaderValue(RequestOptions options, string name)
        {
            if (options.HeaderParameters == null)
            {
                return null;
            }
            foreach (var header in options.HeaderParameters)
            {
                if (string.Equals(header.Key, name, StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var value in header.Value)
                    {
                        return value;
                    }
                }
            }
            return null;
        }

        /// <inheritdoc />
        /// <remarks>
        /// Unlike the buffered path above, this cannot just poll <c>operation.isDone</c> and read
        /// the result at the end — that would defeat the point of streaming, delivering every
        /// event only once the whole response has finished. <see cref="SseDownloadHandler"/>'s
        /// <c>onEvent</c> callback fires per dispatched frame from Unity's main-thread player loop
        /// (during <c>ReceiveData</c>); this bridges that push-style callback into a pull-style
        /// <c>await foreach</c> with a plain queue and a <see cref="SemaphoreSlim"/> — both fire on
        /// the same main thread in Unity's single-threaded player loop, so nothing here needs a
        /// lock beyond what already guards the queue against the async continuation reading it
        /// mid-callback.
        /// </remarks>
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

            var builder = new WebRequestPathBuilder(configuration.BasePath, path);
            if (options.PathParameters != null)
            {
                builder.AddPathParameters(options.PathParameters);
            }
            if (options.QueryParameters != null)
            {
                builder.AddQueryParameters(options.QueryParameters);
            }

            var queue = new Queue<(string, string)>();
            var signal = new SemaphoreSlim(0);
            var done = false;

            using var request = BuildRequest(
                options.Data != null ? UnityWebRequest.kHttpVerbPOST : UnityWebRequest.kHttpVerbGET,
                builder.GetFullUri(), options); // every SDK stream with a body is a POST, every one without is a GET
            ApplyHeaders(request, options, configuration);
            request.SetRequestHeader("Accept", "text/event-stream");
            var handler = new SseDownloadHandler((eventName, data) =>
            {
                lock (queue)
                {
                    queue.Enqueue((eventName, data));
                }
                signal.Release();
            });
            request.downloadHandler = handler;

            if (configuration.Timeout > TimeSpan.Zero)
            {
                var seconds = (int)Math.Ceiling(configuration.Timeout.TotalSeconds);
                request.timeout = Math.Max(seconds, 1);
            }

            var operation = request.SendWebRequest();
            operation.completed += _ =>
            {
                done = true;
                signal.Release();
            };

            using var abort = new MainThreadAbort(request, cancellationToken);
            var lastFrame = DateTime.UtcNow;

            while (true)
            {
                // No ConfigureAwait(false): the continuation must resume on Unity's main thread,
                // because it reads and aborts the UnityWebRequest and hands each frame to the
                // caller; SemaphoreSlim would otherwise resume it on a thread-pool thread.
                if (!await WaitForFrameAsync(signal, lastFrame, cancellationToken))
                {
                    request.Abort();
                    throw new TimeoutException(
                        $"No event on the stream for {StreamIdleTimeout.TotalSeconds:0.#} s (StreamIdleTimeout).");
                }
                cancellationToken.ThrowIfCancellationRequested();

                (string EventName, string Data)? item = null;
                lock (queue)
                {
                    if (queue.Count > 0)
                    {
                        item = queue.Dequeue();
                    }
                }

                if (item.HasValue)
                {
                    lastFrame = DateTime.UtcNow;
                    yield return item.Value;
                    continue;
                }

                if (!done)
                {
                    // A spurious wake with nothing queued and the request still running — should
                    // not happen given every Release() above pairs with either an enqueue or the
                    // completion callback, but waiting again is harmless if it ever does.
                    continue;
                }

                if (request.result == UnityWebRequest.Result.ConnectionError
                    || request.result == UnityWebRequest.Result.DataProcessingError)
                {
                    throw new ApiException(0, request.error ?? "The request could not be sent.");
                }

                if ((int)request.responseCode >= 400)
                {
                    // The body is the API's {"error": {"code", "message"}}, so a refused chat
                    // (402 budget_exceeded, 429 rate_limit_exceeded, 409 agents_paused ...)
                    // carries its code in ApiException.HiroCode, as on the buffered path.
                    var errorBody = handler.Text;
                    throw new ApiException((int)request.responseCode,
                        "Error calling API: " + errorBody, errorBody, HeadersOf(request));
                }

                yield break;
            }
        }

        /// <summary>
        /// How long <see cref="StreamAsync"/> waits for the next event before it aborts the request
        /// and throws <see cref="TimeoutException"/>. <see cref="TimeSpan.Zero"/> (the default) waits
        /// for as long as the server keeps the stream open.
        /// </summary>
        /// <remarks>
        /// Only a whole event counts: the server's keep-alive comments do not, so a chat the server
        /// holds open with nothing to say still ends. Unlike <see cref="UnityWebRequest.timeout"/>,
        /// which bounds the whole request, this bounds the gap between two events, so a long answer
        /// that keeps arriving is never cut off. Leave it off for the signal streams, which can be
        /// quiet for minutes, or reconnect with <c>Last-Event-ID</c> when it fires.
        /// </remarks>
        public TimeSpan StreamIdleTimeout { get; set; } = TimeSpan.Zero;

        async Task<bool> WaitForFrameAsync(SemaphoreSlim signal, DateTime lastFrame, CancellationToken cancellationToken)
        {
            if (StreamIdleTimeout <= TimeSpan.Zero)
            {
                await signal.WaitAsync(cancellationToken);
                return true;
            }

            var left = StreamIdleTimeout - (DateTime.UtcNow - lastFrame);
            return left > TimeSpan.Zero && await signal.WaitAsync(left, cancellationToken);
        }

        /// <summary>
        /// Aborts a request when its token is cancelled, on the thread that started the request.
        /// </summary>
        /// <remarks>
        /// Unity refuses <see cref="UnityWebRequest.Abort"/> off its main thread, and a token can be
        /// cancelled from anywhere: <see cref="CancellationTokenSource.CancelAfter(TimeSpan)"/>
        /// cancels from a timer thread. So the abort is posted to the synchronization context that
        /// was current when the request started (Unity's main thread) unless it is already there.
        /// Disposing, which the caller does on that same thread before disposing the request, stops
        /// a posted abort from touching a request that is gone.
        /// </remarks>
        sealed class MainThreadAbort : IDisposable
        {
            readonly UnityWebRequest request;
            readonly SynchronizationContext context = SynchronizationContext.Current;
            readonly CancellationTokenRegistration registration;
            bool disposed;

            internal MainThreadAbort(UnityWebRequest request, CancellationToken cancellationToken)
            {
                this.request = request;
                registration = cancellationToken.Register(OnCancelled);
            }

            void OnCancelled()
            {
                if (context == null || SynchronizationContext.Current == context)
                {
                    AbortIfRunning();
                }
                else
                {
                    context.Post(_ => AbortIfRunning(), null);
                }
            }

            void AbortIfRunning()
            {
                if (!disposed && !request.isDone)
                {
                    request.Abort();
                }
            }

            public void Dispose()
            {
                disposed = true;
                registration.Dispose();
            }
        }

        static UnityWebRequest BuildRequest(string method, string uri, RequestOptions options, bool rewindFiles = false)
        {
            UnityWebRequest request;

            if (options.FileParameters != null && options.FileParameters.Count > 0)
            {
                request = BuildMultipartRequest(method, uri, options, rewindFiles);
            }
            else if (options.Data != null)
            {
                var json = JsonConvert.SerializeObject(options.Data, SerializerSettings);
                request = new UnityWebRequest(uri, method)
                {
                    uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json)),
                    downloadHandler = new DownloadHandlerBuffer(),
                };
                request.SetRequestHeader("Content-Type", "application/json");
            }
            else if (options.FormParameters != null && options.FormParameters.Count > 0)
            {
                var form = new WWWForm();
                foreach (var pair in options.FormParameters)
                {
                    form.AddField(pair.Key, pair.Value);
                }
                request = UnityWebRequest.Post(uri, form);
                request.method = method; // WWWForm always builds a POST; correct it if this was PUT/PATCH.
                request.downloadHandler = new DownloadHandlerBuffer();
            }
            else
            {
                request = new UnityWebRequest(uri, method)
                {
                    downloadHandler = new DownloadHandlerBuffer(),
                };
            }

            return request;
        }

        static UnityWebRequest BuildMultipartRequest(string method, string uri, RequestOptions options, bool rewindFiles)
        {
            var sections = new List<IMultipartFormSection>();

            if (options.FormParameters != null)
            {
                foreach (var pair in options.FormParameters)
                {
                    sections.Add(new MultipartFormDataSection(pair.Key, pair.Value));
                }
            }

            foreach (var pair in options.FileParameters)
            {
                foreach (var file in pair.Value)
                {
                    byte[] bytes;
                    // A retried upload must send the same bytes again, so a seekable file stream
                    // is put back where it started once it has been read.
                    var start = rewindFiles && file.Content.CanSeek ? file.Content.Position : -1;
                    using (var memory = new System.IO.MemoryStream())
                    {
                        file.Content.CopyTo(memory);
                        bytes = memory.ToArray();
                    }
                    if (start >= 0)
                    {
                        file.Content.Position = start;
                    }
                    sections.Add(new MultipartFormFileSection(pair.Key, bytes, file.Name, file.ContentType));
                }
            }

            var boundary = UnityWebRequest.GenerateBoundary();
            var body = UnityWebRequest.SerializeFormSections(sections, boundary);
            var request = new UnityWebRequest(uri, method)
            {
                uploadHandler = new UploadHandlerRaw(body),
                downloadHandler = new DownloadHandlerBuffer(),
            };
            request.SetRequestHeader("Content-Type", "multipart/form-data; boundary="
                + Encoding.UTF8.GetString(boundary));
            return request;
        }

        static void ApplyHeaders(UnityWebRequest request, RequestOptions options, IReadableConfiguration configuration)
        {
            // Default headers first, so a per-request header (added by the generated operation
            // method — e.g. Authorization) can still win if it names the same key.
            if (configuration.DefaultHeaders != null)
            {
                foreach (var header in configuration.DefaultHeaders)
                {
                    request.SetRequestHeader(header.Key, header.Value);
                }
            }

            if (options.HeaderParameters != null)
            {
                foreach (var header in options.HeaderParameters)
                {
                    foreach (var value in header.Value)
                    {
                        request.SetRequestHeader(header.Key, value);
                    }
                }
            }
        }

        static Multimap<string, string> HeadersOf(UnityWebRequest request)
        {
            var headers = new Multimap<string, string>();
            var responseHeaders = request.GetResponseHeaders();
            if (responseHeaders != null)
            {
                foreach (var pair in responseHeaders)
                {
                    headers.Add(pair.Key, pair.Value);
                }
            }
            return headers;
        }

        static ApiResponse<T> BuildResponse<T>(UnityWebRequest request)
        {
            var statusCode = (HttpStatusCode)request.responseCode;
            var headers = HeadersOf(request);

            var rawContent = request.downloadHandler?.text;

            if (request.result == UnityWebRequest.Result.ConnectionError
                || request.result == UnityWebRequest.Result.DataProcessingError)
            {
                // Never reached the server (or the transport itself failed) — there is no
                // status code worth reporting as if it came from Hiro.
                throw new ApiException(0, request.error ?? "The request could not be sent.", rawContent, headers);
            }

            if ((int)statusCode >= 400)
            {
                object errorContent = rawContent;
                if (!string.IsNullOrEmpty(rawContent))
                {
                    try
                    {
                        errorContent = JsonConvert.DeserializeObject(rawContent, SerializerSettings);
                    }
                    catch (JsonException)
                    {
                        // Not JSON — surface the raw text instead of a deserialization failure
                        // that would hide the real error underneath it.
                    }
                }

                throw new ApiException((int)statusCode, $"Error calling API: {rawContent}", errorContent, headers);
            }

            var data = default(T);
            if (typeof(T) != typeof(object) && !string.IsNullOrEmpty(rawContent))
            {
                try
                {
                    data = JsonConvert.DeserializeObject<T>(rawContent, SerializerSettings);
                }
                catch (Exception error) when (error is JsonException || error is ArgumentException
                                              || error is System.IO.InvalidDataException)
                {
                    // A success whose body does not fit the generated model (a value the model's
                    // enum does not know, a required field the server left out, an answer matching
                    // no schema of a oneOf). Thrown as ApiException with the real status and the
                    // raw body, so the caller can still read the answer instead of losing it.
                    throw new ApiException((int)statusCode,
                        $"The answer did not fit {typeof(T).Name}: {error.Message}", rawContent, headers);
                }
            }

            return new ApiResponse<T>(statusCode, headers, data, rawContent);
        }
    }
}
