using System.Net;
using System.Security.Cryptography;
using System.Text;
using HiroAi.Api;
using HiroAi.Client;
using HiroAi.Model;
using HiroAi.Streaming;
using Newtonsoft.Json.Linq;

// The TypeScript-parity layer (PARITY.md items 6-12): retries and idempotency keys
// (http.ts), webhook verification with webhooks.test.ts's vectors, the error surface (errors.ts),
// environment configuration (client.ts, base-url.ts), raw access (raw.ts) and the agent facade
// (agent.ts, agent-stream.ts). Every request goes to a scripted fake handler; nothing is live.
static class ParityTests
{
    const string Agent = "22222222-2222-2222-2222-222222222222";
    const string Run = "33333333-3333-3333-3333-333333333333";
    static int checks;

    public static async Task<int> RunAsync()
    {
        checks = 0;
        Policy();
        await RetriesAsync();
        await ErrorsAsync();
        Webhooks();
        Settings();
        await RawAsync();
        await AgentAsync();
        await StreamTimeoutsAsync();
        return checks;
    }

    static void Policy()
    {
        Check(HiroRetryPolicy.HonoursIdempotency("/v1/agent/invoke"), "invoke is idempotent");
        Check(HiroRetryPolicy.HonoursIdempotency("/v1/agent/resume?x=1"), "resume is idempotent, query ignored");
        Check(HiroRetryPolicy.HonoursIdempotency("/v1/documents/extract"), "extract is idempotent");
        Check(HiroRetryPolicy.HonoursIdempotency("/v1/agents/" + Agent + "/workflow/execute"), "workflow execute is idempotent");
        Check(HiroRetryPolicy.HonoursIdempotency("/v1/agents/{agent_id}/workflow/execute"), "workflow execute template matches");
        Check(HiroRetryPolicy.HonoursIdempotency("/api/v1/agent/invoke"), "a base path prefix still matches");
        Check(!HiroRetryPolicy.HonoursIdempotency("/v1/agent/stream"), "the stream is never stamped");
        Check(!HiroRetryPolicy.HonoursIdempotency("/v1/agents"), "agent create is not idempotent");
        Check(!HiroRetryPolicy.HonoursIdempotency("/v1/agents/" + Agent + "/workflow/execute/extra"), "only the execute route");
        Check(HiroRetryPolicy.IsReplayable("GET", "/v1/agents", null) && HiroRetryPolicy.IsReplayable("HEAD", "/v1/x", null), "reads replay");
        Check(!HiroRetryPolicy.IsReplayable("POST", "/v1/agent/invoke", null), "an idempotent write needs its key");
        Check(HiroRetryPolicy.IsReplayable("POST", "/v1/agent/invoke", "k"), "an idempotent write with a key replays");
        Check(!HiroRetryPolicy.IsReplayable("POST", "/v1/agents", "k"), "a key does not license other writes");
        Check(HiroRetryPolicy.KeepsNothing("{\"store\":false}") && !HiroRetryPolicy.KeepsNothing("{\"store\":true}")
            && !HiroRetryPolicy.KeepsNothing("not json") && !HiroRetryPolicy.KeepsNothing(null), "store:false detection");
        Check(!HiroRetryPolicy.ShouldStampIdempotencyKey("POST", "/v1/agent/invoke", "{\"store\":false}", null), "store:false gets no key");
        Check(!HiroRetryPolicy.ShouldStampIdempotencyKey("POST", "/v1/agent/invoke", "{}", "caller"), "a caller key is kept");
        Check(HiroRetryPolicy.ShouldStampIdempotencyKey("POST", "/v1/agent/invoke", "{}", null), "an invoke is stamped");
        foreach (var status in new[] { 429, 500, 502, 503, 504 })
            Check(HiroRetryPolicy.IsRetryableStatus(status), $"{status} is transient");
        Check(!HiroRetryPolicy.IsRetryableStatus(400) && !HiroRetryPolicy.IsRetryableStatus(409) && !HiroRetryPolicy.IsRetryableStatus(501), "4xx/501 are not");

        var policy = HiroRetryPolicy.Default;
        Check(policy.MaxRetries == 3 && policy.BaseDelay == TimeSpan.FromMilliseconds(250) && policy.MaxDelay == TimeSpan.FromSeconds(20), "TS constants");
        Check(policy.GetDelay(0, null) == TimeSpan.FromMilliseconds(250) && policy.GetDelay(2, null) == TimeSpan.FromMilliseconds(1000), "exponential backoff");
        Check(policy.GetDelay(10, null) == TimeSpan.FromSeconds(20), "backoff capped");
        Check(policy.GetDelay(0, "2") == TimeSpan.FromSeconds(2) && policy.GetDelay(0, "1e9") == TimeSpan.FromSeconds(20), "Retry-After honoured and capped");
        Check(policy.GetDelay(1, "soon") == TimeSpan.FromMilliseconds(500), "an unreadable Retry-After falls back to backoff");
        Check(policy.CanRetry(2) && !policy.CanRetry(3), "retry budget");
    }

