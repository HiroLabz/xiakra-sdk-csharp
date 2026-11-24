using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using HiroAi.Streaming;

namespace HiroAi.Model
{
    /// <summary>
    /// The buffered chat answer's signals, read the way a streamed chunk's <c>x_hiro.event</c> is.
    /// </summary>
    /// <remarks>
    /// <c>POST /v1/chat/completions</c> without <c>stream</c> carries the run's signals (activity,
    /// plan, approval, blocked ...) in <c>x_hiro.events</c>, oldest first. The generated
    /// <see cref="Events"/> holds them as plain dictionaries; <see cref="Signals"/> reads each into
    /// a <see cref="HiroSignal"/>, skipping any entry that is not a signal object.
    /// </remarks>
    public partial class HiroCompletionExtension
    {
        /// <summary>Each of <see cref="Events"/> as a typed <see cref="HiroSignal"/>.</summary>
        public IReadOnlyList<HiroSignal> Signals
        {
            get
            {
                var signals = new List<HiroSignal>();
                if (Events == null)
                {
                    return signals;
                }
                foreach (var entry in Events)
                {
                    var signal = entry == null ? null : HiroSignal.FromJson(JObject.FromObject(entry));
                    if (signal != null)
                    {
                        signals.Add(signal);
                    }
                }
                return signals;
            }
        }
    }
}
