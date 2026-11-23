using System;
using System.Collections.Generic;
using System.Threading;
using GDF.Ads.Data;
using GDF.Ads.Messages;
using Cysharp.Threading.Tasks;
using LocalDataStorage;
using MessagePipe;
using UnityEngine;

namespace GDF.Ads.Internal
{
    /// <summary>
    /// Default <see cref="IAdsService"/> implementation. Composes the vendor adapters, enforces the remove-ads flag
    /// (banners and interstitials) and the per-placement daily caps on rewarded videos, and persists state through
    /// <see cref="ILocalDataStorage"/>. One ad is shown at a time; a load that does not finish within the load timeout
    /// fails the attempt; an adapter exception becomes a failed result. Outcomes are published through MessagePipe.
    /// </summary>
    public sealed class AdsService : IAdsService
    {
        /// <summary>Load timeout used when the constructor gets none.</summary>
        public static readonly TimeSpan DefaultLoadTimeout = TimeSpan.FromSeconds(10);

        private const string LOG_PREFIX = "[Ads]";

        private readonly IAdsInitializer _initializer;
        private readonly IAdsBanner _banner;
        private readonly IAdsInterstitial _interstitial;
        private readonly IAdsRewarded _rewarded;
        private readonly ILocalDataStorage _storage;
        private readonly IPublisher<RewardedAdFinishedMessage> _rewardedFinishedPublisher;
        private readonly IPublisher<InterstitialAdFinishedMessage> _interstitialFinishedPublisher;
        private readonly IPublisher<AdsDisabledChangedMessage> _adsDisabledChangedPublisher;
        private readonly TimeSpan _loadTimeout;
        private readonly Func<DateTime> _utcNow;
        private readonly Dictionary<string, int> _caps = new();
        private readonly Dictionary<string, int> _counters = new();

        private bool _adsDisabled;
        private int _countersUtcDay;
        private bool _adOnScreen;

        /// <summary>Creates the facade. Vendor adapters are optional; a missing one turns its calls into safe no-ops.</summary>
        /// <param name="initializer">Vendor SDK initializer, or <see langword="null"/> when no SDK needs initializing.</param>
        /// <param name="banner">Banner adapter, or <see langword="null"/> when the game has no banners.</param>
        /// <param name="interstitial">Interstitial adapter, or <see langword="null"/>.</param>
        /// <param name="rewarded">Rewarded-video adapter, or <see langword="null"/>.</param>
        /// <param name="storage">Storage that persists <see cref="AdsStateData"/>.</param>
        /// <param name="rewardedFinishedPublisher">Channel for <see cref="RewardedAdFinishedMessage"/>.</param>
        /// <param name="interstitialFinishedPublisher">Channel for <see cref="InterstitialAdFinishedMessage"/>.</param>
        /// <param name="adsDisabledChangedPublisher">Channel for <see cref="AdsDisabledChangedMessage"/>.</param>
        /// <param name="loadTimeout">
        /// How long an attempt waits for an adapter to load an ad; <see langword="null"/> uses
        /// <see cref="DefaultLoadTimeout"/>.
        /// </param>
        public AdsService(
            IAdsInitializer initializer,
            IAdsBanner banner,
            IAdsInterstitial interstitial,
            IAdsRewarded rewarded,
            ILocalDataStorage storage,
            IPublisher<RewardedAdFinishedMessage> rewardedFinishedPublisher,
            IPublisher<InterstitialAdFinishedMessage> interstitialFinishedPublisher,
            IPublisher<AdsDisabledChangedMessage> adsDisabledChangedPublisher,
            TimeSpan? loadTimeout = null)
            : this(initializer, banner, interstitial, rewarded, storage, rewardedFinishedPublisher, interstitialFinishedPublisher,
                adsDisabledChangedPublisher, loadTimeout ?? DefaultLoadTimeout, () => DateTime.UtcNow)
        {
        }

