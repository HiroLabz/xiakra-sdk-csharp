using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace HiroAi.Client
{
    /// <summary>
    /// The escape hatch: any route the API serves, whether or not this SDK has a method for it,
    /// through the same transport, bearer header and <see cref="ApiException"/> mapping as the
    /// generated API classes (and the same retries, when the transport has them).
    /// </summary>
    /// <remarks>
    /// The path is passed whole (<c>/v1/...</c>, with an optional query string) rather than
    /// assembled from a template, because the point is to reach routes the generated code has
    /// never heard of. Bodies are serialized like the generated ones; answers come back as
    /// <see cref="JToken"/> unless a type is named.
    /// <code>
    /// var raw = new HiroRaw(transport, configuration);               // UnityWebRequestClient
    /// var raw = new HiroRaw(new ApiClient(http, basePath), configuration); // .NET
    /// JToken me = await raw.GetAsync("/v1/me");
    /// </code>
    /// </remarks>
    public sealed class HiroRaw
    {
        readonly IAsynchronousClient client;
        readonly IReadableConfiguration configuration;

        /// <summary>Raw calls over <paramref name="client"/>, authenticated by <paramref name="configuration"/>.</summary>
        public HiroRaw(IAsynchronousClient client, IReadableConfiguration configuration)
        {
            this.client = client ?? throw new ArgumentNullException(nameof(client));
            this.configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        }

        /// <summary>Raw calls over <paramref name="http"/> (an <see cref="ApiClient"/> on the configuration's base path).</summary>
        public HiroRaw(HttpClient http, Configuration configuration)
            : this(new ApiClient(http ?? throw new ArgumentNullException(nameof(http)),
                (configuration ?? throw new ArgumentNullException(nameof(configuration))).BasePath), configuration)
        {
        }

        /// <summary><c>GET path</c>.</summary>
        public Task<JToken> GetAsync(string path, CancellationToken cancellationToken = default)
            => SendAsync<JToken>(HttpMethod.Get.Method, path, null, cancellationToken);

        /// <summary><c>GET path</c>, decoded as <typeparamref name="T"/>.</summary>
        public Task<T> GetAsync<T>(string path, CancellationToken cancellationToken = default)
            => SendAsync<T>(HttpMethod.Get.Method, path, null, cancellationToken);

        /// <summary><c>POST path</c> with an optional JSON body.</summary>
        public Task<JToken> PostAsync(string path, object body = null, CancellationToken cancellationToken = default)
            => SendAsync<JToken>(HttpMethod.Post.Method, path, body, cancellationToken);

        /// <summary><c>POST path</c>, decoded as <typeparamref name="T"/>.</summary>
        public Task<T> PostAsync<T>(string path, object body = null, CancellationToken cancellationToken = default)
            => SendAsync<T>(HttpMethod.Post.Method, path, body, cancellationToken);

        /// <summary><c>PATCH path</c> with an optional JSON body.</summary>
        public Task<JToken> PatchAsync(string path, object body = null, CancellationToken cancellationToken = default)
            => SendAsync<JToken>("PATCH", path, body, cancellationToken);

        /// <summary><c>PATCH path</c>, decoded as <typeparamref name="T"/>.</summary>
        public Task<T> PatchAsync<T>(string path, object body = null, CancellationToken cancellationToken = default)
            => SendAsync<T>("PATCH", path, body, cancellationToken);

        /// <summary><c>PUT path</c> with an optional JSON body.</summary>
        public Task<JToken> PutAsync(string path, object body = null, CancellationToken cancellationToken = default)
            => SendAsync<JToken>(HttpMethod.Put.Method, path, body, cancellationToken);

        /// <summary><c>PUT path</c>, decoded as <typeparamref name="T"/>.</summary>
        public Task<T> PutAsync<T>(string path, object body = null, CancellationToken cancellationToken = default)
            => SendAsync<T>(HttpMethod.Put.Method, path, body, cancellationToken);

        /// <summary><c>DELETE path</c> with an optional JSON body.</summary>
        public Task<JToken> DeleteAsync(string path, object body = null, CancellationToken cancellationToken = default)
            => SendAsync<JToken>(HttpMethod.Delete.Method, path, body, cancellationToken);

        /// <summary><c>DELETE path</c>, decoded as <typeparamref name="T"/>.</summary>
        public Task<T> DeleteAsync<T>(string path, object body = null, CancellationToken cancellationToken = default)
            => SendAsync<T>(HttpMethod.Delete.Method, path, body, cancellationToken);

        /// <summary>
        /// Any method. A refusal (status 400 and up) throws <see cref="ApiException"/> with the API's
        /// code, message, request id and body, exactly as a generated method does.
        /// </summary>
        public async Task<T> SendAsync<T>(string method, string path, object body, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(method))
            {
                throw new ArgumentException("A method is required.", nameof(method));
            }
            if (string.IsNullOrEmpty(path) || path[0] != '/')
            {
                throw new ArgumentException("Pass the whole API path, starting with /v1/.", nameof(path));
            }

            var options = new RequestOptions();
            var query = path.IndexOf('?');
            var route = query < 0 ? path : path.Substring(0, query);
            if (query >= 0)
            {
                AddQuery(options, path.Substring(query + 1));
            }

            options.HeaderParameters.Add("Accept", "application/json");
            if (body != null)
            {
                options.HeaderParameters.Add("Content-Type", "application/json");
                options.Data = body;
            }
            if (!string.IsNullOrEmpty(configuration.AccessToken))
            {
                options.HeaderParameters.Add("Authorization", "Bearer " + configuration.AccessToken);
            }

            Task<ApiResponse<T>> call;
            switch (method.ToUpperInvariant())
            {
                case "GET":
                    call = client.GetAsync<T>(route, options, configuration, cancellationToken);
                    break;
                case "POST":
                    call = client.PostAsync<T>(route, options, configuration, cancellationToken);
                    break;
                case "PUT":
                    call = client.PutAsync<T>(route, options, configuration, cancellationToken);
                    break;
                case "PATCH":
                    call = client.PatchAsync<T>(route, options, configuration, cancellationToken);
                    break;
                case "DELETE":
                    call = client.DeleteAsync<T>(route, options, configuration, cancellationToken);
                    break;
                case "HEAD":
                    call = client.HeadAsync<T>(route, options, configuration, cancellationToken);
                    break;
                default:
                    throw new ArgumentException("Unsupported method " + method + ".", nameof(method));
            }

            var response = await call.ConfigureAwait(false);
            var error = Configuration.DefaultExceptionFactory("Raw " + method.ToUpperInvariant() + " " + route, response);
            if (error != null)
            {
                throw error;
            }
            return response.Data;
        }

        static void AddQuery(RequestOptions options, string query)
        {
            foreach (var pair in query.Split('&'))
            {
                if (pair.Length == 0)
                {
                    continue;
                }
                var equals = pair.IndexOf('=');
                var name = Uri.UnescapeDataString((equals < 0 ? pair : pair.Substring(0, equals)).Replace('+', ' '));
                var value = equals < 0 ? string.Empty : Uri.UnescapeDataString(pair.Substring(equals + 1).Replace('+', ' '));
                // The path builder escapes each value again, so the unescaped form goes in.
                options.QueryParameters.Add(name, value);
            }
        }
    }
}
