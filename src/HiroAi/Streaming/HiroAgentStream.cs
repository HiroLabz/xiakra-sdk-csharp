using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using HiroAi.Model;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HiroAi.Streaming
{
    /// <summary>Thrown by <see cref="HiroAgentStream.StopAsync"/> before the stream's <c>status</c> frame has been read.</summary>
    public sealed class HiroStreamNotStartedException : InvalidOperationException
    {
        /// <summary>The refusal.</summary>
        public HiroStreamNotStartedException() : base(
            "This stream has no run id yet. Read at least its first event (the status frame) before calling StopAsync().")
        {
        }
    }

    /// <summary>
    /// One streamed agent turn (<c>POST /v1/agent/stream</c>): enumerate it for raw frames, and stop
    /// it by the run id the server announces on its opening <c>status</c> frame. The TypeScript
    /// SDK's <c>AgentStream</c>.
    /// </summary>
    /// <remarks>
    /// A stopped stream still finishes normally: its last <c>result</c> frame carries
    /// <c>status: "stopped"</c> and the partial answer, then <c>done</c>. Enumerate it once.
    /// </remarks>
    public sealed class HiroAgentStream : IAsyncEnumerable<(string EventName, string Data)>
    {
        readonly IAsyncEnumerable<(string EventName, string Data)> frames;
        readonly Func<Guid, CancellationToken, Task<StreamStopOut>> stop;

        internal HiroAgentStream(
            IAsyncEnumerable<(string EventName, string Data)> frames,
            Func<Guid, CancellationToken, Task<StreamStopOut>> stop)
        {
            this.frames = frames;
            this.stop = stop;
        }

        /// <summary>The run this stream drives, known once the <c>status</c> frame has been read.</summary>
        public Guid? RunId { get; private set; }

        /// <summary>The <c>result</c> frame's data once it has arrived; null before.</summary>
        public JObject Result { get; private set; }

        /// <summary>
        /// Asks the server to stop this run (<c>POST /v1/agent/stream/{run_id}/stop</c>); keep reading
        /// for its final frames. Throws <see cref="HiroStreamNotStartedException"/> before the
        /// <c>status</c> frame, and <c>ApiException</c> (404) once the run has ended.
        /// </summary>
        public Task<StreamStopOut> StopAsync(CancellationToken cancellationToken = default)
        {
            if (!RunId.HasValue)
            {
                throw new HiroStreamNotStartedException();
            }
            return stop(RunId.Value, cancellationToken);
        }

        /// <inheritdoc />
        public async IAsyncEnumerator<(string EventName, string Data)> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            await foreach (var frame in frames.WithCancellation(cancellationToken))
            {
                Track(frame.EventName, frame.Data);
                yield return frame;
            }
        }

        void Track(string eventName, string data)
        {
            if (eventName == "status" && !RunId.HasValue)
            {
                var runId = ObjectOf(data)?["run_id"];
                Guid id;
                if (runId != null && runId.Type == JTokenType.String && Guid.TryParse(runId.Value<string>(), out id))
                {
                    RunId = id;
                }
            }
            else if (eventName == "result")
            {
                Result = ObjectOf(data);
            }
        }

        static JObject ObjectOf(string data)
        {
            if (string.IsNullOrWhiteSpace(data))
            {
                return null;
            }
            try
            {
                using (var reader = new JsonTextReader(new System.IO.StringReader(data)))
                {
                    reader.DateParseHandling = DateParseHandling.None;
                    return JToken.ReadFrom(reader) as JObject;
                }
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }
}
