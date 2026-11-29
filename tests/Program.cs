using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HiroAi.Api;
using HiroAi.Client;
using HiroAi.Model;

// This is an executable test project so regeneration needs no test-runner plugin.
// Requests pass through generated API methods AND the real HTTP serialization.
var root = new DirectoryInfo(AppContext.BaseDirectory);
while (root != null && !File.Exists(Path.Combine(root.FullName, "generator.json")))
    root = root.Parent;
if (root == null) throw new Exception("Cannot locate SDK root");
using var spec = JsonDocument.Parse(File.ReadAllText(Path.Combine(root.FullName, "openapi.json")));
var recorder = new Recorder(spec.RootElement.GetProperty("paths").EnumerateObject()
    .Select(p => (p.Name, p.Value.EnumerateObject().Select(o => o.Name.ToUpperInvariant()).ToHashSet())));
using var http = new HttpClient(recorder);
var configuration = new Configuration { BasePath = "https://sdk.invalid", AccessToken = "test-token" };
var failures = new List<string>();
var methods = 0;
foreach (var apiType in typeof(AgentsApi).Assembly.GetTypes()
    .Where(t => t.Namespace == "HiroAi.Api" && t.IsClass && !t.IsAbstract && t.IsPublic && !t.IsNested)
    .OrderBy(t => t.FullName))
{
    using var api = (IDisposable)Activator.CreateInstance(apiType, http, configuration, null)!;
    foreach (var method in apiType.GetMethods().Where(m => m.Name.EndsWith("WithHttpInfoAsync")))
    {
        recorder.Last = null;
        try
        {
            var parameters = method.GetParameters().Select(p => p.HasDefaultValue
                ? (p.ParameterType == typeof(CancellationToken) ? CancellationToken.None : p.DefaultValue)
                : Sample(p.ParameterType)).ToArray();
            await (Task)method.Invoke(api, parameters)!;
            failures.Add($"{apiType.Name}.{method.Name}: recording transport was not called");
        }
        catch (RecordedRequest) { }
        catch (Exception ex) { failures.Add($"{apiType.Name}.{method.Name}: {ex.GetBaseException().Message}"); }
        if (recorder.Last == null)
            failures.Add($"{apiType.Name}.{method.Name}: no request observed");
        methods++;
    }
}
if (failures.Count != 0) throw new Exception(string.Join("\n", failures));

// Compare methods as well as paths; the repository gate itself only checks paths.
var expected = new HashSet<string>(StringComparer.Ordinal);
foreach (var path in spec.RootElement.GetProperty("paths").EnumerateObject())
foreach (var operation in path.Value.EnumerateObject())
    if (new[] { "get", "post", "put", "patch", "delete" }.Contains(operation.Name))
        expected.Add(operation.Name.ToUpperInvariant() + " " + NormalizeTemplate(path.Name));
var missing = expected.Except(recorder.Operations).ToArray();
var stale = recorder.Operations.Except(expected).ToArray();
if (missing.Length + stale.Length != 0)
    throw new Exception("Missing operations: " + string.Join(", ", missing) + "\nUnexpected: " + string.Join(", ", stale));

// Exercise response decoding, credentials, error propagation and cancellation too.
using var agents = new AgentsApi(http, configuration);
recorder.RecordOnly = false;
recorder.ResponseBody = "[]";
var empty = await agents.ListAgentsV1AgentsGetAsync();
Assert(empty.Count == 0, "Bare array response");
Assert(recorder.Last!.Authorization == "Bearer test-token", "Bearer credential");
recorder.ResponseBody = """
    [{"id":"11111111-1111-1111-1111-111111111111","slug":"example","name":"Example",
      "description":null,"status":"active","system_prompt":"Full config","memory_enabled":false,
      "avatar":{"kind":"preset"},"approval_required_tools":[],"created_at":"2026-09-24T00:00:00Z","updated_at":"2026-09-24T00:00:00Z"}]
    """;
var list = await agents.ListAgentsV1AgentsGetAsync();
Assert(list.Count == 1 && list[0].Name == "Example" && list[0].SystemPrompt == "Full config", "Agent decoding");
recorder.Status = HttpStatusCode.Unauthorized;
recorder.ResponseBody = "{\"error\":{\"code\":\"unauthorized\",\"message\":\"Invalid token\"}}";
try { await agents.ListAgentsV1AgentsGetAsync(); throw new Exception("Expected ApiException"); }
catch (ApiException ex) { Assert(ex.ErrorCode == 401 && ex.HiroCode == "unauthorized" && ex.HiroMessage == "Invalid token", "401 status and Hiro code"); }
using var cancelled = new CancellationTokenSource();
cancelled.Cancel();
try { await agents.ListAgentsV1AgentsGetAsync(cancellationToken: cancelled.Token); throw new Exception("Expected cancellation"); }
catch (OperationCanceledException) { }

