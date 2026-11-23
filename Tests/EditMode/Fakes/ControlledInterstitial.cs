using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace GDF.Ads.Tests.EditMode.Fakes
{
    /// <summary>Interstitial adapter whose load finishes only when the test says so, or whose show throws.</summary>
    internal sealed class ControlledInterstitial : IAdsInterstitial
    {
        private readonly UniTaskCompletionSource _load = new();

        public bool IsReady { get; set; }

        /// <summary>Show throws, like a broken SDK binding.</summary>
        internal bool ShowThrows { get; set; }

        internal int ShowCalls { get; private set; }

        public UniTask Load(CancellationToken cancellationToken = default) => _load.Task;

        public UniTask<bool> Show(CancellationToken cancellationToken = default)
        {
            ShowCalls++;
            if (ShowThrows)
                throw new InvalidOperationException("SDK failure (test).");

            return UniTask.FromResult(true);
        }

        internal void FinishLoad()
        {
            IsReady = true;
            _load.TrySetResult();
        }
    }
}
