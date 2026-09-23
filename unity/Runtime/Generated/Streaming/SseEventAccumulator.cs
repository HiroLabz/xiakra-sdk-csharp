namespace HiroAi.Streaming
{
    /// <summary>
    /// The line-level half of Server-Sent-Events parsing: field accumulation and
    /// blank-line-triggered dispatch, shared by every transport that can hand it whole lines.
    /// </summary>
    /// <remarks>
    /// Ported from the line-consumption logic already proven in production —
    /// <c>dojo-game-app</c>'s <c>RESTCommunicationService.SseDownloadHandler.Consume</c> — pulled
    /// out on its own because it is entirely transport-agnostic: it only ever sees whole decoded
    /// lines, never raw bytes. Getting bytes into lines is what differs per platform (a
    /// <c>System.IO.StreamReader</c> on plain .NET; a UTF-8-boundary-safe
    /// <c>UnityEngine.Networking.DownloadHandlerScript</c> on Unity, since a chunk boundary from
    /// <c>UnityWebRequest</c> can fall anywhere, including mid-character) — both hand this class
    /// one line at a time and it does not need to know which.
    /// <para>
    /// Server-sent events are dispatched on a <em>blank</em> line, not on the data line — an event
    /// may carry several <c>data:</c> fields, and acting on the first would split one message into
    /// several. Stateful across calls for exactly that reason: a caller feeds it one line, gets
    /// back a completed frame only once the blank line that ends an event arrives.
    /// </para>
    /// </remarks>
    public sealed class SseEventAccumulator
    {
        string eventName;
        string eventData;

        /// <summary>
        /// Feeds one decoded line (no trailing <c>\r</c>/<c>\n</c>) into the accumulator.
        /// </summary>
        /// <param name="line">One line of the protocol: a field, or the blank line that ends an event.</param>
        /// <param name="eventName">
        /// The completed event's name (<c>"message"</c> if it carried no <c>event:</c> field), or
        /// <c>null</c> if this line did not complete one.
        /// </param>
        /// <param name="data">The completed event's data, or <c>null</c> if this line did not complete one.</param>
        /// <returns><c>true</c> once a full event is ready to dispatch.</returns>
        public bool TryConsumeLine(string line, out string eventName, out string data)
        {
            eventName = null;
            data = null;

            if (line.Length == 0)
            {
                if (eventData == null)
                {
                    // A blank line with nothing accumulated — a keep-alive gap, not an event.
                    return false;
                }

                eventName = this.eventName ?? "message";
                data = eventData;

                this.eventName = null;
                eventData = null;
                return true;
            }

            if (line[0] == ':')
            {
                return false; // a comment, which servers use as a keep-alive
            }

            var colon = line.IndexOf(':');
            var field = colon < 0 ? line : line.Substring(0, colon);
            var value = colon < 0 ? string.Empty : line.Substring(colon + 1).TrimStart(' ');

            if (field == "event")
            {
                this.eventName = value;
            }
            else if (field == "data")
            {
                eventData = eventData == null ? value : eventData + "\n" + value;
            }

            return false;
        }
    }
}
