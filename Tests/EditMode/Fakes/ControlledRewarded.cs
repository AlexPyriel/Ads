using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace GDF.Ads.Tests.EditMode.Fakes
{
    /// <summary>Rewarded adapter whose load and show finish only when the test says so, or throw on demand.</summary>
    internal sealed class ControlledRewarded : IAdsRewarded
    {
        private UniTaskCompletionSource _load = new();
        private UniTaskCompletionSource<EAdsRewardedResult> _show = new();

        public bool IsReady { get; set; }

        /// <summary>Load never finishes, like a network with no fill.</summary>
        internal bool LoadHangs { get; set; }

        /// <summary>Show throws, like a broken SDK binding.</summary>
        internal bool ShowThrows { get; set; }

        internal int ShowCalls { get; private set; }

        public async UniTask Load(CancellationToken cancellationToken = default)
        {
            if (LoadHangs)
                await UniTask.Never(cancellationToken);
            else
                await _load.Task;
        }

        public UniTask<EAdsRewardedResult> Show(CancellationToken cancellationToken = default)
        {
            ShowCalls++;
            if (ShowThrows)
                throw new InvalidOperationException("SDK failure (test).");

            return _show.Task;
        }

        internal void FinishLoad()
        {
            IsReady = true;
            _load.TrySetResult();
        }

        internal void FinishShow(EAdsRewardedResult result)
        {
            UniTaskCompletionSource<EAdsRewardedResult> show = _show;
            _show = new UniTaskCompletionSource<EAdsRewardedResult>();
            show.TrySetResult(result);
        }
    }
}