// The typed API also works with transport interfaces alone: constructing it
// this way must not allocate or call the default HttpClient-backed ApiClient.
var syncTransport = DispatchProxy.Create<ISynchronousClient, TransportProbe>();
var asyncTransport = DispatchProxy.Create<IAsynchronousClient, TransportProbe>();
using var customAgents = new AgentsApi(syncTransport, asyncTransport, configuration);
var customResult = await customAgents.ListAgentsV1AgentsGetAsync();
Assert(customAgents.ApiClient == null && customResult.Count == 0, "Custom transport without default client");
var probe = (TransportProbe)(object)asyncTransport;
Assert(probe.Path == "/v1/agents" && probe.Options!.HeaderParameters["Authorization"].Single() == "Bearer test-token",
    "Custom transport receives path and authentication");

// Streaming wrappers: GET when there is no body, POST with one, frames parsed as they arrive.
recorder.Status = HttpStatusCode.OK;
recorder.ResponseBody = "event: presence\ndata: {\"n\":1}\n\nevent: presence\ndata: {\"n\":2}\n\n";
using var fleet = new FleetApi(http, configuration);
var frames = new List<(string, string)>();
await foreach (var frame in fleet.StreamFleetPresenceAsync()) frames.Add(frame);
Assert(frames.Count == 2 && frames[1] == ("presence", "{\"n\":2}"), "SSE frames");
Assert(recorder.Last!.Method == "GET" && recorder.Last.Path == "/v1/fleet/presence/stream"
    && recorder.Last.Authorization == "Bearer test-token", "Streaming GET");
using var workflow = new WorkflowApi(http, configuration);
await foreach (var _ in workflow.StreamWorkflowExecutionAsync(Guid.Empty, Guid.Empty, fromEventId: 3)) { }
Assert(recorder.Last!.Method == "GET" && recorder.Last.Path == "/v1/agents/*/workflow/executions/*/stream", "Streaming GET with path");
await foreach (var _ in workflow.StreamWorkflowAsync(Guid.Empty, new WorkflowExecuteRequest())) { }
Assert(recorder.Last!.Method == "POST" && recorder.Last.Body != null, "Streaming POST");
using var devSpace = new DevSpaceApi(http, configuration);
await foreach (var _ in devSpace.StreamChangesAsync(Guid.Empty, since: 5)) { }
Assert(recorder.Last!.Method == "GET" && recorder.Last.Path == "/v1/dev-space/projects/*/changes/stream", "Dev-space changes stream");
using var agentEvents = new AgentEventsApi(http, configuration);
await foreach (var _ in agentEvents.StreamAgentEventsAsync(Guid.Empty, lastEventId: "7")) { }
Assert(recorder.Last!.Method == "GET" && recorder.Last.Path == "/v1/agents/*/events/stream", "Agent events stream");

var signalChecks = await SignalTests.RunAsync(recorder, http, configuration);
var contractChecks = await ContractTests.RunAsync(recorder, http, configuration);
var parityChecks = await ParityTests.RunAsync();

var manifest = JsonSerializer.Serialize(new
{
    facade = recorder.Operations.Select(o => o[(o.IndexOf(' ') + 1)..]).Distinct().Order(StringComparer.Ordinal).ToArray(),
    rawOnly = new Dictionary<string, string>()
}, new JsonSerializerOptions { WriteIndented = true }).Replace("\r\n", "\n") + "\n";
var manifestPath = Path.Combine(root.FullName, "coverage.json");
if (System.Environment.GetEnvironmentVariable("UPDATE_SDK_COVERAGE") == "1")
    File.WriteAllText(manifestPath, manifest, new UTF8Encoding(false));
else
    Assert(File.Exists(manifestPath) && File.ReadAllText(manifestPath).Replace("\r\n", "\n") == manifest,
        "Coverage is stale. Run UPDATE_SDK_COVERAGE=1 dotnet run --project tests/HiroAi.CoverageTests.csproj");
