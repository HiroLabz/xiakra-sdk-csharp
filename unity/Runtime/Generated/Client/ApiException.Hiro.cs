using System;
using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HiroAi.Client
{
    /// <summary>
    /// Hand-written companion of the generated <see cref="ApiException"/>: the API's own string
    /// error code and message, read from the <c>{"error": {"code", "message"}}</c> body every
    /// Hiro error uses. <see cref="ApiException.ErrorCode"/> stays the HTTP status.
    /// </summary>
    /// <remarks>
    /// <c>generate.py</c> marks the generated class <c>partial</c> so this file survives
    /// regeneration. Parsing is lazy and never throws: a body that is not Hiro's envelope (a proxy
    /// error page, an empty body, a transport failure) leaves both properties null.
    /// </remarks>
    public partial class ApiException
    {
        bool hiroErrorParsed;
        string hiroCode;
        string hiroMessage;
        JObject hiroDetails;

        /// <summary>
        /// The API's error code, such as <c>budget_exceeded</c>, <c>rate_limit_exceeded</c> or
        /// <c>agents_paused</c> (see <see cref="HiroErrorCodes"/>); null when the body has none.
        /// </summary>
        public string HiroCode
        {
            get
            {
                ParseHiroError();
                return hiroCode;
            }
        }

        /// <summary>The API's human-readable error message; null when the body has none.</summary>
        public string HiroMessage
        {
            get
            {
                ParseHiroError();
                return hiroMessage;
            }
        }

        /// <summary>True when <see cref="HiroCode"/> is exactly <paramref name="code"/>.</summary>
        public bool HasHiroCode(string code)
        {
            return code != null && string.Equals(HiroCode, code, StringComparison.Ordinal);
        }

        void ParseHiroError()
        {
            if (hiroErrorParsed)
            {
                return;
            }
            hiroErrorParsed = true;

            var error = ErrorObject(ErrorContent);
            if (error == null)
            {
                return;
            }
            hiroCode = StringValue(error["code"]);
            hiroMessage = StringValue(error["message"]);
            hiroDetails = error["details"] as JObject;
        }

        /// <summary>
        /// The API's <c>error.details</c>: which field a 422 rejected, why a limit fired
        /// (<c>retry_after_seconds</c>). Null when the body has none.
        /// </summary>
        public JObject Details
        {
            get
            {
                ParseHiroError();
                return hiroDetails;
            }
        }

        /// <summary>
        /// The response's <c>x-request-id</c> (or <c>request-id</c>), the id support looks a failed
        /// call up by; null when the API or a proxy sent none.
        /// </summary>
        public string RequestId
        {
            get
            {
                foreach (var name in RequestIdHeaders)
                {
                    var value = HeaderValue(name);
                    if (!string.IsNullOrEmpty(value))
                    {
                        return value;
                    }
                }
                return null;
            }
        }

        /// <summary>
        /// How long the API asked the caller to wait: the <c>Retry-After</c> header, or the same
        /// number repeated as <c>details.retry_after_seconds</c>. Null when neither is present.
        /// </summary>
        public double? RetryAfterSeconds
        {
            get
            {
                var header = SecondsOf(HeaderValue(HiroRetryPolicy.RetryAfterHeader));
                if (header.HasValue)
                {
                    return header;
                }
                var detail = Details?[RetryAfterDetail];
                if (detail == null)
                {
                    return null;
                }
                if (detail.Type == JTokenType.Integer || detail.Type == JTokenType.Float)
                {
                    return detail.Value<double>();
                }
                return detail.Type == JTokenType.String ? SecondsOf(detail.Value<string>()) : null;
            }
        }

        /// <summary>The response body as received (text), or null when there was none.</summary>
        public string RawBody
        {
            get
            {
                var content = ErrorContent;
                if (content == null)
                {
                    return null;
                }
                if (content is string text)
                {
                    return text;
                }
                if (content is JToken token)
                {
                    return token.ToString(Formatting.None);
                }
                try
                {
                    return JsonConvert.SerializeObject(content);
                }
                catch (Exception)
                {
                    return content.ToString();
                }
            }
        }

        /// <summary>What kind of failure this is, by HTTP status (see <see cref="HiroErrorKind"/>).</summary>
        public HiroErrorKind Kind
        {
            get
            {
                switch (ErrorCode)
                {
                    case 401:
                    case 403:
                        return HiroErrorKind.Auth;
                    case 402:
                        return HiroErrorKind.PaymentRequired;
                    case 404:
                        return HiroErrorKind.NotFound;
                    case 422:
                        return HiroErrorKind.Validation;
                    case 429:
                        return HiroErrorKind.RateLimit;
                    case 0:
                        if (HasHiroCode(HiroErrors.TimeoutCode))
                        {
                            return HiroErrorKind.Timeout;
                        }
                        return HasHiroCode(HiroErrors.CancelledCode) ? HiroErrorKind.Cancelled : HiroErrorKind.Transport;
                    default:
                        return HiroErrorKind.Api;
                }
            }
        }

        /// <summary>
        /// The line for an error tracker, in the TypeScript SDK's format:
        /// <c>NotFoundError [404 not_found request req_abc]: No such agent.</c> The message is the
        /// API's own; the status, code and request id are what trace the call.
        /// </summary>
        public string Summary
        {
            get
            {
                var code = HiroCode ?? (ErrorCode == 0 ? HiroErrors.TransportCode : HiroErrors.DefaultCode);
                var requestId = RequestId;
                var id = requestId == null ? string.Empty : " request " + requestId;
                var message = HiroMessage
                    ?? (ErrorCode == 0 ? Message : "Request failed with status " + ErrorCode.ToString(CultureInfo.InvariantCulture));
                return HiroErrors.KindName(Kind) + " [" + ErrorCode.ToString(CultureInfo.InvariantCulture) + " " + code + id + "]: " + message;
            }
        }

        /// <summary><see cref="Summary"/> on the first line, then the exception's usual details and stack trace.</summary>
        public override string ToString()
        {
            return Summary + Environment.NewLine + base.ToString();
        }

        static readonly string[] RequestIdHeaders = { "x-request-id", "request-id" };

        const string RetryAfterDetail = "retry_after_seconds";

        string HeaderValue(string name)
        {
            if (Headers == null)
            {
                return null;
            }
            foreach (var header in Headers)
            {
                if (header.Value == null || !string.Equals(header.Key, name, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                foreach (var value in header.Value)
                {
                    if (!string.IsNullOrEmpty(value))
                    {
                        return value;
                    }
                }
            }
            return null;
        }

        static double? SecondsOf(string value)
        {
            double seconds;
            if (!string.IsNullOrWhiteSpace(value)
                && double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out seconds)
                && !double.IsNaN(seconds) && !double.IsInfinity(seconds))
            {
                return seconds;
            }
            return null;
        }

        static JObject ErrorObject(object content)
        {
            JToken body;
            try
            {
                if (content == null)
                {
                    return null;
                }
                if (content is JToken token)
                {
                    body = token;
                }
                else if (content is string text)
                {
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        return null;
                    }
                    using (var reader = new JsonTextReader(new System.IO.StringReader(text)))
                    {
                        reader.DateParseHandling = DateParseHandling.None;
                        body = JToken.ReadFrom(reader);
                    }
                }
                else
                {
                    body = JToken.FromObject(content);
                }
            }
            catch (Exception)
            {
                // Not JSON, or not serializable: there is no Hiro code to read.
                return null;
            }
            return (body as JObject)?["error"] as JObject;
        }

        static string StringValue(JToken token)
        {
            return token != null && token.Type == JTokenType.String ? token.Value<string>() : null;
        }
    }

    /// <summary>What kind of failure an SDK call ended in; see <see cref="HiroErrors.KindOf"/>.</summary>
    public enum HiroErrorKind
    {
        /// <summary>Any other refusal from the API (400, 409, 5xx ...).</summary>
        Api = 0,

        /// <summary>401 or 403: the credential is missing, invalid or not allowed.</summary>
        Auth,

        /// <summary>402: budget or credits (see <see cref="HiroErrorCodes"/>).</summary>
        PaymentRequired,

        /// <summary>404.</summary>
        NotFound,

        /// <summary>422: the request was refused as invalid; <see cref="ApiException.Details"/> says why.</summary>
        Validation,

        /// <summary>429: <see cref="ApiException.RetryAfterSeconds"/> says how long to wait.</summary>
        RateLimit,

        /// <summary>The request never got an HTTP answer (connection failure, DNS ...).</summary>
        Transport,

        /// <summary>The SDK's own clock ran out (the configuration's timeout, a stream's idle timeout).</summary>
        Timeout,

        /// <summary>The caller's own cancellation token fired.</summary>
        Cancelled,

        /// <summary>Not a failure the SDK raised.</summary>
        Other,
    }

    /// <summary>Classifies whatever an SDK call threw, including the timeouts and cancellations that are not <see cref="ApiException"/>s.</summary>
    public static class HiroErrors
    {
        /// <summary>The code an error without one reports, as in the TypeScript SDK.</summary>
        public const string DefaultCode = "http_error";

        /// <summary>The code of a request that never got an HTTP answer.</summary>
        public const string TransportCode = "transport_error";

        /// <summary>The code of a request the SDK's own clock ended.</summary>
        public const string TimeoutCode = "timeout";

        /// <summary>The code of a request the caller cancelled.</summary>
        public const string CancelledCode = "request_cancelled";

        /// <summary>
        /// The kind of <paramref name="error"/>: an <see cref="ApiException"/>'s <see cref="ApiException.Kind"/>;
        /// <see cref="HiroErrorKind.Timeout"/> for the generated client's timeout (a
        /// <see cref="System.Threading.Tasks.TaskCanceledException"/> wrapping a <see cref="TimeoutException"/>)
        /// or a stream's idle <see cref="TimeoutException"/>; <see cref="HiroErrorKind.Cancelled"/> for any
        /// other <see cref="OperationCanceledException"/>.
        /// </summary>
        public static HiroErrorKind KindOf(Exception error)
        {
            if (error == null)
            {
                return HiroErrorKind.Other;
            }
            if (error is ApiException api)
            {
                return api.Kind;
            }
            if (error is TimeoutException || error.InnerException is TimeoutException)
            {
                return HiroErrorKind.Timeout;
            }
            if (error is OperationCanceledException)
            {
                return HiroErrorKind.Cancelled;
            }
            if (error is System.Net.Http.HttpRequestException)
            {
                return HiroErrorKind.Transport;
            }
            return HiroErrorKind.Other;
        }

        /// <summary>The TypeScript SDK's class name for a kind, used by <see cref="ApiException.Summary"/>.</summary>
        public static string KindName(HiroErrorKind kind)
        {
            switch (kind)
            {
                case HiroErrorKind.Auth:
                    return "AuthError";
                case HiroErrorKind.PaymentRequired:
                    return "PaymentRequiredError";
                case HiroErrorKind.NotFound:
                    return "NotFoundError";
                case HiroErrorKind.Validation:
                    return "ValidationError";
                case HiroErrorKind.RateLimit:
                    return "RateLimitError";
                case HiroErrorKind.Timeout:
                    return "TimeoutError";
                case HiroErrorKind.Cancelled:
                    return "AbortError";
                default:
                    return "HiroError";
            }
        }
    }

    /// <summary>
    /// The error codes the API answers a refused call with, for <see cref="ApiException.HiroCode"/>.
    /// Not exhaustive: the server may add codes, so treat an unknown one as a generic failure.
    /// </summary>
    public static class HiroErrorCodes
    {
        /// <summary>402: the agent spent its own budget for the window.</summary>
        public const string BudgetExceeded = "budget_exceeded";

        /// <summary>402: the workspace has no credits left.</summary>
        public const string InsufficientCredits = "insufficient_credits";

        /// <summary>402: an admin froze platform-billed spend in the workspace.</summary>
        public const string SpendFrozen = "spend_frozen";

        /// <summary>402: the agent's team spent its budget for the window.</summary>
        public const string TeamBudgetExceeded = "team_budget_exceeded";

        /// <summary>402: the team passed its soft limit and no overage is approved.</summary>
        public const string TeamBudgetSoftLimit = "team_budget_soft_limit";

        /// <summary>429: too many requests or tokens per minute for the agent.</summary>
        public const string RateLimitExceeded = "rate_limit_exceeded";

        /// <summary>429: too many runs of the agent at once.</summary>
        public const string ConcurrencyLimitExceeded = "concurrency_limit_exceeded";

        /// <summary>409: an admin paused every agent in the workspace.</summary>
        public const string AgentsPaused = "agents_paused";

        /// <summary>409: the agent is not active (paused or archived).</summary>
        public const string AgentNotActive = "agent_not_active";
    }
}