    static async Task RetriesAsync()
    {
        var (scripted, handler, http, configuration) = Pipeline();

        // A read is retried on 503 with backoff, then answered.
        scripted.Enqueue(503, "{}").Enqueue(503, "{}").Enqueue(200, "[]");
        using (var agents = new AgentsApi(http, configuration))
        {
            var list = await agents.ListAgentsV1AgentsGetAsync();
            Check(list.Count == 0 && scripted.Requests.Count == 3, "GET retried on 503");
        }
        Check(handler.Delays.SequenceEqual(new[] { TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(500) }), "backoff 250 ms, 500 ms");

        // A 429's Retry-After is honoured.
        scripted.Reset().Enqueue(429, "{\"error\":{\"code\":\"rate_limit_exceeded\",\"message\":\"Slow down\"}}", ("Retry-After", "2")).Enqueue(200, "[]");
        handler.Delays.Clear();
        using (var agents = new AgentsApi(http, configuration))
            await agents.ListAgentsV1AgentsGetAsync();
        Check(scripted.Requests.Count == 2 && handler.Delays.Single() == TimeSpan.FromSeconds(2), "Retry-After honoured");

        // The budget runs out: 1 + 3 attempts, then the last answer's error.
        scripted.Reset().Enqueue(503, "{}").Enqueue(503, "{}").Enqueue(503, "{}")
            .Enqueue(503, "{\"error\":{\"code\":\"unavailable\",\"message\":\"Down\"}}");
        using (var agents = new AgentsApi(http, configuration))
        {
            var error = await Throws<ApiException>(() => agents.ListAgentsV1AgentsGetAsync());
            Check(error.ErrorCode == 503 && error.HiroCode == "unavailable" && scripted.Requests.Count == 4, "retry budget is 3");
        }

        // A connection failure on a read is retried.
        scripted.Reset().EnqueueFailure().Enqueue(200, "[]");
        using (var agents = new AgentsApi(http, configuration))
            await agents.ListAgentsV1AgentsGetAsync();
        Check(scripted.Requests.Count == 2, "connection reset retried");

        // An invoke gets one generated key, and every attempt carries the same one.
        scripted.Reset().Enqueue(503, "{}").Enqueue(200, InvokeAnswer);
        using (var api = new AgentApi(http, configuration))
            await api.InvokeV1AgentInvokePostAsync(new InvokeRequest(product: "hiro-console", message: "hi"));
        var keys = scripted.Requests.Select(r => r.Header("Idempotency-Key")).ToArray();
        Check(keys.Length == 2 && !string.IsNullOrEmpty(keys[0]) && keys[0] == keys[1], $"same generated key on retry: {string.Join(",", keys)}");

        // A caller's key is sent as is and retried under.
        scripted.Reset().Enqueue(502, "{}").Enqueue(200, InvokeAnswer);
        using (var api = new AgentApi(http, configuration))
            await api.InvokeV1AgentInvokePostAsync(new InvokeRequest(product: "hiro-console", message: "hi"), idempotencyKey: "caller-key");
        Check(scripted.Requests.All(r => r.Header("Idempotency-Key") == "caller-key") && scripted.Requests.Count == 2, "caller key kept");

        // store:false: no automatic key, so not replayed.
        scripted.Reset().Enqueue(503, "{}");
        using (var api = new AgentApi(http, configuration))
            await Throws<ApiException>(() => api.InvokeV1AgentInvokePostAsync(new InvokeRequest(product: "hiro-console", message: "hi", store: false)));
        Check(scripted.Requests.Count == 1 && scripted.Requests[0].Header("Idempotency-Key") == null, "store:false not stamped or retried");

        // A workflow execute is stamped and retried too.
        scripted.Reset().Enqueue(504, "{}").Enqueue(400, "{\"error\":{\"code\":\"bad_request\",\"message\":\"No\"}}");
        using (var workflow = new WorkflowApi(http, configuration))
            await Throws<ApiException>(() => workflow.ExecuteAgentWorkflowV1AgentsAgentIdWorkflowExecutePostAsync(Guid.Parse(Agent), new WorkflowExecuteRequest()));
        Check(scripted.Requests.Count == 2 && scripted.Requests[0].Header("Idempotency-Key") == scripted.Requests[1].Header("Idempotency-Key")
            && scripted.Requests[0].Header("Idempotency-Key") != null, "workflow execute stamped and retried");

        // A multipart extract resends the same bytes.
        scripted.Reset().Enqueue(503, "{}").Enqueue(400, "{\"error\":{\"code\":\"bad_request\",\"message\":\"No\"}}");
        using (var documents = new DocumentsApi(http, configuration))
        {
            var file = new FileParameter("a.txt", "text/plain", new MemoryStream(Encoding.UTF8.GetBytes("extract me")));
            await Throws<ApiException>(() => documents.ExtractDocumentV1DocumentsExtractPostAsync("default", file));
        }
        Check(scripted.Requests.Count == 2 && scripted.Requests[0].Body!.Contains("extract me")
            && scripted.Requests[0].Body == scripted.Requests[1].Body
            && scripted.Requests[0].Header("Idempotency-Key") == scripted.Requests[1].Header("Idempotency-Key"), "extract resent identically");

        // Any other write is sent once, whatever it answers.
        scripted.Reset().Enqueue(503, "{\"error\":{\"code\":\"unavailable\",\"message\":\"Down\"}}");
        var raw = new HiroRaw(http, configuration);
        var refused = await Throws<ApiException>(() => raw.PostAsync("/v1/agents", new JObject { ["name"] = "x" }));
        Check(refused.ErrorCode == 503 && scripted.Requests.Count == 1 && scripted.Requests[0].Header("Idempotency-Key") == null, "non-idempotent POST not retried");

        // A stream is one attempt, and its refusal carries the Hiro code and request id.
        scripted.Reset().Enqueue(503, "{\"error\":{\"code\":\"unavailable\",\"message\":\"Down\"}}", ("x-request-id", "req_stream"));
        using (var fleet = new FleetApi(http, configuration))
        {
            var error = await Throws<ApiException>(async () => { await foreach (var _ in fleet.StreamFleetPresenceAsync()) { } });
            Check(error.HiroCode == "unavailable" && error.RequestId == "req_stream" && scripted.Requests.Count == 1, "stream not retried");
        }

        // A cancelled backoff ends the call.
        scripted.Reset().Enqueue(503, "{}").Enqueue(200, "[]");
        using var cancel = new CancellationTokenSource();
        handler.OnSleep = () => cancel.Cancel();
        using (var agents = new AgentsApi(http, configuration))
            await Throws<OperationCanceledException>(() => agents.ListAgentsV1AgentsGetAsync(cancellationToken: cancel.Token));
        handler.OnSleep = null;
        Check(scripted.Requests.Count == 1, "cancellation during backoff");
    }

