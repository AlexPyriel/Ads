using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Cysharp.Threading.Tasks;
using GDF.Ads.Messages;
using GDF.Ads.Tests.EditMode.Fakes;
using MessagePipe;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace GDF.Ads.Tests.EditMode
{
    /// <summary>Regression tests for the ads audit (ADS-01..04, 06, 07). ADS-05 (clock moved back) is out of scope.</summary>
    public sealed class AdsServiceAuditTests
    {
        private static readonly TimeSpan ShortTimeout = TimeSpan.FromSeconds(0.2);

        private IServiceProvider _pipe;
        private List<RewardedAdFinishedMessage> _rewardedFinished;
        private List<InterstitialAdFinishedMessage> _interstitialFinished;
        private List<IDisposable> _subscriptions;
        private InMemoryStorage _storage;
        private DateTime _now;

        [SetUp]
        public void SetUp()
        {
            BuiltinContainerBuilder builder = new();
            builder.AddMessagePipe();
            builder.AddMessageBroker<RewardedAdFinishedMessage>();
            builder.AddMessageBroker<InterstitialAdFinishedMessage>();
            builder.AddMessageBroker<AdsDisabledChangedMessage>();
            _pipe = builder.BuildServiceProvider();

            _rewardedFinished = new List<RewardedAdFinishedMessage>();
            _interstitialFinished = new List<InterstitialAdFinishedMessage>();
            _subscriptions = new List<IDisposable>
            {
                _pipe.GetRequiredService<ISubscriber<RewardedAdFinishedMessage>>().Subscribe(_rewardedFinished.Add),
                _pipe.GetRequiredService<ISubscriber<InterstitialAdFinishedMessage>>().Subscribe(_interstitialFinished.Add),
            };
            _storage = new InMemoryStorage();
            _now = new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (IDisposable subscription in _subscriptions)
                subscription.Dispose();
        }

        // ADS-01
        [Test]
        public void FailedSave_RemoveAdsThrowsAndRetrySucceeds()
        {
            Internal.AdsService service = Create();
            _storage.FailSaves = true;

            Assert.Throws<IOException>(() => service.SetAdsDisabled(true));
            Assert.That(service.AdsDisabled, Is.False, "A purchase that was not saved is not applied.");

            _storage.FailSaves = false;
            service.SetAdsDisabled(true);

            Assert.That(Create().AdsDisabled, Is.True, "The retry reaches the save.");
        }

        // ADS-02
        [UnityTest]
        public IEnumerator ParallelRewarded_GrantsOnlyWithinCap() => UniTask.ToCoroutine(async () =>
        {
            ControlledRewarded rewarded = new() { IsReady = true };
            Internal.AdsService service = Create(rewarded: rewarded);
            service.SetRewardedDailyCap("hint", 1);

            UniTask<EAdsRewardedResult> first = service.ShowRewardedAsync("hint");
            UniTask<EAdsRewardedResult> second = service.ShowRewardedAsync("hint");
            rewarded.FinishShow(EAdsRewardedResult.Rewarded);
            rewarded.FinishShow(EAdsRewardedResult.Rewarded);
            (EAdsRewardedResult a, EAdsRewardedResult b) = await UniTask.WhenAll(first, second);

            int granted = (a == EAdsRewardedResult.Rewarded ? 1 : 0) + (b == EAdsRewardedResult.Rewarded ? 1 : 0);
            Assert.That(granted, Is.EqualTo(1));
            Assert.That(service.GetRewardedWatchedToday("hint"), Is.EqualTo(1));
        });

        // ADS-02
        [UnityTest]
        public IEnumerator RewardWatchedAcrossMidnight_CountsForTheNewDay() => UniTask.ToCoroutine(async () =>
        {
            ControlledRewarded rewarded = new() { IsReady = true };
            Internal.AdsService service = Create(rewarded: rewarded);
            _now = new DateTime(2026, 3, 1, 23, 59, 50, DateTimeKind.Utc);

            UniTask<EAdsRewardedResult> show = service.ShowRewardedAsync("hint");
            _now = new DateTime(2026, 3, 2, 0, 0, 20, DateTimeKind.Utc);
            rewarded.FinishShow(EAdsRewardedResult.Rewarded);
            await show;

            Assert.That(service.GetRewardedWatchedToday("hint"), Is.EqualTo(1));
        });

        // ADS-03
        [UnityTest]
        public IEnumerator LoadThatNeverFinishes_FailsAfterTimeout() => UniTask.ToCoroutine(async () =>
        {
            ControlledRewarded rewarded = new() { LoadHangs = true };
            Internal.AdsService service = Create(rewarded: rewarded);

            UniTask<EAdsRewardedResult> show = service.ShowRewardedAsync("hint");
            int winner = await UniTask.WhenAny(show.AsUniTask(), UniTask.Delay(TimeSpan.FromSeconds(3), DelayType.Realtime));

            Assert.That(winner, Is.EqualTo(0), "The facade gives up on a load that never finishes.");
            Assert.That(rewarded.ShowCalls, Is.EqualTo(0));
            Assert.That(_rewardedFinished, Has.Count.EqualTo(1));
            Assert.That(_rewardedFinished[0].Result, Is.EqualTo(EAdsRewardedResult.Failed));
        });

        // ADS-03
        [UnityTest]
        public IEnumerator LoadThatFinishesInTime_LeavesNoTimeoutBehind() => UniTask.ToCoroutine(async () =>
        {
            ControlledRewarded rewarded = new();
            Internal.AdsService service = Create(rewarded: rewarded);

            UniTask<EAdsRewardedResult> show = service.ShowRewardedAsync("hint");
            rewarded.FinishLoad();
            rewarded.FinishShow(EAdsRewardedResult.Rewarded);
            Assert.That(await show, Is.EqualTo(EAdsRewardedResult.Rewarded));

            await UniTask.Delay(ShortTimeout + ShortTimeout, DelayType.Realtime);
            LogAssert.NoUnexpectedReceived();
        });

        // ADS-04
        [UnityTest]
        public IEnumerator RemoveAdsBoughtDuringInterstitialLoad_DoesNotShow() => UniTask.ToCoroutine(async () =>
        {
            ControlledInterstitial interstitial = new();
            Internal.AdsService service = Create(interstitial: interstitial);

            UniTask<bool> show = service.ShowInterstitialAsync("level_end");
            service.SetAdsDisabled(true);
            interstitial.FinishLoad();

            Assert.That(await show, Is.False);
            Assert.That(interstitial.ShowCalls, Is.EqualTo(0));
        });

        // ADS-04
        [UnityTest]
        public IEnumerator BeforeSdkInitialization_NothingIsShown() => UniTask.ToCoroutine(async () =>
        {
            ControlledInterstitial interstitial = new() { IsReady = true };
            ControlledRewarded rewarded = new() { IsReady = true };
            Internal.AdsService service = Create(new ControlledInitializer(), interstitial, rewarded);

            bool shown = await service.ShowInterstitialAsync("level_end");
            UniTask<EAdsRewardedResult> reward = service.ShowRewardedAsync("hint");
            rewarded.FinishShow(EAdsRewardedResult.Rewarded);

            Assert.That(shown, Is.False);
            Assert.That(await reward, Is.EqualTo(EAdsRewardedResult.Failed));
            Assert.That(interstitial.ShowCalls + rewarded.ShowCalls, Is.EqualTo(0));
        });

        // ADS-06
        [UnityTest]
        public IEnumerator RemoveAds_KeepsRewardedWithinTheCap() => UniTask.ToCoroutine(async () =>
        {
            ControlledRewarded rewarded = new() { IsReady = true };
            Internal.AdsService service = Create(rewarded: rewarded);
            service.SetRewardedDailyCap("hint", 1);
            service.SetAdsDisabled(true);

            UniTask<EAdsRewardedResult> first = service.ShowRewardedAsync("hint");
            rewarded.FinishShow(EAdsRewardedResult.Rewarded);

            Assert.That(await first, Is.EqualTo(EAdsRewardedResult.Rewarded));
            Assert.That(await service.ShowRewardedAsync("hint"), Is.EqualTo(EAdsRewardedResult.CapReached));
            Assert.That(rewarded.ShowCalls, Is.EqualTo(1));
        });

        // ADS-07
        [UnityTest]
        public IEnumerator ThrowingAdapter_ReportsFailureAndPublishesIt() => UniTask.ToCoroutine(async () =>
        {
            LogAssert.ignoreFailingMessages = true;
            ControlledRewarded rewarded = new() { IsReady = true, ShowThrows = true };
            ControlledInterstitial interstitial = new() { IsReady = true, ShowThrows = true };
            Internal.AdsService service = Create(interstitial: interstitial, rewarded: rewarded);

            EAdsRewardedResult reward = EAdsRewardedResult.Rewarded;
            bool shown = true;
            Assert.DoesNotThrow(() => reward = service.ShowRewardedAsync("hint").GetAwaiter().GetResult());
            Assert.DoesNotThrow(() => shown = service.ShowInterstitialAsync("level_end").GetAwaiter().GetResult());
            await UniTask.Yield();

            Assert.That(reward, Is.EqualTo(EAdsRewardedResult.Failed));
            Assert.That(shown, Is.False);
            Assert.That(_rewardedFinished, Has.Count.EqualTo(1));
            Assert.That(_interstitialFinished, Has.Count.EqualTo(1));
        });

        private Internal.AdsService Create(IAdsInitializer initializer = null, IAdsInterstitial interstitial = null, IAdsRewarded rewarded = null) =>
            new(initializer, null, interstitial, rewarded, _storage,
                _pipe.GetRequiredService<IPublisher<RewardedAdFinishedMessage>>(),
                _pipe.GetRequiredService<IPublisher<InterstitialAdFinishedMessage>>(),
                _pipe.GetRequiredService<IPublisher<AdsDisabledChangedMessage>>(),
                ShortTimeout)
            {
                UtcNow = () => _now,
            };
    }
}
