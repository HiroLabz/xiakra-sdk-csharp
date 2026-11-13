using System.Net;
using HiroAi.Api;
using HiroAi.Client;
using HiroAi.Model;
using HiroAi.Streaming;

// Typed signals, the chat chunk's x_hiro and ApiException.HiroCode (Dojo S8, ClickUp 14ze67xbmpb
// and 14ze67xe1z8). Fixtures follow hiro-ai-api's schemas/agent_event_frames.py and the data the
// server writes (services/*_signals.py); each asserts the field the game branches on.
static class SignalTests
{
    const string Agent = "22222222-2222-2222-2222-222222222222";
    const string Run = "33333333-3333-3333-3333-333333333333";

    // One fixture per AgentEventType: (wire type, data JSON, check of the typed data).
    static readonly (string Type, string Data, Func<HiroSignal, bool> Check)[] Fixtures =
    {
        ("run.started", """{"origin":"chat","source":"openai_stream","title":"Hi"}""",
            s => s.DataAs<RunStartedData>()?.Source == "openai_stream"),
        ("run.ended", """{"outcome":"completed","citation_count":1,"citations":[{"document_id":"44444444-4444-4444-4444-444444444444","filename":"policy.pdf","page":3,"scope":"agent"}]}""",
            s => s.DataAs<RunEndedData>() is { Outcome: "completed", CitationCount: 1 } d
                && d.Citations.Single().Filename == "policy.pdf" && d.Citations[0].Page == 3),
        ("activity", """{"phase":"started","kind":"knowledge_search","title":"Searching","tool":"search_documents","call_id":"c1","step":1}""",
            s => s.DataAs<ActivityData>() is { Phase: "started", Kind: "knowledge_search", Step: 1 }),
        ("plan.updated", """{"total":2,"step":1,"steps":[{"title":"Read","status":"done"},{"title":"Write","status":"pending"}]}""",
            s => s.DataAs<PlanUpdatedData>() is { Total: 2 } d && d.Steps[1].Status == "pending"),
        ("needs_input", """{"question":"Which file?","options":["a","b"],"call_id":"c2"}""",
            s => s.DataAs<NeedsInputData>() is { Question: "Which file?" } d && d.Options.Count == 2),
        ("approval.needed", """{"approval_id":"55555555-5555-5555-5555-555555555555","tool":"send_email"}""",
            s => s.DataAs<ApprovalData>() is { Tool: "send_email" } d && d.ApprovalId == Guid.Parse("55555555-5555-5555-5555-555555555555")),
        ("approval.resolved", """{"approval_id":"55555555-5555-5555-5555-555555555555","outcome":"approved"}""",
            s => s.DataAs<ApprovalData>()?.Outcome == "approved"),
        ("approval.expired", """{"approval_id":"55555555-5555-5555-5555-555555555555","outcome":"expired"}""",
            s => s.DataAs<ApprovalData>()?.Outcome == "expired"),
        ("blocked", """{"kind":"budget","reason":"budget","code":"budget_exceeded"}""",
            s => s.DataAs<BlockedData>() is { Kind: "budget", Reason: "budget" }
                && s.GetDataString("code") == HiroErrorCodes.BudgetExceeded),
        ("integration.status", """{"connector":"gmail","connection_id":"conn_1","state":"expired"}""",
            s => s.DataAs<IntegrationStatusData>()?.State == "expired"),
        ("security", """{"kind":"prompt_injection","severity":"high"}""",
            s => s.DataAs<SecurityData>()?.Severity == "high"),
        ("agent.lifecycle", """{"lifecycle":"published","status":"active","version":4}""",
            s => s.DataAs<AgentLifecycleData>()?.VarVersion == 4),
        ("incident.control", """{"control":"pause_all_agents","engaged":true,"covers":"workspace"}""",
            s => s.DataAs<IncidentControlData>() is { Control: "pause_all_agents", Engaged: true }),
        ("agent.status", """{"state":"working","queue_length":2}""",
            s => s.DataAs<AgentStatusData>() is { State: "working", QueueLength: 2 }),
        ("agent.health", """{"health":"degraded","previous":"healthy","runs":10,"errors":3,"error_rate":0.3}""",
            s => s.DataAs<AgentHealthData>() is { Health: "degraded", Errors: 3 }),
        ("agent.config", """{"parts":["prompt","tools"]}""",
            s => s.DataAs<AgentConfigData>()?.Parts.Count == 2),
        ("budget.warning", """{"level":"hard","limit":"0.01"}""",
            s => s.DataAs<BudgetWarningData>() is { Level: "hard", Limit: "0.01" }),
        ("eval.finished", """{"status":"completed","evaluated":5,"passed":4,"failed":1,"score":0.8,"pass":true}""",
            s => s.DataAs<EvalFinishedData>() is { Passed: 4, Pass: true }),
    };

