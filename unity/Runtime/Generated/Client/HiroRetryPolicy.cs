using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HiroAi.Client
{
    /// <summary>
    /// When a request may be sent again, how long to wait first, and which writes carry an
    /// <c>Idempotency-Key</c>. The rules of the TypeScript SDK's <c>http.ts</c>, shared by
    /// <see cref="HiroRetryHandler"/> (the .NET <c>HttpClient</c> pipeline) and Unity's
    /// <c>UnityWebRequestClient.Retry</c>.
    /// </summary>
    /// <remarks>
    /// Hand-written, not generated. A request is only replayed when re-sending it cannot run or
    /// bill twice: a <c>GET</c>/<c>HEAD</c>, or a write to one of the four routes that answer a
    /// repeated key with the stored result (<c>POST /v1/agent/invoke</c>,
    /// <c>POST /v1/agent/resume</c>, <c>POST /v1/agents/{id}/workflow/execute</c>,
    /// <c>POST /v1/documents/extract</c>) carrying a key. The key is made once per call, never
    /// per attempt, so every retry is the same logical request. A <c>store: false</c> run gets
    /// no automatic key (the API refuses one there with a 422), so it is not replayed. Streams
    /// are never retried; a caller's key on <c>POST /v1/agent/stream</c> is forwarded as is.
    /// <para>Off unless enabled: neither transport retries until it is given a policy.</para>
    /// </remarks>
    public sealed class HiroRetryPolicy
    {
        /// <summary>Retries after the first attempt, as in the TypeScript SDK.</summary>
        public const int DefaultMaxRetries = 3;

        /// <summary>The <c>Idempotency-Key</c> request header.</summary>
        public const string IdempotencyHeader = "Idempotency-Key";

        /// <summary>The <c>Retry-After</c> response header, in seconds.</summary>
        public const string RetryAfterHeader = "Retry-After";

        /// <summary>The run body field that, set to <c>false</c>, asks the API to keep nothing.</summary>
        public const string StoreField = "store";

        /// <summary>The first backoff: 250 ms, doubled per attempt.</summary>
        public static readonly TimeSpan DefaultBaseDelay = TimeSpan.FromMilliseconds(250);

        /// <summary>No single wait is longer than this, whatever <c>Retry-After</c> says.</summary>
        public static readonly TimeSpan DefaultMaxDelay = TimeSpan.FromSeconds(20);

        // Declared before RetryableStatuses: static fields initialize in textual order.
        static readonly HashSet<int> RetryableStatusSet = new HashSet<int> { 429, 500, 502, 503, 504 };

        /// <summary>The statuses the API declares transient.</summary>
        public static readonly IReadOnlyCollection<int> RetryableStatuses = RetryableStatusSet;

        /// <summary>The fixed-path routes that replay a stored result for a repeated key.</summary>
        public static readonly IReadOnlyCollection<string> IdempotentPaths = new[]
        {
            "/v1/agent/invoke",
            "/v1/agent/resume",
            "/v1/documents/extract",
        };

        // The agent id is in the path; "[^/]+" also matches the generator's "{agent_id}" template.
        static readonly Regex WorkflowExecutePattern = new Regex(
            @"/v1/agents/[^/]+/workflow/execute$", RegexOptions.CultureInvariant);

        /// <summary>A policy with the TypeScript SDK's numbers: 3 retries, 250 ms doubling, 20 s cap.</summary>
        public static HiroRetryPolicy Default => new HiroRetryPolicy();

        /// <summary>Retries after the first attempt; 0 sends every request once.</summary>
        public int MaxRetries { get; set; } = DefaultMaxRetries;

        /// <summary>The first backoff, doubled per attempt when the response names no <c>Retry-After</c>.</summary>
        public TimeSpan BaseDelay { get; set; } = DefaultBaseDelay;

        /// <summary>The longest single wait.</summary>
        public TimeSpan MaxDelay { get; set; } = DefaultMaxDelay;

        /// <summary>Whether another attempt is allowed after attempt <paramref name="attempt"/> (0-based).</summary>
        public bool CanRetry(int attempt)
        {
            return attempt < MaxRetries;
        }

        /// <summary>
        /// The wait before the attempt after <paramref name="attempt"/>: <c>Retry-After</c> when the
        /// response sent a number of seconds, else <see cref="BaseDelay"/> doubled per attempt;
        /// never more than <see cref="MaxDelay"/>.
        /// </summary>
        public TimeSpan GetDelay(int attempt, string retryAfter)
        {
            var seconds = ParseSeconds(retryAfter);
            var cap = MaxDelay.TotalMilliseconds;
            if (seconds.HasValue && seconds.Value >= 0)
            {
                return TimeSpan.FromMilliseconds(Math.Min(seconds.Value * 1000, cap));
            }
            var factor = Math.Pow(2, Math.Max(0, Math.Min(attempt, 30)));
            return TimeSpan.FromMilliseconds(Math.Min(BaseDelay.TotalMilliseconds * factor, cap));
        }

        /// <summary>Whether <paramref name="status"/> is one the API declares transient.</summary>
        public static bool IsRetryableStatus(int status)
        {
            return RetryableStatusSet.Contains(status);
        }

        /// <summary>Whether the method itself is safe to repeat (<c>GET</c>, <c>HEAD</c>).</summary>
        public static bool IsReplayableMethod(string method)
        {
            return string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase)
                || string.Equals(method, "HEAD", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>A path without its query string.</summary>
        public static string RouteOf(string path)
        {
            if (path == null)
            {
                return string.Empty;
            }
            var query = path.IndexOf('?');
            return query < 0 ? path : path.Substring(0, query);
        }

        /// <summary>
        /// Whether writes to this route may be stamped with, and replayed under, an
        /// <c>Idempotency-Key</c>. Matches the end of the path, so a base path prefix
        /// (<c>/api/v1/agent/invoke</c>) and the generator's <c>{agent_id}</c> template both match.
        /// </summary>
        public static bool HonoursIdempotency(string path)
        {
            var route = RouteOf(path).TrimEnd('/');
            foreach (var idempotent in IdempotentPaths)
            {
                if (route.EndsWith(idempotent, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return WorkflowExecutePattern.IsMatch(route);
        }

        /// <summary>Whether re-sending this request cannot duplicate a side effect.</summary>
        public static bool IsReplayable(string method, string path, string idempotencyKey)
        {
            if (IsReplayableMethod(method))
            {
                return true;
            }
            return HonoursIdempotency(path) && !string.IsNullOrEmpty(idempotencyKey);
        }

        /// <summary>
        /// Whether this call should get an automatic key: a write to an idempotent route that
        /// carries none yet and does not ask the API to keep nothing.
        /// </summary>
        public static bool ShouldStampIdempotencyKey(string method, string path, string jsonBody, string existingKey)
        {
            return !IsReplayableMethod(method)
                && HonoursIdempotency(path)
                && string.IsNullOrEmpty(existingKey)
                && !KeepsNothing(jsonBody);
        }

        /// <summary>Whether the JSON body is an object with <c>"store": false</c>.</summary>
        public static bool KeepsNothing(string jsonBody)
        {
            if (string.IsNullOrWhiteSpace(jsonBody))
            {
                return false;
            }
            try
            {
                using (var reader = new JsonTextReader(new System.IO.StringReader(jsonBody)))
                {
                    reader.DateParseHandling = DateParseHandling.None;
                    var body = JToken.ReadFrom(reader) as JObject;
                    var store = body?[StoreField];
                    return store != null && store.Type == JTokenType.Boolean && !store.Value<bool>();
                }
            }
            catch (JsonException)
            {
                return false;
            }
        }

        /// <summary>A fresh key for one logical call.</summary>
        public static string NewIdempotencyKey()
        {
            return Guid.NewGuid().ToString();
        }

        static double? ParseSeconds(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }
            double seconds;
            if (double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out seconds)
                && !double.IsNaN(seconds) && !double.IsInfinity(seconds))
            {
                return seconds;
            }
            return null;
        }
    }
}