        internal AdsService(
            IAdsInitializer initializer,
            IAdsBanner banner,
            IAdsInterstitial interstitial,
            IAdsRewarded rewarded,
            ILocalDataStorage storage,
            IPublisher<RewardedAdFinishedMessage> rewardedFinishedPublisher,
            IPublisher<InterstitialAdFinishedMessage> interstitialFinishedPublisher,
            IPublisher<AdsDisabledChangedMessage> adsDisabledChangedPublisher,
            TimeSpan loadTimeout,
            Func<DateTime> utcNow)
        {
            _initializer = initializer;
            _banner = banner;
            _interstitial = interstitial;
            _rewarded = rewarded;
            _storage = storage ?? throw new ArgumentNullException(nameof(storage));
            _rewardedFinishedPublisher = rewardedFinishedPublisher ?? throw new ArgumentNullException(nameof(rewardedFinishedPublisher));
            _interstitialFinishedPublisher = interstitialFinishedPublisher ?? throw new ArgumentNullException(nameof(interstitialFinishedPublisher));
            _adsDisabledChangedPublisher = adsDisabledChangedPublisher ?? throw new ArgumentNullException(nameof(adsDisabledChangedPublisher));
            _loadTimeout = loadTimeout > TimeSpan.Zero ? loadTimeout : DefaultLoadTimeout;
            _utcNow = utcNow ?? throw new ArgumentNullException(nameof(utcNow));
            LoadState();
        }

        /// <inheritdoc />
        public bool AdsDisabled => _adsDisabled;

        /// <inheritdoc />
        public async UniTask<bool> InitializeAsync(CancellationToken cancellationToken = default)
        {
            if (_initializer == null)
                return false;

            return await _initializer.InitializeAsync(cancellationToken);
        }

        /// <inheritdoc />
        public void ShowBanner()
        {
            if (_adsDisabled || _banner == null)
                return;

            _banner.Show();
        }

        /// <inheritdoc />
        public void HideBanner()
        {
            _banner?.Hide();
        }

        /// <inheritdoc />
        public async UniTask<bool> ShowInterstitialAsync(string placement, CancellationToken cancellationToken = default)
        {
            bool shown = await ShowInterstitialCoreAsync(cancellationToken);
            _interstitialFinishedPublisher.Publish(new InterstitialAdFinishedMessage(placement, shown));
            return shown;
        }

        /// <inheritdoc />
        public async UniTask<EAdsRewardedResult> ShowRewardedAsync(string placement, CancellationToken cancellationToken = default)
        {
            EAdsRewardedResult result = await ShowRewardedCoreAsync(placement, cancellationToken);
            _rewardedFinishedPublisher.Publish(new RewardedAdFinishedMessage(placement, result));
            return result;
        }

        /// <inheritdoc />
        public int GetRewardedWatchedToday(string placement)
        {
            ResetCountersIfNewDay();
            return _counters.TryGetValue(placement ?? string.Empty, out int count) ? count : 0;
        }

        /// <inheritdoc />
        public int GetRewardedDailyCap(string placement)
        {
            return _caps.TryGetValue(placement ?? string.Empty, out int cap) ? cap : int.MaxValue;
        }

        /// <inheritdoc />
        public void SetRewardedDailyCap(string placement, int cap)
        {
            if (string.IsNullOrEmpty(placement))
                return;

            _caps[placement] = Math.Max(0, cap);
            TryPersist();
        }

        /// <inheritdoc />
        public void SetAdsDisabled(bool disabled)
        {
            if (_adsDisabled == disabled)
                return;

            // Saved before applied: a purchase that did not reach the save throws and can be retried.
            _storage.Save(BuildState(disabled));
            _adsDisabled = disabled;

            if (disabled)
                HideBanner();

            _adsDisabledChangedPublisher.Publish(new AdsDisabledChangedMessage(disabled));
        }

        private bool IsSdkReady => _initializer == null || _initializer.IsReady;