    public static async Task<int> RunAsync(Recorder recorder, HttpClient http, Configuration configuration)
    {
        var checks = 0;

        // Every enum value has a fixture, so a new server type fails here until it is mapped.
        var covered = Fixtures.Select(f => f.Type).ToHashSet();
        foreach (AgentEventType type in Enum.GetValues(typeof(AgentEventType)))
        {
            var wire = Newtonsoft.Json.Linq.JToken.FromObject(type).ToString();
            Check(covered.Contains(wire), $"Fixture for {wire}");
        }
        checks++;

        // Each stored signal (as the agent and company streams send it) reads back typed.
        var seq = 0;
        foreach (var (type, data, check) in Fixtures)
        {
            seq++;
            var signal = HiroSignal.Parse(StoredSignal(seq, type, data));
            Check(signal != null && signal.Type == type && signal.KnownType.HasValue, $"{type}: parsed");
            Check(Newtonsoft.Json.Linq.JToken.FromObject(signal!.KnownType!.Value).ToString() == type, $"{type}: KnownType");
            Check(signal.Data != null, $"{type}: typed data");
            Check(check(signal), $"{type}: data fields");
            Check(signal.Seq == seq && signal.Livemode == true && signal.AgentId == Guid.Parse(Agent)
                && signal.RunId == Guid.Parse(Run) && signal.OccurredAt == new DateTimeOffset(2026, 11, 12, 8, 0, 0, TimeSpan.Zero),
                $"{type}: envelope");
            checks++;
        }

        // An unknown type, or data that no longer fits its model, keeps the raw signal and never throws.
        var unknown = HiroSignal.Parse(StoredSignal(99, "agent.mood", """{"mood":"happy"}"""));
        Check(unknown != null && unknown.KnownType == null && unknown.Data == null
            && unknown.GetDataString("mood") == "happy", "Unknown signal type kept raw");
        var misfit = HiroSignal.Parse(StoredSignal(100, "agent.status", """{"queue_length":"many"}"""));
        Check(misfit != null && misfit.Is(AgentEventType.AgentStatus) && misfit.Data == null
            && misfit.RawData["queue_length"]!.ToString() == "many", "Ill-fitting data kept raw");
        Check(HiroSignal.Parse("not json") == null && HiroSignal.Parse("""{"no":"type"}""") == null, "Not a signal");
        checks += 3;

        // The list route's AgentEventOut converts to the same signal.
        var listed = HiroSignal.FromEvent(new AgentEventOut(
            seq: 5, id: Guid.NewGuid(), occurredAt: new DateTime(2026, 11, 12, 8, 0, 0, DateTimeKind.Utc),
            type: AgentEventType.BudgetWarning, livemode: true, agentId: Guid.Parse(Agent),
            data: new Dictionary<string, object> { ["level"] = "soft", ["limit"] = "5.00" }));
        Check(listed!.DataAs<BudgetWarningData>()?.Level == "soft" && listed.Seq == 5 && listed.Type == "budget.warning",
            "AgentEventOut to signal");
        checks++;

        // The typed streams: GET, the right path, Last-Event-ID, agent_event frames typed, done ends it.
        recorder.RecordOnly = false;
        recorder.Status = HttpStatusCode.OK;
        recorder.ResponseBody =
            ": keep-alive\n\n"
            + "event: agent_event\nid: 1\ndata: " + StoredSignal(1, "blocked", """{"kind":"budget","reason":"budget","code":"budget_exceeded"}""") + "\n\n"
            + "event: agent_event\nid: 2\ndata: " + StoredSignal(2, "budget.warning", """{"level":"hard","limit":"0.01"}""") + "\n\n"
            + "event: agent_event\nid: 3\ndata: {broken\n\n"
            + "event: done\ndata: {\"reason\":\"timeout\"}\n\n"
            + "event: agent_event\nid: 4\ndata: " + StoredSignal(4, "agent.status", """{"state":"idle"}""") + "\n\n";
        using var events = new AgentEventsApi(http, configuration);
        var agentSignals = new List<HiroSignal>();
        await foreach (var signal in events.StreamAgentSignalsAsync(Guid.Parse(Agent), lastEventId: "0"))
            agentSignals.Add(signal);
        Check(recorder.Last!.Method == "GET" && recorder.Last.Path == "/v1/agents/*/events/stream"
            && recorder.Last.Authorization == "Bearer test-token" && recorder.Last.LastEventId == "0", "Agent signal stream request");
        Check(agentSignals.Count == 2 && agentSignals[0].Is(AgentEventType.Blocked)
            && agentSignals[1].DataAs<BudgetWarningData>()?.Level == "hard", "Agent signal stream: typed, broken frame skipped, done ends it");
        var companySignals = new List<HiroSignal>();
        await foreach (var signal in events.StreamSignalsAsync())
            companySignals.Add(signal);
        Check(recorder.Last!.Path == "/v1/events/stream" && recorder.Last.LastEventId == null && companySignals.Count == 2,
            "Company signal stream");
        // A token given through WithCancellation stops the stream mid-way, not only before the first frame.
        using (var cts = new CancellationTokenSource())
        {
            var beforeCancel = 0;
            try
            {
                await foreach (var _ in events.StreamSignalsAsync().WithCancellation(cts.Token))
                {
                    beforeCancel++;
                    cts.Cancel();
                }
                throw new Exception("Expected cancellation");
            }
            catch (OperationCanceledException) { }
            Check(beforeCancel == 1, "WithCancellation stops the signal stream");
        }
        // An approval pause without a question is unreadable as Interrupt, not a crash.
        Check(new ChatCompletionChunkHiro { Interrupt = Newtonsoft.Json.Linq.JObject.Parse("""{"kind":"approval","tool":"send_email"}""") }
            .ToInterrupt() == null, "ToInterrupt with a missing required field");
        checks += 2;
        checks += 2;

        // The chat stream: role chunk, a signal chunk, text, a pause, the finish chunk, [DONE].
        var chatEvent = """{"id":"66666666-6666-6666-6666-666666666666","type":"run.ended","occurred_at":"2026-11-12T08:00:00+00:00","agent_id":"22222222-2222-2222-2222-222222222222","run_id":"33333333-3333-3333-3333-333333333333","conversation_id":null,"data":{"outcome":"completed","citation_count":1,"citations":[{"document_id":null,"filename":"faq.md","page":null,"scope":"workspace"}]}}""";
        string Chunk(string delta, string? finish, string? xHiro) =>
            "data: {\"id\":\"chatcmpl-abc\",\"object\":\"chat.completion.chunk\",\"created\":1794470400,\"model\":\"agent\","
            + "\"choices\":[{\"index\":0,\"delta\":" + delta + ",\"finish_reason\":" + (finish == null ? "null" : "\"" + finish + "\"") + "}]"
            + (xHiro == null ? "" : ",\"x_hiro\":" + xHiro) + "}\n\n";
        recorder.ResponseBody =
            Chunk("{\"role\":\"assistant\"}", null, null)
            + Chunk("{}", null, "{\"event\":" + chatEvent + "}")
            + Chunk("{\"content\":\"Hello\"}", null, null)
            + Chunk("{\"content\":\"Which file?\"}", null, "{\"status\":\"needs_input\",\"interrupt\":{\"kind\":\"question\",\"question\":\"Which file?\",\"options\":[\"a\"]},\"conversation_id\":\"77777777-7777-7777-7777-777777777777\",\"thread_id\":\"None\"}")
            + Chunk("{}", "stop", null)
            + "data: [DONE]\n\n";
        using var openai = new OpenaiCompatibleApi(http, configuration);
        var chunks = new List<ChatCompletionChunk>();
        await foreach (var chunk in openai.StreamChatCompletionsAsync(new ChatCompletionRequest(messages: new List<ChatMessage>()), Agent))
            chunks.Add(chunk);
        Check(chunks.Count == 5, "Chat chunks");
        Check(chunks[0].Delta()?.Role == "assistant" && chunks[0].Id == "chatcmpl-abc" && chunks[0].Model == "agent"
            && chunks[0].Signal == null, "Role chunk");
        var ended = chunks[1].Signal;
        Check(ended != null && ended.Is(AgentEventType.RunEnded) && ended.Seq == null && ended.Livemode == null
            && ended.ConversationId == null && ended.RunId == Guid.Parse(Run)
            && ended.DataAs<RunEndedData>() is { CitationCount: 1 } d && d.Citations[0].Filename == "faq.md"
            && ended.OccurredAt == new DateTimeOffset(2026, 11, 12, 8, 0, 0, TimeSpan.Zero), "Chat run.ended signal");
        Check(chunks[2].Content == "Hello" && chunks[2].Signal == null, "Text chunk");
        Check(chunks[3].XHiro!.Status == "needs_input" && chunks[3].XHiro!.ThreadId == "None"
            && chunks[3].XHiro!.Interrupt!["question"]!.ToString() == "Which file?", "Pause chunk");
        Check(chunks[4].FinishReason == "stop", "Finish chunk");
        checks += 5;

        // Mid-stream failure: the SSE error event's body lands in chunk.Error.
        recorder.ResponseBody = "event: error\ndata: {\"error\":{\"message\":\"Tool failed\",\"type\":\"server_error\",\"param\":null,\"code\":\"plugin_execution_error\",\"request_id\":null}}\n\n";
        chunks.Clear();
        await foreach (var chunk in openai.StreamChatCompletionsAsync(new ChatCompletionRequest(messages: new List<ChatMessage>()), Agent))
            chunks.Add(chunk);
        Check(chunks.Single().Error?.Code == "plugin_execution_error" && chunks[0].Error!.Type == "server_error", "Mid-stream error");
        checks++;

        // Refusals: the HTTP status stays ErrorCode, the API's code is HiroCode, buffered and streamed.
        var refusals = new (HttpStatusCode Status, string Code)[]
        {
            (HttpStatusCode.PaymentRequired, HiroErrorCodes.BudgetExceeded),
            (HttpStatusCode.TooManyRequests, HiroErrorCodes.RateLimitExceeded),
            (HttpStatusCode.Conflict, HiroErrorCodes.AgentsPaused),
        };
        using var agents = new AgentsApi(http, configuration);
        foreach (var (status, code) in refusals)
        {
            recorder.Status = status;
            recorder.ResponseBody = "{\"error\":{\"message\":\"Refused\",\"type\":\"invalid_request_error\",\"param\":null,\"code\":\"" + code + "\",\"request_id\":\"req_1\"}}";
            try
            {
                await foreach (var _ in openai.StreamChatCompletionsAsync(new ChatCompletionRequest(messages: new List<ChatMessage>()), Agent)) { }
                throw new Exception("Expected ApiException from a refused streamed chat");
            }
            catch (ApiException ex)
            {
                Check(ex.ErrorCode == (int)status && ex.HiroCode == code && ex.HasHiroCode(code) && ex.HiroMessage == "Refused",
                    $"Streamed {(int)status} {code}");
            }
            try
            {
                await agents.ListAgentsV1AgentsGetAsync();
                throw new Exception("Expected ApiException from a refused call");
            }
            catch (ApiException ex)
            {
                Check(ex.ErrorCode == (int)status && ex.HiroCode == code, $"Buffered {(int)status} {code}");
            }
            checks += 2;
        }

        // Bodies that are not Hiro's envelope never throw from HiroCode.
        Check(new ApiException(502, "Bad gateway", "<html>502</html>").HiroCode == null, "HTML body");
        Check(new ApiException(500, "x", "").HiroCode == null && new ApiException(0, "x").HiroCode == null, "Empty body");
        Check(new ApiException(422, "x", "{\"detail\":[{\"msg\":\"bad\"}]}").HiroCode == null, "Validation body");
        Check(new ApiException(402, "x", Newtonsoft.Json.Linq.JObject.Parse("{\"error\":{\"code\":\"spend_frozen\"}}")).HiroCode
            == HiroErrorCodes.SpendFrozen, "Parsed JSON body (Unity transport)");
        Check(new ApiException(402, "x", "{\"error\":{\"code\":7}}").HiroCode == null, "Non-string code");
        checks += 5;

        recorder.Status = HttpStatusCode.OK;
        return checks;
    }

    static string StoredSignal(int seq, string type, string data) =>
        "{\"seq\":" + seq + ",\"id\":\"" + Guid.NewGuid() + "\",\"occurred_at\":\"2026-11-12T08:00:00Z\",\"type\":\"" + type
        + "\",\"livemode\":true,\"agent_id\":\"" + Agent + "\",\"run_id\":\"" + Run + "\",\"root_run_id\":\"" + Run
        + "\",\"conversation_id\":null,\"incident_id\":null,\"data\":" + data + "}";

    static ChatCompletionChunkDelta? Delta(this ChatCompletionChunk chunk) => chunk.Choices?.FirstOrDefault()?.Delta;

    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("Signal test failed: " + message);
    }
}
