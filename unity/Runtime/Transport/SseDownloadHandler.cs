using System;
using System.Text;
using HiroAi.Streaming;
using UnityEngine.Networking;

namespace HiroAi.Client
{
    /// <summary>
    /// Reads a <c>text/event-stream</c> body and reports whole events as they land.
    /// </summary>
    /// <remarks>
    /// A near-verbatim port of the <c>SseDownloadHandler</c> already proven in production in
    /// <c>dojo-game-app</c>'s <c>RESTCommunicationService.cs</c> — the byte-chunk decoding and
    /// line-splitting are unchanged; only the field-parsing/dispatch logic is different, delegated
    /// to the shared <see cref="SseEventAccumulator"/> instead of duplicating it here.
    /// <para>
    /// A custom handler is the only way to see an HTTP body arrive in pieces under
    /// <see cref="UnityWebRequest"/>: <see cref="DownloadHandlerBuffer"/> holds everything until
    /// the request completes, which for a streamed answer means the whole point of streaming is
    /// lost — the caller would wait for the full reply and then get it all at once.
    /// </para>
    /// <para>
    /// <c>ReceiveData</c> is called on the main thread by the player loop, so <paramref name="onEvent"/>
    /// can touch the UI directly with no marshalling.
    /// </para>
    /// </remarks>
    sealed class SseDownloadHandler : DownloadHandlerScript
    {
        readonly Action<string, string> onEvent;
        readonly SseEventAccumulator accumulator = new SseEventAccumulator();
        readonly StringBuilder pending = new StringBuilder();
        readonly StringBuilder all = new StringBuilder();

        /// <summary>
        /// Decodes the body, and is stateful across chunks — which is the whole reason it is here
        /// rather than a call to <c>Encoding.UTF8.GetString</c>.
        /// </summary>
        /// <remarks>
        /// A chunk boundary lands every 4096 bytes with no regard for what it cuts through. A
        /// stateless decode of each chunk turns a multi-byte character straddling that edge into
        /// two replacement characters, one at the tail of one chunk and one at the head of the
        /// next — so an em dash, a curly quote, an accented letter, CJK or an emoji arrives broken,
        /// and a streamed model reply is full of all five. This holds the leading bytes until the
        /// rest of the character lands.
        /// </remarks>
        readonly System.Text.Decoder decoder = Encoding.UTF8.GetDecoder();

        /// <summary>Reused between chunks, and grown only if one ever needs more.</summary>
        char[] chars = new char[4096];

        internal SseDownloadHandler(Action<string, string> onEvent)
            : base(new byte[4096])
        {
            this.onEvent = onEvent;
        }

        /// <summary>
        /// Everything received, for error reporting. <see cref="DownloadHandlerScript"/>'s own
        /// <c>text</c>/<c>data</c> properties are unreliable for a script handler that manages its
        /// own accumulation (they read back empty here), so this is the only way to see the body
        /// of a non-2xx response — Unity still delivers it through <see cref="ReceiveData"/> even
        /// though the request "failed".
        /// </summary>
        internal string Text => all.ToString();

        protected override bool ReceiveData(byte[] data, int length)
        {
            if (data == null || length <= 0)
            {
                return false;
            }

            var needed = decoder.GetCharCount(data, 0, length, false);
            if (chars.Length < needed)
            {
                chars = new char[needed];
            }

            var written = decoder.GetChars(data, 0, length, chars, 0, false);
            if (written == 0)
            {
                // The entire chunk was the front of a character split across this boundary. There
                // is nothing to append yet, and nothing to drain.
                return true;
            }

            all.Append(chars, 0, written);
            pending.Append(chars, 0, written);
            Drain();

            return true;
        }

        /// <summary>
        /// Pulls every complete line out of the buffer and leaves any partial one behind.
        /// </summary>
        /// <remarks>
        /// A chunk boundary can fall anywhere, including halfway through a JSON payload. So only
        /// lines terminated by a newline are acted on; the remainder stays in the buffer until the
        /// rest of it arrives.
        /// <para>
        /// A boundary inside a multi-byte <em>character</em> is not dealt with here — it cannot be,
        /// because by this point the bytes have already been decoded. That one is handled a layer
        /// earlier by <see cref="decoder"/>, so everything arriving here is whole characters and
        /// this only has to reason about whole lines.
        /// </para>
        /// </remarks>
        void Drain()
        {
            while (true)
            {
                var text = pending.ToString();
                var breakAt = text.IndexOf('\n');

                if (breakAt < 0)
                {
                    return;
                }

                var line = text.Substring(0, breakAt).TrimEnd('\r');
                pending.Remove(0, breakAt + 1);

                if (accumulator.TryConsumeLine(line, out var eventName, out var data))
                {
                    onEvent?.Invoke(eventName, data);
                }
            }
        }
    }
}