    static async Task ErrorsAsync()
    {
        var (scripted, _, http, configuration) = Pipeline();
        scripted.Enqueue(404, "{\"error\":{\"code\":\"not_found\",\"message\":\"No such agent.\",\"details\":{\"agent_id\":\"x\"}}}",
            ("x-request-id", "req_abc"));
        using var agents = new AgentsApi(http, configuration);
        var notFound = await Throws<ApiException>(() => agents.GetAgentV1AgentsAgentIdGetAsync(Guid.Parse(Agent)));
        Check(notFound.Kind == HiroErrorKind.NotFound && notFound.RequestId == "req_abc"
            && (string?)notFound.Details!["agent_id"] == "x", "404 kind, request id, details");
        Check(notFound.Summary == "NotFoundError [404 not_found request req_abc]: No such agent.", "summary: " + notFound.Summary);
        Check(notFound.ToString().StartsWith(notFound.Summary + Environment.NewLine, StringComparison.Ordinal)
            && notFound.ToString().Contains(nameof(ApiException)), "ToString leads with the summary, keeps the trace");
        Check(notFound.RawBody!.Contains("No such agent."), "raw body kept");

        // The pipeline retries a 429 read, so answer every attempt (1 + 3) with the same refusal.
        scripted.Reset();
        for (var i = 0; i < 4; i++)
            scripted.Enqueue(429, "{\"error\":{\"code\":\"rate_limit_exceeded\",\"message\":\"Slow down\"}}", ("Retry-After", "7"));
        var limited = await Throws<ApiException>(() => agents.ListAgentsV1AgentsGetAsync());
        Check(limited.Kind == HiroErrorKind.RateLimit && limited.RetryAfterSeconds == 7, "Retry-After header");

        var detail = new ApiException(429, "x", "{\"error\":{\"code\":\"concurrency_limit_exceeded\",\"message\":\"Busy\",\"details\":{\"retry_after_seconds\":3}}}");
        Check(detail.RetryAfterSeconds == 3 && detail.RequestId == null
            && detail.Summary == "RateLimitError [429 concurrency_limit_exceeded]: Busy", "retry_after_seconds detail, no request id");

        Check(new ApiException(401, "x").Kind == HiroErrorKind.Auth && new ApiException(403, "x").Kind == HiroErrorKind.Auth
            && new ApiException(402, "x").Kind == HiroErrorKind.PaymentRequired && new ApiException(422, "x").Kind == HiroErrorKind.Validation
            && new ApiException(409, "x").Kind == HiroErrorKind.Api && new ApiException(0, "down").Kind == HiroErrorKind.Transport, "kinds by status");
        Check(new ApiException(500, "x", "<html>bad gateway</html>").Summary == "HiroError [500 http_error]: Request failed with status 500", "non-Hiro body");
        Check(new ApiException(0, "Connection refused").Summary == "HiroError [0 transport_error]: Connection refused", "transport summary");
        Check(HiroErrors.KindOf(new TaskCanceledException("t", new TimeoutException())) == HiroErrorKind.Timeout
            && HiroErrors.KindOf(new TimeoutException()) == HiroErrorKind.Timeout
            && HiroErrors.KindOf(new OperationCanceledException()) == HiroErrorKind.Cancelled
            && HiroErrors.KindOf(new HttpRequestException()) == HiroErrorKind.Transport
            && HiroErrors.KindOf(notFound) == HiroErrorKind.NotFound
            && HiroErrors.KindOf(new InvalidOperationException()) == HiroErrorKind.Other, "KindOf");
    }

