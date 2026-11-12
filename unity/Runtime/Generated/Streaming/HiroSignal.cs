using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using HiroAi.Model;

namespace HiroAi.Streaming
{
    /// <summary>
    /// One agent signal (Dojo S1–S7), read the same way from every place the API sends one: the
    /// per-agent stream (<c>/v1/agents/{agent_id}/events/stream</c>), the company stream
    /// (<c>/v1/events/stream</c>), the list route (<c>/v1/events</c>) and a chat chunk's
    /// <c>x_hiro.event</c>.
    /// </summary>
    /// <remarks>
    /// <see cref="Data"/> is the generated model for the signal's type (<see cref="BlockedData"/>,
    /// <see cref="BudgetWarningData"/>, <see cref="RunEndedData"/> ...); use
    /// <see cref="DataAs{T}"/>. A type this SDK does not know yet, or data that does not fit its
    /// model, keeps <see cref="Data"/> null and still has <see cref="Type"/> and
    /// <see cref="RawData"/>, so a new server signal never throws. Fields the model does not
    /// declare (a blocked signal's <c>code</c>, an approval's token on the chat) are in each
    /// model's <c>AdditionalProperties</c> and in <see cref="RawData"/>.
    /// <para>
    /// Chat signals carry no <see cref="Seq"/>, <see cref="Livemode"/>, <see cref="RootRunId"/>
    /// or <see cref="IncidentId"/>; those are null there.
    /// </para>
    /// </remarks>
    public sealed class HiroSignal
    {
        static readonly Dictionary<string, (AgentEventType Kind, System.Type DataType)> KnownTypes =
            new Dictionary<string, (AgentEventType Kind, System.Type DataType)>(StringComparer.Ordinal)
            {
                ["run.started"] = (AgentEventType.RunStarted, typeof(RunStartedData)),
                ["run.ended"] = (AgentEventType.RunEnded, typeof(RunEndedData)),
                ["activity"] = (AgentEventType.Activity, typeof(ActivityData)),
                ["plan.updated"] = (AgentEventType.PlanUpdated, typeof(PlanUpdatedData)),
                ["needs_input"] = (AgentEventType.NeedsInput, typeof(NeedsInputData)),
                ["approval.needed"] = (AgentEventType.ApprovalNeeded, typeof(ApprovalData)),
                ["approval.resolved"] = (AgentEventType.ApprovalResolved, typeof(ApprovalData)),
                ["approval.expired"] = (AgentEventType.ApprovalExpired, typeof(ApprovalData)),
                ["blocked"] = (AgentEventType.Blocked, typeof(BlockedData)),
                ["integration.status"] = (AgentEventType.IntegrationStatus, typeof(IntegrationStatusData)),
                ["security"] = (AgentEventType.Security, typeof(SecurityData)),
                ["agent.lifecycle"] = (AgentEventType.AgentLifecycle, typeof(AgentLifecycleData)),
                ["incident.control"] = (AgentEventType.IncidentControl, typeof(IncidentControlData)),
                ["agent.status"] = (AgentEventType.AgentStatus, typeof(AgentStatusData)),
                ["agent.health"] = (AgentEventType.AgentHealth, typeof(AgentHealthData)),
                ["agent.config"] = (AgentEventType.AgentConfig, typeof(AgentConfigData)),
                ["budget.warning"] = (AgentEventType.BudgetWarning, typeof(BudgetWarningData)),
                ["eval.finished"] = (AgentEventType.EvalFinished, typeof(EvalFinishedData)),
            };

        static readonly JsonSerializer DataSerializer = JsonSerializer.Create(new JsonSerializerSettings
        {
            MissingMemberHandling = MissingMemberHandling.Ignore,
            DateParseHandling = DateParseHandling.None,
        });

        HiroSignal() { }

        /// <summary>The wire type, such as <c>blocked</c> or <c>budget.warning</c>; never null.</summary>
        public string Type { get; private set; }

        /// <summary>The type as the generated enum; null for a type this SDK does not know.</summary>
        public AgentEventType? KnownType { get; private set; }

        /// <summary>The stream position, the SSE id to resume after; null on chat signals.</summary>
        public long? Seq { get; private set; }

        public Guid? Id { get; private set; }

        public DateTimeOffset? OccurredAt { get; private set; }

        /// <summary>Whether the signal is from live (not test) traffic; null on chat signals.</summary>
        public bool? Livemode { get; private set; }

        public Guid? AgentId { get; private set; }

        public Guid? RunId { get; private set; }

        /// <summary>The first run of a handoff chain; null on chat signals.</summary>
        public Guid? RootRunId { get; private set; }

        public Guid? ConversationId { get; private set; }

        public Guid? IncidentId { get; private set; }

        /// <summary>The typed data model, or null (unknown type, or data that does not fit).</summary>
        public object Data { get; private set; }

        /// <summary>The signal's <c>data</c> object as sent; never null.</summary>
        public JObject RawData { get; private set; }

