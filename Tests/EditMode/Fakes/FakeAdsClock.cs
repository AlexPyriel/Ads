using System;

namespace GDF.Ads.Tests.EditMode.Fakes
{
    /// <summary>Clock the test moves by hand.</summary>
    internal sealed class FakeAdsClock : IAdsClock
    {
        private readonly Func<DateTime> _now;

        public FakeAdsClock(Func<DateTime> now)
        {
            _now = now;
        }

        public DateTime UtcNow => _now();
    }
}
