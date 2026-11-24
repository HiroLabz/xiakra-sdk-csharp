using HiroAi.Api;
using HiroAi.Client;
using HiroAi.Model;

// The S8 contract checks (ClickUp 14ze67xbmpb): the buffered chat answer is typed with its
// signals, a PATCH sends only what the caller set, and the game's sign-in and Dojo token routes
// decode. Fixtures follow hiro-ai-api's schemas/openai.py, schemas/auth*.py and api/v1/dojo.py.
static class ContractTests
{
    const string Agent = "22222222-2222-2222-2222-222222222222";

    public static async Task<int> RunAsync(Recorder recorder, HttpClient http, Configuration configuration)
    {
        var checks = 0;
        recorder.RecordOnly = false;

        // The buffered chat answer: typed, with x_hiro.events read as signals.
        recorder.ResponseBody = """
            {"id":"chatcmpl-1","object":"chat.completion","created":1763000000,"model":"agent",
             "choices":[{"index":0,"message":{"role":"assistant","content":"Done."},"finish_reason":"stop"}],
             "usage":{"prompt_tokens":3,"completion_tokens":2,"total_tokens":5},
             "x_hiro":{"status":"completed","conversation_id":"66666666-6666-6666-6666-666666666666",
               "events":[{"id":"77777777-7777-7777-7777-777777777777","type":"blocked","occurred_at":"2026-11-24T08:00:00Z",
                 "agent_id":"22222222-2222-2222-2222-222222222222","data":{"kind":"tool","reason":"tool_not_enabled","what":"send_email"}},
                {"type":"run.ended","data":{"outcome":"finished"}},{"no":"type"}]}}
            """;
        using var openai = new OpenaiCompatibleApi(http, configuration);
        var answer = await openai.ChatCompletionsV1ChatCompletionsPostAsync(
            new ChatCompletionRequest(messages: new List<ChatMessage> { new ChatMessage(role: "user", content: "hi") }));
        Check(answer.Choices.Single().Message.Content == "Done." && answer.Usage.TotalTokens == 5, "Buffered chat answer");
        Check(answer.XHiro.Events.Count == 3 && answer.XHiro.Signals.Count == 2, "Buffered x_hiro.events");
        var blocked = answer.XHiro.Signals[0];
        Check(blocked.Is(AgentEventType.Blocked) && blocked.DataAs<BlockedData>()?.Reason == "tool_not_enabled"
            && blocked.AgentId == Guid.Parse(Agent) && blocked.OccurredAt.HasValue, "Buffered blocked signal");
        Check(answer.XHiro.Signals[1].Is(AgentEventType.RunEnded), "Buffered run.ended signal");
        Check(recorder.Last!.Method == "POST" && recorder.Last.Path == "/v1/chat/completions", "Buffered chat route");
        checks += 5;

        // A PATCH sends only the fields the caller set: pausing an agent keeps its name and prompt.
        recorder.ResponseBody = """
            {"id":"22222222-2222-2222-2222-222222222222","slug":"example","name":"Example","description":null,
             "status":"paused","system_prompt":"Kept","memory_enabled":false,"avatar":{"kind":"preset"},
             "approval_required_tools":[],"created_at":"2026-09-24T00:00:00Z","updated_at":"2026-09-24T00:00:00Z"}
            """;
        using var agents = new AgentsApi(http, configuration);
        var paused = await agents.UpdateAgentV1AgentsAgentIdPatchAsync(Guid.Parse(Agent), new AgentUpdate(status: AgentStatus.Paused));
        var sent = Newtonsoft.Json.Linq.JObject.Parse(recorder.Last!.Body!);
        Check(sent.Count == 1 && (string?)sent["status"] == "paused", $"PATCH sends only status: {recorder.Last.Body}");
        Check(recorder.Last.Method == "PATCH" && paused.SystemPrompt == "Kept", "PATCH route and answer");
        var cleared = new AgentUpdate(name: "Renamed", rateLimitRpm: 0);
        var written = Newtonsoft.Json.Linq.JObject.Parse(cleared.ToJson());
        Check(written.Count == 2 && (int?)written["rate_limit_rpm"] == 0, "A set 0 is still sent");
        checks += 3;

        // Sign-in: the status-discriminated login answer, and the Dojo token.
        recorder.ResponseBody = """
            {"status":"second_factor_required","challenge_token":"challenge","methods":["totp","email"],
             "default_method":"totp","email_hint":"p***@example.com","expires_in":300}
            """;
        using var auth = new AuthApi(http, configuration);
        var login = await auth.LoginV1AuthLoginPostAsync(new LoginRequest(email: "player@example.com", password: "secret"));
        Check(login.GetSecondFactorRequiredOut()?.ChallengeToken == "challenge"
            && login.GetSecondFactorRequiredOut().DefaultMethod == SecondFactorMethod.Totp, "Login asks for a second factor");
        Check(recorder.Last!.Method == "POST" && recorder.Last.Path == "/v1/auth/login"
            && recorder.Last.Body!.Contains("player@example.com"), "Login route and body");
        recorder.ResponseBody = """{"token":"dojo-token","expires_at":"2026-11-24T09:00:00Z"}""";
        var dojo = await auth.RenewTokenV1DojoTokenPostAsync();
        Check(dojo.Token == "dojo-token" && recorder.Last!.Path == "/v1/dojo/token", "Dojo token");
        checks += 3;

        return checks;
    }

    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("Contract test failed: " + message);
    }
}