        /// <summary>The whole signal as sent; never null.</summary>
        public JObject Raw { get; private set; }

        /// <summary>True when <see cref="KnownType"/> equals <paramref name="type"/>.</summary>
        public bool Is(AgentEventType type)
        {
            return KnownType == type;
        }

        /// <summary><see cref="Data"/> as <typeparamref name="T"/>, or null when it is not one.</summary>
        public T DataAs<T>() where T : class
        {
            return Data as T;
        }

        /// <summary>A string field of <see cref="RawData"/>, e.g. a blocked signal's <c>code</c>.</summary>
        public string GetDataString(string key)
        {
            var token = RawData[key];
            return token != null && token.Type == JTokenType.String ? token.Value<string>() : null;
        }

        /// <summary>Parses one signal's JSON; null when it is not a JSON object with a <c>type</c>.</summary>
        public static HiroSignal Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }
            JObject obj;
            try
            {
                using (var reader = new JsonTextReader(new StringReader(json)))
                {
                    reader.DateParseHandling = DateParseHandling.None;
                    obj = JToken.ReadFrom(reader) as JObject;
                }
            }
            catch (JsonException)
            {
                return null;
            }
            return FromJson(obj);
        }

        /// <summary>Reads one signal object; null when it is null or has no string <c>type</c>.</summary>
        public static HiroSignal FromJson(JObject obj)
        {
            var type = obj == null ? null : StringOf(obj["type"]);
            if (type == null)
            {
                return null;
            }

            var rawData = obj["data"] as JObject ?? new JObject();
            var signal = new HiroSignal
            {
                Type = type,
                Raw = obj,
                RawData = rawData,
                Seq = LongOf(obj["seq"]),
                Id = GuidOf(obj["id"]),
                OccurredAt = DateOf(obj["occurred_at"]),
                Livemode = obj["livemode"] != null && obj["livemode"].Type == JTokenType.Boolean
                    ? obj["livemode"].Value<bool>()
                    : (bool?)null,
                AgentId = GuidOf(obj["agent_id"]),
                RunId = GuidOf(obj["run_id"]),
                RootRunId = GuidOf(obj["root_run_id"]),
                ConversationId = GuidOf(obj["conversation_id"]),
                IncidentId = GuidOf(obj["incident_id"]),
            };

            if (KnownTypes.TryGetValue(type, out var known))
            {
                signal.KnownType = known.Kind;
                try
                {
                    signal.Data = rawData.ToObject(known.DataType, DataSerializer);
                }
                catch (Exception)
                {
                    // A field whose value no longer fits the model costs the typed view only.
                    signal.Data = null;
                }
            }
            return signal;
        }

        /// <summary>Reads a signal from the list route (<c>GET /v1/events</c>).</summary>
        public static HiroSignal FromEvent(AgentEventOut agentEvent)
        {
            if (agentEvent == null)
            {
                return null;
            }
            var obj = new JObject
            {
                ["seq"] = agentEvent.Seq,
                ["id"] = agentEvent.Id.ToString(),
                ["occurred_at"] = agentEvent.OccurredAt.ToString("o", CultureInfo.InvariantCulture),
                ["type"] = JToken.FromObject(agentEvent.Type).Value<string>(),
                ["livemode"] = agentEvent.Livemode,
                ["agent_id"] = agentEvent.AgentId?.ToString(),
                ["run_id"] = agentEvent.RunId?.ToString(),
                ["root_run_id"] = agentEvent.RootRunId?.ToString(),
                ["conversation_id"] = agentEvent.ConversationId?.ToString(),
                ["incident_id"] = agentEvent.IncidentId?.ToString(),
                ["data"] = agentEvent.Data == null ? new JObject() : JObject.FromObject(agentEvent.Data),
            };
            return FromJson(obj);
        }

        static string StringOf(JToken token)
        {
            return token != null && token.Type == JTokenType.String ? token.Value<string>() : null;
        }

        static long? LongOf(JToken token)
        {
            return token != null && token.Type == JTokenType.Integer ? token.Value<long>() : (long?)null;
        }

        static Guid? GuidOf(JToken token)
        {
            if (token == null)
            {
                return null;
            }
            if (token.Type == JTokenType.Guid)
            {
                return token.Value<Guid>();
            }
            return Guid.TryParse(StringOf(token), out var value) ? value : (Guid?)null;
        }

        static DateTimeOffset? DateOf(JToken token)
        {
            if (token == null)
            {
                return null;
            }
            if (token.Type == JTokenType.Date)
            {
                var value = ((JValue)token).Value;
                if (value is DateTimeOffset offset)
                {
                    return offset;
                }
                var date = (DateTime)value;
                return new DateTimeOffset(date.Kind == DateTimeKind.Unspecified
                    ? DateTime.SpecifyKind(date, DateTimeKind.Utc)
                    : date);
            }
            var text = StringOf(token);
            return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var parsed)
                ? parsed
                : (DateTimeOffset?)null;
        }
    }
}
