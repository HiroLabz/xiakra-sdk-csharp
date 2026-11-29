using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using HiroAi.Api;
using HiroAi.Model;
using HiroAi.Streaming;

namespace HiroAi.Client
{
    /// <summary>
    /// One agent's run surface, bound to its id: the TypeScript SDK's <c>client.agent(id)</c>
    /// core (<c>run</c>, <c>ask</c>, <c>resume</c>, <c>stream</c> with <c>stop</c>, <c>stopStream</c>).
    /// A thin layer over the generated <see cref="AgentApi"/>; everything else an agent has is on
    /// the generated API classes.
    /// </summary>
    /// <remarks>
    /// Every request it makes carries <c>X-Hiro-Agent-Id</c>, and every run body carries
    /// <c>agent_id</c>, so one workspace key drives this agent and not the key's default one.
    /// <code>
    /// var agent = new HiroAgent(agentId, new AgentApi(transport, transport, configuration));
    /// var answer = await agent.RunAsync("Summarise today's tickets");
    /// var stream = agent.Stream("Draft the reply");
    /// await foreach (var (name, data) in stream) { if (userCancelled) await stream.StopAsync(); }
    /// </code>
    /// </remarks>
    public sealed class HiroAgent
    {
        /// <summary>The header naming the agent a request runs as.</summary>
        public const string AgentSelectorHeader = "X-Hiro-Agent-Id";

        const string AgentIdField = "agent_id";

        /// <summary>Binds <paramref name="agentId"/> over <paramref name="api"/>'s transport and configuration.</summary>
        /// <param name="agentId">The agent's id.</param>
        /// <param name="api">Any <see cref="AgentApi"/>; its transport and configuration are reused, never changed.</param>
        /// <param name="product">The product slug run bodies carry; <see cref="HiroSettings.DefaultProduct"/> when null.</param>
        public HiroAgent(Guid agentId, AgentApi api, string product = null)
        {
            if (api == null)
            {
                throw new ArgumentNullException(nameof(api));
            }
            Id = agentId;
            Product = string.IsNullOrWhiteSpace(product) ? HiroSettings.DefaultProduct : product;
            Api = new AgentApi(api.Client, api.AsynchronousClient, ScopedConfiguration(api.Configuration, agentId))
            {
                ExceptionFactory = api.ExceptionFactory,
            };
        }

        /// <summary>The agent's id.</summary>
        public Guid Id { get; }

        /// <summary>The product slug run bodies carry.</summary>
        public string Product { get; }

        /// <summary>The generated run-plane API, scoped to this agent (it sends <c>X-Hiro-Agent-Id</c>).</summary>
        public AgentApi Api { get; }

        /// <summary>Runs a turn and returns the whole answer: status, ids, interrupt, output, citations.</summary>
        public Task<InvokeResponse> RunAsync(string message, string idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            return RunAsync(NewRequest(message), idempotencyKey, cancellationToken);
        }

        /// <summary>
        /// Runs <paramref name="request"/> as this agent (its <c>agent_id</c> is set when unset).
        /// <paramref name="idempotencyKey"/> replays the first answer instead of a second charged run.
        /// </summary>
        public Task<InvokeResponse> RunAsync(InvokeRequest request, string idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            return Api.InvokeV1AgentInvokePostAsync(Bind(request), idempotencyKey: idempotencyKey, cancellationToken: cancellationToken);
        }

        /// <summary>
        /// Runs a turn and returns only its structured output: null when the run paused for input or
        /// was blocked, both ordinary outcomes. <see cref="RunAsync(string, string, CancellationToken)"/>
        /// returns the whole answer when the status matters.
        /// </summary>
        public async Task<Dictionary<string, object>> AskAsync(string message, CancellationToken cancellationToken = default)
        {
            var answer = await RunAsync(message, null, cancellationToken).ConfigureAwait(false);
            return answer?.Output;
        }

        /// <summary>Answers a tool's question that paused a run, by conversation and thread.</summary>
        public Task<InvokeResponse> ResumeAsync(
            Guid conversationId, Guid threadId, string answer, string idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            return ResumeAsync(
                new ResumeRequest(product: Product, conversationId: conversationId, threadId: threadId, message: answer),
                idempotencyKey, cancellationToken);
        }