Console.WriteLine($"PASS: {methods} generated methods; {expected.Count} operations; {recorder.Operations.Select(o => o[(o.IndexOf(' ') + 1)..]).Distinct().Count()} paths; response/auth/error/cancellation checks; {signalChecks} signal/error-code checks; {contractChecks} chat/PATCH/sign-in contract checks; {parityChecks} retry/error/webhook/config/raw/agent parity checks.");

static string NormalizeTemplate(string path) => string.Join("/", path.Split('/').Select(p => p.StartsWith('{') && p.EndsWith('}') ? "*" : p));
static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
static object? Sample(Type type)
{
    type = Nullable.GetUnderlyingType(type) ?? type;
    if (type == typeof(string)) return "coverage-value";
    if (type == typeof(Guid)) return Guid.Parse("11111111-1111-1111-1111-111111111111");
    if (type == typeof(FileParameter)) return new FileParameter("test.txt", "text/plain", new MemoryStream(Encoding.UTF8.GetBytes("test")));
    if (typeof(Stream).IsAssignableFrom(type)) return new MemoryStream();
    if (type.IsArray) return Array.CreateInstance(type.GetElementType()!, 0);
    if (type.IsEnum) return Enum.GetValues(type).GetValue(0);
    if (type.IsValueType) return Activator.CreateInstance(type);
    if (type == typeof(object)) return new { sample = true };
    if (typeof(AbstractOpenAPISchema).IsAssignableFrom(type))
    {
        var ctor = type.GetConstructors().First(c => c.GetParameters().Length == 1);
        return ctor.Invoke(new[] { Sample(ctor.GetParameters()[0].ParameterType) });
    }
    if (type.GetConstructor(Type.EmptyTypes) is not null) return Activator.CreateInstance(type);
    // Request DTO constructors validate business data; coverage probes only need
    // serializable non-null bodies and do not assert server-side business validity.
    return RuntimeHelpers.GetUninitializedObject(type);
}

sealed class RecordedRequest : Exception { }
public class TransportProbe : DispatchProxy
{
    public string? Path;
    public RequestOptions? Options;
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod!.Name != "GetAsync") throw new NotSupportedException("Probe supports async GET only");
        Path = (string)args![0]!;
        Options = (RequestOptions)args[1]!;
        return Task.FromResult(new ApiResponse<List<AgentOut>>(HttpStatusCode.OK, new List<AgentOut>()));
    }
}
sealed record Observation(string Method, string Path, string? Authorization, string? Body)
{
    public string? LastEventId { get; init; }
}
sealed class Recorder : HttpMessageHandler
{
    private readonly (Regex Pattern, string Path, HashSet<string> Methods)[] routes;
    // Method-aware: a literal path (PUT .../channels/telegram) must not swallow a templated one (DELETE .../channels/{channel}).
    public Recorder(IEnumerable<(string Path, HashSet<string> Methods)> templates)
    {
        routes = templates.OrderBy(t => t.Path.Count(c => c == '{')).Select(t => (
            new Regex("^" + string.Join("/", t.Path.Split('/').Select(p => p.StartsWith('{') ? "[^/]+" : Regex.Escape(p))) + "$"),
            string.Join("/", t.Path.Split('/').Select(p => p.StartsWith('{') ? "*" : p)), t.Methods)).ToArray();
    }
    public readonly HashSet<string> Operations = new(StringComparer.Ordinal);
    public Observation? Last;
    public bool RecordOnly = true;
    public string ResponseBody = "[]";
    public HttpStatusCode Status = HttpStatusCode.OK;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rawPath = request.RequestUri!.AbsolutePath;
        var matches = routes.Where(r => r.Methods.Contains(request.Method.Method) && r.Pattern.IsMatch(rawPath)).ToArray();
        var path = matches.Length == 0 ? rawPath : matches[0].Path;
        Last = new(request.Method.Method, path, request.Headers.Authorization?.ToString(),
            request.Content == null ? null : await request.Content.ReadAsStringAsync(cancellationToken))
        {
            LastEventId = request.Headers.TryGetValues("Last-Event-ID", out var lastEventIds) ? lastEventIds.Single() : null
        };
        if (RecordOnly)
        {
            Operations.Add(request.Method.Method + " " + path);
            throw new RecordedRequest();
        }
        return new HttpResponseMessage(Status) { Content = new StringContent(ResponseBody, Encoding.UTF8, "application/json") };
    }
}