        private async UniTask<bool> ShowInterstitialCoreAsync(CancellationToken cancellationToken)
        {
            if (_adsDisabled || _interstitial == null || !IsSdkReady || _adOnScreen)
                return false;

            _adOnScreen = true;
            try
            {
                if (!_interstitial.IsReady)
                    await LoadAsync(_interstitial.Load, cancellationToken);

                // Remove-ads may have been bought while the ad was loading.
                if (_adsDisabled || !_interstitial.IsReady)
                    return false;

                return await _interstitial.Show(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                return false;
            }
            finally
            {
                _adOnScreen = false;
            }
        }

        private async UniTask<EAdsRewardedResult> ShowRewardedCoreAsync(string placement, CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(placement))
            {
                Debug.LogWarning($"{LOG_PREFIX} ShowRewardedAsync called with an empty placement.");
                return EAdsRewardedResult.Failed;
            }

            if (_rewarded == null || !IsSdkReady || _adOnScreen)
                return EAdsRewardedResult.Failed;

            if (IsCapReached(placement))
                return EAdsRewardedResult.CapReached;

            EAdsRewardedResult result;
            _adOnScreen = true;
            try
            {
                if (!_rewarded.IsReady)
                    await LoadAsync(_rewarded.Load, cancellationToken);

                if (!_rewarded.IsReady)
                    return EAdsRewardedResult.Failed;

                result = await _rewarded.Show(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                return EAdsRewardedResult.Failed;
            }
            finally
            {
                _adOnScreen = false;
            }

            if (result == EAdsRewardedResult.Rewarded)
            {
                // Count on the day the reward arrived, not the day the ad started.
                ResetCountersIfNewDay();
                _counters[placement] = (_counters.TryGetValue(placement, out int watched) ? watched : 0) + 1;
                TryPersist();
            }

            return result;
        }

        private async UniTask LoadAsync(Func<CancellationToken, UniTask> load, CancellationToken cancellationToken)
        {
            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            // Disposed before the source: a timer left running would cancel a disposed source after an in-time load.
            using IDisposable timer = timeout.CancelAfterSlim(_loadTimeout, DelayType.Realtime);
            try
            {
                // AttachExternalCancellation also gives up on an adapter that ignores its token.
                await load(timeout.Token).AttachExternalCancellation(timeout.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                Debug.LogWarning($"{LOG_PREFIX} The ad did not load within {_loadTimeout.TotalSeconds:0.#} s.");
            }
        }

        private bool IsCapReached(string placement)
        {
            ResetCountersIfNewDay();
            int cap = _caps.TryGetValue(placement, out int c) ? c : int.MaxValue;
            int watched = _counters.TryGetValue(placement, out int w) ? w : 0;
            return watched >= cap;
        }

        private void LoadState()
        {
            // Reading only: nothing is written until the state changes.
            _countersUtcDay = CurrentUtcDay();
            if (!_storage.TryLoad(out AdsStateData loaded))
                return;

            _adsDisabled = loaded.AdsDisabled;
            _countersUtcDay = loaded.CountersUtcDay;

            if (loaded.Caps != null)
                foreach (AdsStateData.CapEntry entry in loaded.Caps)
                    if (!string.IsNullOrEmpty(entry.Placement))
                        _caps[entry.Placement] = Math.Max(0, entry.Cap);

            if (loaded.Counters != null)
                foreach (AdsStateData.CounterEntry entry in loaded.Counters)
                    if (!string.IsNullOrEmpty(entry.Placement))
                        _counters[entry.Placement] = Math.Max(0, entry.Count);
        }

        private void ResetCountersIfNewDay()
        {
            int today = CurrentUtcDay();
            if (_countersUtcDay == today)
                return;

            _countersUtcDay = today;
            _counters.Clear();
            TryPersist();
        }

        // Caps and counters are not purchases: a failed write is logged and the session keeps the values in memory.
        private void TryPersist()
        {
            try
            {
                _storage.Save(BuildState(_adsDisabled));
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"{LOG_PREFIX} Could not save ads state: {exception.Message}");
            }
        }

        private AdsStateData BuildState(bool adsDisabled)
        {
            AdsStateData state = new AdsStateData
            {
                AdsDisabled = adsDisabled,
                CountersUtcDay = _countersUtcDay,
                Caps = new List<AdsStateData.CapEntry>(),
                Counters = new List<AdsStateData.CounterEntry>(),
            };

            foreach (KeyValuePair<string, int> pair in _caps)
                state.Caps.Add(new AdsStateData.CapEntry { Placement = pair.Key, Cap = pair.Value });

            foreach (KeyValuePair<string, int> pair in _counters)
                state.Counters.Add(new AdsStateData.CounterEntry { Placement = pair.Key, Count = pair.Value });

            return state;
        }

        private int CurrentUtcDay()
        {
            DateTime now = _utcNow();
            return now.Year * 10000 + now.Month * 100 + now.Day;
        }
    }
}