    // webhooks.test.ts: the same secret, payload and cases, signed by an independent HMAC.
    const string Secret = "whsec_test";
    const string Payload = "{\"id\":\"evt_1\",\"event_type\":\"agent.run.completed\"}";

    static string Sign(string timestamp, string payload, string secret = Secret)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return "sha256=" + Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(timestamp + "." + payload))).ToLowerInvariant();
    }

    static void Webhooks()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();

        var ok = HiroWebhooks.ConstructEvent(Payload, Sign(now, Payload), now, Secret);
        Check(ok.Id == "evt_1" && ok.EventType == "agent.run.completed" && ok.Raw["id"]!.ToString() == "evt_1", "valid delivery");

        // A pinned vector, computed with Python's hmac, so the two SDKs cannot drift together.
        const string pinned = "sha256=6978675612e495683d9d850c29547c57276fc9af1512bd7b2f91c515d41c032a";
        Check(HiroWebhooks.ComputeSignature("1763000000", Payload, Secret) == pinned, "pinned signature");
        var at = DateTimeOffset.FromUnixTimeSeconds(1763000010);
        Check(HiroWebhooks.ConstructEvent(Payload, pinned, "1763000000", Secret, 300, at).Id == "evt_1", "pinned delivery verifies");

        Rejects(() => HiroWebhooks.ConstructEvent(Payload, Sign(now, Payload, "wrong"), now, Secret), "does not match", "forged signature");
        var stale = (DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 3600).ToString();
        Rejects(() => HiroWebhooks.ConstructEvent(Payload, Sign(stale, Payload), stale, Secret), "timestamp", "replayed delivery");
        Rejects(() => HiroWebhooks.ConstructEvent(Payload, pinned, "1763000000", Secret, 300, at.AddSeconds(301)), "tolerance", "just outside the window");
        Rejects(() => HiroWebhooks.ConstructEvent(Payload.Replace("evt_1", "evt_2"), Sign(now, Payload), now, Secret), "does not match", "mutated payload");
        Rejects(() => HiroWebhooks.ConstructEvent(Payload, Sign("x", Payload), "x", Secret), "not a number", "non-numeric timestamp");
        Rejects(() => HiroWebhooks.ConstructEvent(Payload, "sha256=short", now, Secret), "does not match", "short signature");

        var multibyte = "{\"id\":\"evt_2\",\"blob\":\"" + new string('é', 5000) + "\"}";
        Check(HiroWebhooks.ConstructEvent(multibyte, Sign(now, multibyte), now, Secret).Id == "evt_2", "multi-byte payload");
        Check(HiroWebhooks.ComputeSignature("1763000000", multibyte, Secret)
            == "sha256=69a1e5314b19d5f019cb23c6bdeb1996c84155ab37bf3e33ebb8669ebdebfdfb", "pinned multi-byte signature");

        var forged = Sign(now, Payload, "");
        foreach (var blank in new[] { "", "   " })
            Rejects(() => HiroWebhooks.ConstructEvent(Payload, forged, now, blank), "secret", "blank secret");
        Rejects(() => HiroWebhooks.ConstructEvent(Payload, "", now, Secret), "signature", "missing signature");
        Rejects(() => HiroWebhooks.ConstructEvent(Payload, Sign(now, Payload), "", Secret), "timestamp", "missing timestamp");
        Rejects(() => HiroWebhooks.ConstructEvent(Payload, "sha256=café", now, Secret), "does not match", "non-ASCII signature");
        Check(HiroWebhooks.SignatureHeader == "x-hiro-signature" && HiroWebhooks.TimestampHeader == "x-hiro-timestamp", "header names");
    }

    static void Settings()
    {
        var env = new Dictionary<string, string>
        {
            ["HIRO_API_KEY"] = "hiro_sk_secret_value",
            ["HIRO_API_BASE"] = " https://api.example.test/ ",
        };
        var settings = HiroSettings.FromEnvironment(readVariable: name => env.TryGetValue(name, out var value) ? value : null);
        Check(settings.BaseUrl == "https://api.example.test" && settings.ApiKey == "hiro_sk_secret_value"
            && settings.Product == "hiro-console", "read from the environment, default product");
        Check(!settings.ToString().Contains("hiro_sk_secret_value") && settings.ToString().Contains("[redacted]"), "key redacted");

        var configuration = settings.ToConfiguration();
        Check(configuration.BasePath == "https://api.example.test" && configuration.AccessToken == "hiro_sk_secret_value"
            && configuration.UserAgent == "xiakra-sdk-csharp/0.1.0" && configuration.DefaultHeaders["X-Hiro-Lang"] == "csharp"
            && configuration.DefaultHeaders["X-Hiro-Package-Version"] == "0.1.0", "configuration");
        Check(!(configuration.ToString() ?? "").Contains("hiro_sk_secret_value"), "configuration ToString has no key");

        env["HIRO_PRODUCT"] = "dojo";
        var overridden = HiroSettings.FromEnvironment(baseUrl: "https://other.test", readVariable: name => env.TryGetValue(name, out var value) ? value : null);
        Check(overridden.BaseUrl == "https://other.test" && overridden.Product == "dojo", "explicit values win, product from env");

        env.Remove("HIRO_API_BASE");
        var missing = Throws(() => HiroSettings.FromEnvironment(readVariable: name => env.TryGetValue(name, out var value) ? value : null));
        Check(missing is MissingBaseUrlException && missing.Message.Contains("HIRO_API_BASE"), "no default host");
        Check(Throws(() => new HiroSettings("key", "   ")) is MissingBaseUrlException, "blank host refused");
        Check(Throws(() => new HiroSettings(" ", "https://api.example.test")) is ArgumentException, "blank key refused");
    }

    static async Task RawAsync()
    {
        var (scripted, _, http, configuration) = Pipeline();
        var raw = new HiroRaw(http, configuration);

        scripted.Enqueue(200, "{\"ok\":true}");
        var answer = await raw.GetAsync("/v1/unlisted/route?limit=5&q=a%20b");
        var sent = scripted.Requests.Single();
        Check((bool?)answer["ok"] == true && sent.Method == "GET" && sent.PathAndQuery == "/v1/unlisted/route?limit=5&q=a%20b"
            && sent.Header("Authorization") == "Bearer test-token", $"raw GET: {sent.PathAndQuery}");

        scripted.Reset().Enqueue(200, "{\"id\":\"1\"}");
        await raw.PatchAsync("/v1/things/1", new { name = "renamed" });
        Check(scripted.Requests.Single().Method == "PATCH" && JObject.Parse(scripted.Requests.Single().Body!)["name"]!.ToString() == "renamed", "raw PATCH body");

        scripted.Reset().Enqueue(204, "");
        var deleted = await raw.DeleteAsync("/v1/things/1");
        Check(deleted == null && scripted.Requests.Single().Method == "DELETE", "raw DELETE, no content");

        scripted.Reset().Enqueue(404, "{\"error\":{\"code\":\"not_found\",\"message\":\"Gone\"}}", ("x-request-id", "req_raw"));
        var error = await Throws<ApiException>(() => raw.GetAsync("/v1/things/2"));
        Check(error.HiroCode == "not_found" && error.RequestId == "req_raw" && error.Kind == HiroErrorKind.NotFound, "raw error mapping");

        scripted.Reset().Enqueue(503, "{}").Enqueue(200, "[]");
        await raw.GetAsync<List<object>>("/v1/things");
        Check(scripted.Requests.Count == 2, "raw reads use the same retries");
    }

    const string InvokeAnswer = "{\"status\":\"completed\",\"module\":\"chat\",\"message\":\"Done.\",\"output\":{\"answer\":42}}";

    static async Task AgentAsync()
    {
        var (scripted, _, http, configuration) = Pipeline();
        using var api = new AgentApi(http, configuration);
        var agent = new HiroAgent(Guid.Parse(Agent), api);

        scripted.Enqueue(200, InvokeAnswer);
        var output = await agent.AskAsync("hi");
        var invoke = scripted.Requests.Single();
        var body = JObject.Parse(invoke.Body!);
        Check(output!["answer"]!.ToString() == "42" && invoke.PathAndQuery == "/v1/agent/invoke", "ask returns the output");
        Check((string?)body["agent_id"] == Agent && (string?)body["product"] == "hiro-console" && (string?)body["message"] == "hi", "run body names the agent");
        Check(invoke.Header("X-Hiro-Agent-Id") == Agent && invoke.Header("Authorization") == "Bearer test-token", "agent selector header");
        Check(configuration.DefaultHeaders.ContainsKey("X-Hiro-Agent-Id") == false, "the caller's configuration is untouched");

        scripted.Reset().Enqueue(200, InvokeAnswer);
        await agent.ResumeAsync(Guid.Parse(Run), Guid.Parse(Run), "yes");
        var resume = JObject.Parse(scripted.Requests.Single().Body!);
        Check(scripted.Requests.Single().PathAndQuery == "/v1/agent/resume" && (string?)resume["agent_id"] == Agent
            && (string?)resume["message"] == "yes" && (string?)resume["conversation_id"] == Run, "resume body");

        scripted.Reset().Enqueue(200,
            "event: status\ndata: {\"run_id\":\"" + Run + "\",\"status\":\"running\"}\n\n"
            + "event: token\ndata: {\"text\":\"Hel\"}\n\n"
            + "event: result\ndata: {\"status\":\"stopped\",\"message\":\"Hel\"}\n\n"
            + "event: done\ndata: {}\n\n", contentType: "text/event-stream");
        var stream = agent.Stream("hi", idempotencyKey: "stream-key");
        await Throws<HiroStreamNotStartedException>(() => stream.StopAsync());
        var names = new List<string>();
        await foreach (var (name, _) in stream) names.Add(name);
        var streamed = scripted.Requests.Single();
        Check(names.SequenceEqual(new[] { "status", "token", "result", "done" }) && stream.RunId == Guid.Parse(Run)
            && (string?)stream.Result!["status"] == "stopped", "stream frames, run id and result");
        Check(streamed.PathAndQuery == "/v1/agent/stream" && streamed.Header("Idempotency-Key") == "stream-key"
            && (string?)JObject.Parse(streamed.Body!)["agent_id"] == Agent, "stream request");

        scripted.Reset().Enqueue(202, "{\"run_id\":\"" + Run + "\",\"stopping\":true}");
        var stopped = await stream.StopAsync();
        Check(stopped.Stopping && scripted.Requests.Single().Method == "POST"
            && scripted.Requests.Single().PathAndQuery == "/v1/agent/stream/" + Run + "/stop", "stop by run id");
    }

    static async Task StreamTimeoutsAsync()
    {
        const string first = "event: presence\ndata: {\"n\":1}\n\n";

        // A stream that goes silent fails with TimeoutException after the idle gap.
        var silent = new Silent(first);
        var client = new ApiClient(new HttpClient(silent), "https://sdk.invalid") { StreamIdleTimeout = TimeSpan.FromMilliseconds(200) };
        var configuration = new Configuration { BasePath = "https://sdk.invalid", AccessToken = "test-token" };
        var frames = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        using (var fleet = new FleetApi(client, client, configuration))
            await Throws<TimeoutException>(async () => { await foreach (var _ in fleet.StreamFleetPresenceAsync()) frames++; });
        Check(frames == 1 && clock.Elapsed < TimeSpan.FromSeconds(5) && silent.Closed, $"idle timeout after the first frame ({clock.ElapsedMilliseconds} ms)");

        // Time spent handling a frame is not idle time.
        var slow = new ApiClient(new HttpClient(new Scripted().Enqueue(200,
            first + "event: presence\ndata: {\"n\":2}\n\n", "text/event-stream")), "https://sdk.invalid")
        { StreamIdleTimeout = TimeSpan.FromMilliseconds(200) };
        frames = 0;
        using (var fleet = new FleetApi(slow, slow, configuration))
            await foreach (var _ in fleet.StreamFleetPresenceAsync()) { frames++; await Task.Delay(400); }
        Check(frames == 2, "a slow consumer is not timed out");

        // Cancelling while the stream waits for its next line ends it at once.
        silent = new Silent(first);
        client = new ApiClient(new HttpClient(silent), "https://sdk.invalid");
        using var cancel = new CancellationTokenSource();
        clock.Restart();
        using (var fleet = new FleetApi(client, client, configuration))
            await Throws<OperationCanceledException>(async () =>
            {
                await foreach (var _ in fleet.StreamFleetPresenceAsync(cancel.Token)) cancel.CancelAfter(100);
            });
        Check(clock.Elapsed < TimeSpan.FromSeconds(5) && silent.Closed, $"cancelled mid-wait ({clock.ElapsedMilliseconds} ms)");
    }

    /// <summary>Answers with one SSE frame, then sends nothing until the response is closed.</summary>
    sealed class Silent : HttpMessageHandler
    {
        readonly string first;
        Hanging? body;
        public Silent(string first) => this.first = first;
        public bool Closed => body?.Closed == true;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            body = new Hanging(Encoding.UTF8.GetBytes(first));
            var content = new StreamContent(body);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/event-stream");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    sealed class Hanging : System.IO.Stream
    {
        readonly byte[] head;
        int offset;
        readonly TaskCompletionSource<int> closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Hanging(byte[] head) => this.head = head;
        public bool Closed => closed.Task.IsCompleted;

        public override async Task<int> ReadAsync(byte[] buffer, int start, int count, CancellationToken cancellationToken)
        {
            if (offset < head.Length)
            {
                var n = Math.Min(count, head.Length - offset);
                Array.Copy(head, offset, buffer, start, n);
                offset += n;
                return n;
            }
            await closed.Task;
            throw new System.IO.IOException("closed");
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var array = new byte[buffer.Length];
            return new ValueTask<int>(ReadAsync(array, 0, array.Length, cancellationToken).ContinueWith(task =>
            {
                array.AsSpan(0, task.Result).CopyTo(buffer.Span);
                return task.Result;
            }, TaskContinuationOptions.OnlyOnRanToCompletion));
        }

        public override int Read(byte[] buffer, int start, int count) => ReadAsync(buffer, start, count).GetAwaiter().GetResult();
        protected override void Dispose(bool disposing) { closed.TrySetResult(0); base.Dispose(disposing); }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long o, System.IO.SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int o, int count) => throw new NotSupportedException();
    }

    // ---- plumbing ----

    sealed record Sent(string Method, string PathAndQuery, Dictionary<string, string> Headers, string? Body)
    {
        public string? Header(string name) => Headers.TryGetValue(name, out var value) ? value : null;
    }

    sealed class Scripted : HttpMessageHandler
    {
        readonly Queue<Func<HttpResponseMessage>> responses = new();
        public readonly List<Sent> Requests = new();

        public Scripted Reset()
        {
            responses.Clear();
            Requests.Clear();
            return this;
        }

        public Scripted Enqueue(int status, string body, params (string Name, string Value)[] headers)
            => Enqueue(status, body, "application/json", headers);

        public Scripted Enqueue(int status, string body, string contentType, params (string Name, string Value)[] headers)
        {
            responses.Enqueue(() =>
            {
                var response = new HttpResponseMessage((HttpStatusCode)status)
                {
                    Content = new StringContent(body, Encoding.UTF8, contentType)
                };
                foreach (var (name, value) in headers) response.Headers.TryAddWithoutValidation(name, value);
                return response;
            });
            return this;
        }

        public Scripted EnqueueFailure()
        {
            responses.Enqueue(() => throw new HttpRequestException("Connection reset by peer"));
            return this;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var headers = request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
            var body = request.Content == null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new Sent(request.Method.Method, request.RequestUri!.PathAndQuery, headers, body));
            if (responses.Count == 0) throw new Exception("Scripted handler ran out of responses for " + request.RequestUri);
            return responses.Dequeue()();
        }
    }

    sealed class Probe
    {
        public readonly List<TimeSpan> Delays = new();
        public Action? OnSleep;
    }

    static (Scripted Scripted, Probe Handler, HttpClient Http, Configuration Configuration) Pipeline()
    {
        var scripted = new Scripted();
        var probe = new Probe();
        var retry = new HiroRetryHandler(scripted)
        {
            Sleep = (delay, token) =>
            {
                probe.Delays.Add(delay);
                probe.OnSleep?.Invoke();
                token.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            }
        };
        var http = new HttpClient(retry);
        var configuration = new Configuration { BasePath = "https://sdk.invalid", AccessToken = "test-token" };
        return (scripted, probe, http, configuration);
    }

    static async Task<T> Throws<T>(Func<Task> call) where T : Exception
    {
        try { await call(); }
        catch (T expected) { return expected; }
        catch (Exception other) { throw new Exception($"Parity test failed: expected {typeof(T).Name}, got {other.GetType().Name}: {other.Message}"); }
        throw new Exception($"Parity test failed: expected {typeof(T).Name}, nothing was thrown");
    }

    static Exception Throws(Action call)
    {
        try { call(); }
        catch (Exception error) { return error; }
        throw new Exception("Parity test failed: expected an exception, nothing was thrown");
    }

    static void Rejects(Action call, string messagePart, string name)
    {
        var error = Throws(call);
        Check(error is SignatureVerificationException && error.Message.Contains(messagePart, StringComparison.OrdinalIgnoreCase),
            $"webhook {name}: {error.GetType().Name}: {error.Message}");
    }

    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("Parity test failed: " + message);
        checks++;
    }
}
