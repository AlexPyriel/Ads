using GDF.Ads.Messages;
using GDF.LocalDataStorage;
using MessagePipe;
using VContainer;
using VContainer.Unity;

namespace GDF.Ads.Installers.VContainer
{
    /// <summary>
    /// Registers <see cref="IAdsService"/> in a VContainer scope. Vendor adapters
    /// (<see cref="IAdsInitializer"/>, <see cref="IAdsBanner"/>, <see cref="IAdsInterstitial"/>,
    /// <see cref="IAdsRewarded"/>) are supplied through fluent methods — any subset is accepted,
    /// missing adapters disable that channel (banner-less games stay valid).
    /// </summary>
    public sealed class AdsVContainerInstaller : IInstaller
    {
        private IAdsInitializer _initializer;
        private IAdsBanner _banner;
        private IAdsInterstitial _interstitial;
        private IAdsRewarded _rewarded;
        private System.TimeSpan? _loadTimeout;
        private System.Action<IContainerBuilder> _registerClock = RegisterDeviceClock;

        /// <summary>Sets the vendor SDK initializer.</summary>
        /// <param name="initializer">Adapter instance.</param>
        /// <returns>This installer, for chaining.</returns>
        public AdsVContainerInstaller WithInitializer(IAdsInitializer initializer) { _initializer = initializer; return this; }
        /// <summary>Sets the banner adapter.</summary>
        /// <param name="banner">Adapter instance.</param>
        /// <returns>This installer, for chaining.</returns>
        public AdsVContainerInstaller WithBanner(IAdsBanner banner) { _banner = banner; return this; }
        /// <summary>Sets the interstitial adapter.</summary>
        /// <param name="interstitial">Adapter instance.</param>
        /// <returns>This installer, for chaining.</returns>
        public AdsVContainerInstaller WithInterstitial(IAdsInterstitial interstitial) { _interstitial = interstitial; return this; }
        /// <summary>Sets the rewarded-video adapter.</summary>
        /// <param name="rewarded">Adapter instance.</param>
        /// <returns>This installer, for chaining.</returns>
        public AdsVContainerInstaller WithRewarded(IAdsRewarded rewarded) { _rewarded = rewarded; return this; }

        /// <summary>Sets how long an attempt waits for an ad to load before it fails (10 s by default).</summary>
        /// <param name="loadTimeout">Positive duration.</param>
        /// <returns>This installer, for chaining.</returns>
        public AdsVContainerInstaller WithLoadTimeout(System.TimeSpan loadTimeout) { _loadTimeout = loadTimeout; return this; }

        /// <summary>
        /// Uses the game's clock for the daily caps instead of the device clock. The container creates
        /// <typeparamref name="TClock"/>, so it can take services of the game, such as a clock that never goes back.
        /// </summary>
        /// <typeparam name="TClock">The game's clock.</typeparam>
        public AdsVContainerInstaller WithClock<TClock>()
            where TClock : class, IAdsClock
        {
            _registerClock = builder => builder.Register<TClock>(Lifetime.Singleton).As<IAdsClock>();
            return this;
        }

        /// <inheritdoc />
        public void Install(IContainerBuilder builder)
        {
            _registerClock(builder);
            builder.Register(resolver => new Internal.AdsService(
                    _initializer,
                    _banner,
                    _interstitial,
                    _rewarded,
                    resolver.Resolve<ILocalDataStorage>(),
                    resolver.Resolve<IAdsClock>(),
                    resolver.Resolve<IPublisher<RewardedAdFinishedMessage>>(),
                    resolver.Resolve<IPublisher<InterstitialAdFinishedMessage>>(),
                    resolver.Resolve<IPublisher<AdsDisabledChangedMessage>>(),
                    _loadTimeout),
                Lifetime.Singleton)
                .As<IAdsService>();
        }

        private static void RegisterDeviceClock(IContainerBuilder builder) =>
            builder.Register<Internal.SystemAdsClock>(Lifetime.Singleton).As<IAdsClock>();
    }
}
