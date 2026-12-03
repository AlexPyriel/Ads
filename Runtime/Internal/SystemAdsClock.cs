using System;
using UnityEngine.Scripting;

namespace GDF.Ads.Internal
{
    /// <summary>Device clock for <see cref="IAdsService"/>; the default when the game gives no clock of its own.</summary>
    public sealed class SystemAdsClock : IAdsClock
    {
        /// <summary>Creates the device clock.</summary>
        [Preserve]
        public SystemAdsClock()
        {
        }

        /// <inheritdoc />
        public DateTime UtcNow => DateTime.UtcNow;
    }
}
