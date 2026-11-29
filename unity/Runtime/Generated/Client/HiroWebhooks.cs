using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HiroAi.Client
{
    /// <summary>A webhook delivery that failed verification; answer it with a 400 and do not process it.</summary>
    public sealed class SignatureVerificationException : Exception
    {
        /// <summary>A verification failure with its reason.</summary>
        public SignatureVerificationException(string message) : base(message)
        {
        }

        /// <summary>A verification failure caused by <paramref name="inner"/>.</summary>
        public SignatureVerificationException(string message, Exception inner) : base(message, inner)
        {
        }
    }

    /// <summary>A verified webhook delivery: its envelope fields, and the whole parsed body.</summary>
    public sealed class HiroWebhookEvent
    {
        internal HiroWebhookEvent(JObject raw)
        {
            Raw = raw;
            Id = StringOf(raw["id"]);
            EventType = StringOf(raw["event_type"]);
            Payload = raw["payload"];
            var livemode = raw["livemode"];
            Livemode = livemode != null && livemode.Type == JTokenType.Boolean ? livemode.Value<bool>() : (bool?)null;
        }

        /// <summary>The delivery's <c>id</c>; use it to drop a repeated delivery.</summary>
        public string Id { get; }

        /// <summary>The delivery's <c>event_type</c>, such as <c>agent.run.completed</c>.</summary>
        public string EventType { get; }

        /// <summary>The delivery's <c>payload</c>; null when it has none.</summary>
        public JToken Payload { get; }

        /// <summary>The delivery's <c>livemode</c>; null when it has none.</summary>
        public bool? Livemode { get; }

        /// <summary>The whole delivery body as parsed.</summary>
        public JObject Raw { get; }

        static string StringOf(JToken token)
        {
            return token != null && token.Type == JTokenType.String ? token.Value<string>() : null;
        }
    }

    /// <summary>
    /// Verifies a Hiro webhook delivery, as the TypeScript SDK's <c>constructEvent</c> does:
    /// HMAC-SHA256 of <c>&lt;timestamp&gt;.&lt;raw body&gt;</c> with the endpoint's signing secret,
    /// sent as <c>sha256=&lt;hex&gt;</c> in <c>x-hiro-signature</c>, compared in constant time, and
    /// refused when <c>x-hiro-timestamp</c> is outside the tolerance (a replayed delivery).
    /// </summary>
    /// <remarks>
    /// Verify the raw request body exactly as received, never a re-serialised object: one changed
    /// byte changes the signature. A blank secret is refused rather than trusted, because an HMAC
    /// over an empty key is something every forger can compute.
    /// </remarks>
    public static class HiroWebhooks
    {
        /// <summary>The replay window, in seconds, either side of now.</summary>
        public const int DefaultToleranceSeconds = 300;

        /// <summary>The prefix of the signature header's value.</summary>
        public const string SignaturePrefix = "sha256=";

        /// <summary>The request header carrying the signature.</summary>
        public const string SignatureHeader = "x-hiro-signature";

        /// <summary>The request header carrying the Unix time the delivery was signed at.</summary>
        public const string TimestampHeader = "x-hiro-timestamp";

        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        /// <summary>
        /// Verifies a delivery and returns its parsed body; throws
        /// <see cref="SignatureVerificationException"/> if anything is off.
        /// </summary>
        /// <param name="payload">The raw request body.</param>
        /// <param name="signature">The <c>x-hiro-signature</c> header.</param>
        /// <param name="timestamp">The <c>x-hiro-timestamp</c> header.</param>
        /// <param name="secret">The endpoint's signing secret.</param>
        /// <param name="toleranceSeconds">How old (or how far ahead) a delivery may be.</param>
        public static HiroWebhookEvent ConstructEvent(
            string payload,
            string signature,
            string timestamp,
            string secret,
            int toleranceSeconds = DefaultToleranceSeconds)
        {
            return ConstructEvent(payload, signature, timestamp, secret, toleranceSeconds, DateTimeOffset.UtcNow);
        }

        /// <summary><see cref="ConstructEvent(string, string, string, string, int)"/> against a given clock.</summary>
        public static HiroWebhookEvent ConstructEvent(
            string payload,
            string signature,
            string timestamp,
            string secret,
            int toleranceSeconds,
            DateTimeOffset now)
        {
            if (string.IsNullOrWhiteSpace(secret))
            {
                throw new SignatureVerificationException(
                    "No webhook signing secret. Verification was asked to trust an empty key, which every "
                    + "forged delivery would pass; set the endpoint's signing secret in this environment "
                    + "before verifying.");
            }
            if (string.IsNullOrWhiteSpace(signature))
            {
                throw new SignatureVerificationException(
                    "The delivery carries no signature header. An unsigned request is never a Hiro webhook; "
                    + "reject it with a 400 rather than processing it.");
            }
            AssertFresh(timestamp, toleranceSeconds, now);

            var expected = ComputeSignature(timestamp, payload ?? string.Empty, secret);
            if (!FixedTimeEquals(expected, signature))
            {
                throw new SignatureVerificationException(
                    "Webhook signature does not match. Check you are using this endpoint's own signing "
                    + "secret and verifying the raw request body, not a re-serialised object.");
            }

            try
            {
                using (var reader = new JsonTextReader(new System.IO.StringReader(payload ?? string.Empty)))
                {
                    reader.DateParseHandling = DateParseHandling.None;
                    var body = JToken.ReadFrom(reader) as JObject;
                    if (body == null)
                    {
                        throw new SignatureVerificationException("The verified webhook body is not a JSON object.");
                    }
                    return new HiroWebhookEvent(body);
                }
            }
            catch (JsonException error)
            {
                throw new SignatureVerificationException("The verified webhook body is not JSON: " + error.Message, error);
            }
        }

        /// <summary>The <c>sha256=&lt;hex&gt;</c> signature of a delivery, as the API computes it.</summary>
        public static string ComputeSignature(string timestamp, string payload, string secret)
        {
            if (secret == null)
            {
                throw new ArgumentNullException(nameof(secret));
            }
            using (var hmac = new HMACSHA256(Utf8.GetBytes(secret)))
            {
                var digest = hmac.ComputeHash(Utf8.GetBytes((timestamp ?? string.Empty) + "." + (payload ?? string.Empty)));
                var hex = new StringBuilder(SignaturePrefix.Length + digest.Length * 2);
                hex.Append(SignaturePrefix);
                foreach (var b in digest)
                {
                    hex.Append(b.ToString("x2", CultureInfo.InvariantCulture));
                }
                return hex.ToString();
            }
        }

        static void AssertFresh(string timestamp, int toleranceSeconds, DateTimeOffset now)
        {
            if (string.IsNullOrWhiteSpace(timestamp))
            {
                throw new SignatureVerificationException(
                    "The delivery carries no timestamp header, so its age cannot be checked.");
            }
            double sent;
            if (!double.TryParse(timestamp.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out sent)
                || double.IsNaN(sent) || double.IsInfinity(sent))
            {
                throw new SignatureVerificationException("Webhook timestamp is not a number.");
            }
            var age = Math.Abs(Math.Floor(now.ToUnixTimeMilliseconds() / 1000.0) - sent);
            if (age > toleranceSeconds)
            {
                throw new SignatureVerificationException(
                    "Webhook timestamp is " + age.ToString("0", CultureInfo.InvariantCulture) + "s old, outside the "
                    + toleranceSeconds.ToString(CultureInfo.InvariantCulture) + "s tolerance. This is either a "
                    + "replayed delivery or a clock skew problem.");
            }
        }

        // Never ==, which returns at the first differing byte and so leaks the correct prefix.
        static bool FixedTimeEquals(string expected, string actual)
        {
            var left = Utf8.GetBytes(expected);
            var right = Utf8.GetBytes(actual);
            if (left.Length != right.Length)
            {
                return false;
            }
            return CryptographicOperations.FixedTimeEquals(left, right);
        }
    }
}
