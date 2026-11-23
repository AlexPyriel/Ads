using System.Threading;
using Cysharp.Threading.Tasks;

namespace GDF.Ads
{
    /// <summary>
    /// Facade over the vendor adapters (<see cref="IAdsInitializer"/>, <see cref="IAdsBanner"/>,
    /// <see cref="IAdsInterstitial"/>, <see cref="IAdsRewarded"/>). Enforces the "ads disabled"
    /// flag (IAP remove-ads) and the daily cap on rewarded videos. Game code calls into this facade
    /// and never into vendor SDKs directly. State is read with queries; outcomes are published as
    /// <see cref="Messages.RewardedAdFinishedMessage"/>, <see cref="Messages.InterstitialAdFinishedMessage"/>
    /// and <see cref="Messages.AdsDisabledChangedMessage"/> through MessagePipe.
    /// </summary>
    public interface IAdsService
    {
        /// <summary>
        /// Whether ads are disabled (IAP removed ads). Governs banners and interstitials only: rewarded videos are
        /// shown on the player's request and stay available within their daily caps.
        /// </summary>
        public bool AdsDisabled { get; }

        /// <summary>Initializes the vendor SDK through the registered <see cref="IAdsInitializer"/>.</summary>
        public UniTask<bool> InitializeAsync(CancellationToken cancellationToken = default);

        /// <summary>Shows the banner (no-op when disabled).</summary>
        public void ShowBanner();

        /// <summary>Hides the banner.</summary>
        public void HideBanner();

        /// <summary>
        /// Shows an interstitial. Returns <see langword="false"/> when disabled, before the SDK is initialized, while
        /// another ad is on screen, when the ad does not load within the load timeout, or when the vendor refused to
        /// serve or threw. Publishes <see cref="Messages.InterstitialAdFinishedMessage"/> with
        /// the same outcome unless the call is cancelled.
        /// </summary>
        public UniTask<bool> ShowInterstitialAsync(string placement, CancellationToken cancellationToken = default);

        /// <summary>
        /// Shows a rewarded video for a placement. Enforces the per-placement daily cap before hitting the vendor; the
        /// remove-ads flag does not apply. Returns <see cref="EAdsRewardedResult.Failed"/> before the SDK is
        /// initialized, while another ad is on screen, when the ad does not load within the load timeout, or when the
        /// adapter throws. A reward counts toward the UTC day on which it arrives. Publishes
        /// <see cref="Messages.RewardedAdFinishedMessage"/> with the returned result unless the call is cancelled.
        /// </summary>
        public UniTask<EAdsRewardedResult> ShowRewardedAsync(string placement, CancellationToken cancellationToken = default);

        /// <summary>Current number of rewarded views for the placement in the active UTC day.</summary>
        public int GetRewardedWatchedToday(string placement);

        /// <summary>Daily cap for a placement (<see cref="int.MaxValue"/> means no cap).</summary>
        public int GetRewardedDailyCap(string placement);

        /// <summary>Sets the daily cap for a placement. Pass <see cref="int.MaxValue"/> to disable the cap.</summary>
        public void SetRewardedDailyCap(string placement, int cap);

        /// <summary>
        /// Flips the global disabled flag (typically called after an IAP "remove ads" grant). Publishes
        /// <see cref="Messages.AdsDisabledChangedMessage"/> only when the value actually changes. The flag is saved
        /// before it applies.
        /// </summary>
        /// <exception cref="System.Exception">The storage could not save the flag; it is unchanged and the call can be retried.</exception>
        public void SetAdsDisabled(bool disabled);
    }
}