        /// <summary>Answers a paused run with a structured payload, by conversation and thread.</summary>
        public Task<InvokeResponse> ResumeAsync(
            Guid conversationId, Guid threadId, Dictionary<string, object> payload, string idempotencyKey = null,
            CancellationToken cancellationToken = default)
        {
            return ResumeAsync(
                new ResumeRequest(product: Product, conversationId: conversationId, threadId: threadId, resumePayload: payload),
                idempotencyKey, cancellationToken);
        }

        /// <summary>
        /// Resumes with <paramref name="request"/>, adding this agent's <c>agent_id</c> as the
        /// TypeScript SDK does. An approval gate is not resumed here: approve its token instead.
        /// </summary>
        public Task<InvokeResponse> ResumeAsync(ResumeRequest request, string idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }
            if (request.AdditionalProperties == null)
            {
                request.AdditionalProperties = new Dictionary<string, object>();
            }
            if (!request.AdditionalProperties.ContainsKey(AgentIdField))
            {
                request.AdditionalProperties[AgentIdField] = Id.ToString();
            }
            return Api.ResumeV1AgentResumePostAsync(request, idempotencyKey: idempotencyKey, cancellationToken: cancellationToken);
        }

        /// <summary>Streams a turn; enumerate the result for frames and stop it with <see cref="HiroAgentStream.StopAsync"/>.</summary>
        public HiroAgentStream Stream(string message, string idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            return Stream(NewRequest(message), idempotencyKey, cancellationToken);
        }

        /// <summary>
        /// Streams <paramref name="request"/> as this agent. One attempt, never retried; a repeated
        /// <paramref name="idempotencyKey"/> streams back only the stored frames of the first run.
        /// </summary>
        public HiroAgentStream Stream(InvokeRequest request, string idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            var frames = Api.StreamAgentAsync(Bind(request), idempotencyKey, cancellationToken);
            return new HiroAgentStream(frames, StopStreamAsync);
        }

        /// <summary>Stops a streamed run by id (<c>POST /v1/agent/stream/{run_id}/stop</c>): 202 while it runs, 404 once it does not.</summary>
        public Task<StreamStopOut> StopStreamAsync(Guid runId, CancellationToken cancellationToken = default)
        {
            return Api.StopStreamV1AgentStreamRunIdStopPostAsync(runId, cancellationToken: cancellationToken);
        }

        InvokeRequest NewRequest(string message)
        {
            return new InvokeRequest(product: Product, agentId: Id, message: message);
        }

        InvokeRequest Bind(InvokeRequest request)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }
            if (!request.AgentId.HasValue)
            {
                request.AgentId = Id;
            }
            if (string.IsNullOrEmpty(request.Product))
            {
                request.Product = Product;
            }
            return request;
        }

        static Configuration ScopedConfiguration(IReadableConfiguration source, Guid agentId)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }
            var headers = new Dictionary<string, string>();
            if (source.DefaultHeaders != null)
            {
                foreach (var header in source.DefaultHeaders)
                {
                    headers[header.Key] = header.Value;
                }
            }
            headers[AgentSelectorHeader] = agentId.ToString();

            var apiKey = new Dictionary<string, string>();
            if (source.ApiKey != null)
            {
                foreach (var pair in source.ApiKey)
                {
                    apiKey[pair.Key] = pair.Value;
                }
            }
            var apiKeyPrefix = new Dictionary<string, string>();
            if (source.ApiKeyPrefix != null)
            {
                foreach (var pair in source.ApiKeyPrefix)
                {
                    apiKeyPrefix[pair.Key] = pair.Value;
                }
            }

            return new Configuration
            {
                BasePath = source.BasePath,
                AccessToken = source.AccessToken,
                DefaultHeaders = headers,
                ApiKey = apiKey,
                ApiKeyPrefix = apiKeyPrefix,
                Timeout = source.Timeout,
                Proxy = source.Proxy,
                UserAgent = source.UserAgent,
                Username = source.Username,
                Password = source.Password,
                DateTimeFormat = source.DateTimeFormat,
                ClientCertificates = source.ClientCertificates,
                UseDefaultCredentials = source.UseDefaultCredentials,
                RemoteCertificateValidationCallback = source.RemoteCertificateValidationCallback,
            };
        }
    }
}
