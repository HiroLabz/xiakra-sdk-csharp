using System;

namespace HiroAi.Client
{
    /// <summary>Thrown when no API host was configured; the SDK has no default host to fall back to.</summary>
    public sealed class MissingBaseUrlException : InvalidOperationException
    {
        /// <summary>The refusal, naming <c>HIRO_API_BASE</c>.</summary>
        public MissingBaseUrlException() : base(
            "No API host. Set " + HiroSettings.ApiBaseEnv + " to your hiro-ai API root (for example "
            + "https://api.example.com), or pass baseUrl. There is no default host, so your key is never "
            + "sent anywhere you did not name.")
        {
        }
    }

    /// <summary>
    /// The API key, host and product a client is built from, read from <c>HIRO_API_KEY</c>,
    /// <c>HIRO_API_BASE</c> and <c>HIRO_PRODUCT</c> as the TypeScript SDK reads them.
    /// </summary>
    /// <remarks>
    /// There is no default host: a missing base is refused with <see cref="MissingBaseUrlException"/>
    /// before any request is built, so a key never leaves the process for a host the caller did not
    /// name. The key never appears in <see cref="ToString"/>.
    /// <code>
    /// var settings = HiroSettings.FromEnvironment();
    /// using var agents = new AgentsApi(new HttpClient(new HiroRetryHandler()), settings.ToConfiguration());
    /// </code>
    /// </remarks>
    public sealed class HiroSettings
    {
        /// <summary>The API key variable.</summary>
        public const string ApiKeyEnv = "HIRO_API_KEY";

        /// <summary>The API host variable.</summary>
        public const string ApiBaseEnv = "HIRO_API_BASE";

        /// <summary>The product slug variable.</summary>
        public const string ProductEnv = "HIRO_PRODUCT";

        /// <summary>The product a key is assumed to be issued for when none is named.</summary>
        public const string DefaultProduct = "hiro-console";

        /// <summary>This SDK's name in <c>User-Agent</c>.</summary>
        public const string SdkProduct = "xiakra-sdk-csharp";

        /// <summary>This SDK's version, as in <c>HiroAi.csproj</c>.</summary>
        public const string SdkVersion = "0.1.0";

        /// <summary>This SDK's language in <c>X-Hiro-Lang</c>.</summary>
        public const string SdkLanguage = "csharp";

        /// <summary>The header naming the SDK's language.</summary>
        public const string LanguageHeader = "X-Hiro-Lang";

        /// <summary>The header naming the SDK's version.</summary>
        public const string VersionHeader = "X-Hiro-Package-Version";

        /// <summary>The header naming the runtime.</summary>
        public const string RuntimeHeader = "X-Hiro-Runtime";

        /// <summary>The runtime this SDK reports.</summary>
        public const string Runtime = "dotnet";

        const string Redacted = "[redacted]";

        /// <summary>Settings from explicit values; a blank base URL or key is refused.</summary>
        /// <param name="apiKey">A Hiro API key or session token, without the <c>Bearer</c> prefix.</param>
        /// <param name="baseUrl">The API root, such as <c>https://api.example.com</c>.</param>
        /// <param name="product">The product slug the key is issued for; <see cref="DefaultProduct"/> when blank.</param>
        public HiroSettings(string apiKey, string baseUrl, string product = null)
        {
            var host = Trimmed(baseUrl);
            if (host == null)
            {
                throw new MissingBaseUrlException();
            }
            var key = Trimmed(apiKey);
            if (key == null)
            {
                throw new ArgumentException(
                    "No API key. Set " + ApiKeyEnv + " or pass apiKey.", nameof(apiKey));
            }
            ApiKey = key;
            BaseUrl = host.TrimEnd('/');
            Product = Trimmed(product) ?? DefaultProduct;
        }

        /// <summary>
        /// Settings from the explicit values given, falling back to <c>HIRO_API_KEY</c>,
        /// <c>HIRO_API_BASE</c> and <c>HIRO_PRODUCT</c>.
        /// </summary>
        /// <param name="apiKey">Overrides <c>HIRO_API_KEY</c>.</param>
        /// <param name="baseUrl">Overrides <c>HIRO_API_BASE</c>.</param>
        /// <param name="product">Overrides <c>HIRO_PRODUCT</c>.</param>
        /// <param name="readVariable">Reads one variable; <see cref="Environment.GetEnvironmentVariable(string)"/> by default.</param>
        /// <exception cref="MissingBaseUrlException">Neither <paramref name="baseUrl"/> nor <c>HIRO_API_BASE</c> is set.</exception>
        public static HiroSettings FromEnvironment(
            string apiKey = null,
            string baseUrl = null,
            string product = null,
            Func<string, string> readVariable = null)
        {
            Func<string, string> read = readVariable;
            if (read == null)
            {
                read = name => Environment.GetEnvironmentVariable(name);
            }
            return new HiroSettings(
                Trimmed(apiKey) ?? read(ApiKeyEnv),
                Trimmed(baseUrl) ?? read(ApiBaseEnv),
                Trimmed(product) ?? read(ProductEnv));
        }

        /// <summary>The credential. Never printed by <see cref="ToString"/>.</summary>
        public string ApiKey { get; }

        /// <summary>The API root, without a trailing slash.</summary>
        public string BaseUrl { get; }

        /// <summary>The product slug run bodies carry.</summary>
        public string Product { get; }

        /// <summary>
        /// A generated-client <see cref="Configuration"/> for these settings: base path, bearer key,
        /// <c>User-Agent</c> and the <c>X-Hiro-Lang</c>/<c>X-Hiro-Package-Version</c>/<c>X-Hiro-Runtime</c>
        /// headers the TypeScript SDK sends.
        /// </summary>
        public Configuration ToConfiguration()
        {
            var configuration = new Configuration
            {
                BasePath = BaseUrl,
                AccessToken = ApiKey,
                UserAgent = SdkProduct + "/" + SdkVersion,
            };
            configuration.DefaultHeaders[LanguageHeader] = SdkLanguage;
            configuration.DefaultHeaders[VersionHeader] = SdkVersion;
            configuration.DefaultHeaders[RuntimeHeader] = Runtime;
            return configuration;
        }

        /// <summary>The settings with the key redacted.</summary>
        public override string ToString()
        {
            return "HiroSettings { BaseUrl = " + BaseUrl + ", Product = " + Product + ", ApiKey = " + Redacted + " }";
        }

        static string Trimmed(string value)
        {
            if (value == null)
            {
                return null;
            }
            var trimmed = value.Trim();
            return trimmed.Length == 0 ? null : trimmed;
        }
    }
}
