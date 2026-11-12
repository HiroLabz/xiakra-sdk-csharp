using System;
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
