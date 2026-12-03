using System;

namespace GDF.Ads
{
    /// <summary>
    /// Time source of the daily caps of <see cref="IAdsService"/>: a new UTC day resets the counters. The package uses
    /// the device clock by default; a game passes its own clock, for example one that never goes back or that tests and
    /// debug tools can move.
    /// </summary>
    public interface IAdsClock
    {
        /// <summary>The current moment in UTC.</summary>
        public DateTime UtcNow { get; }
    }
}
