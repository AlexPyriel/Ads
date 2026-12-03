# Changelog

## [5.0.0] - 2026-12-03

Breaking release: the clock is the game's to choose.

### Added

- `IAdsClock` with the device clock `SystemAdsClock`; `WithClock<TClock>()` on the VContainer installer.

### Changed (breaking)

- `AdsService` takes the clock as a constructor argument after the storage.
- Requires `com.gdf.local-data-storage` 6.0.0.

## [4.0.1] - 2026-11-30

Patch release: the 4.0.0 changelog section opens with its summary. No code changes.

### Changed

- The 4.0.0 section of this changelog starts with a one-line summary of that release.
- README install examples point to the patch tags.

## [4.0.0] - 2026-11-30

Breaking release: requires `com.gdf.local-data-storage` 5.0.0 with its `GDF.LocalDataStorage` namespace; the Ads API
does not change.

### Changed (breaking)

- Requires `com.gdf.local-data-storage` 5.0.0, whose namespace is `GDF.LocalDataStorage`. The package's own API does
  not change.

## [3.0.0] - 2026-11-29

Remove-ads no longer blocks rewarded videos: `EAdsRewardedResult.Disabled` is removed. Code that granted the reward on
`Disabled` now gets the normal rewarded flow.

### Changed

- Rewarded videos ignore the remove-ads flag and keep their daily caps.
- `EAdsRewardedResult.Disabled` is removed.
- `SetAdsDisabled` saves before it applies and throws when the save fails.
- `AdsService` takes an optional load timeout (10 s by default); `AdsVContainerInstaller.WithLoadTimeout` sets it.
- The constructor reads the state and writes nothing.
- Depends on `com.gdf.local-data-storage >= 4.0.0`.

### Fixed

- A remove-ads purchase whose save failed is no longer lost on retry.
- Parallel rewarded calls no longer exceed the daily cap; a reward arriving after midnight counts for the new day.
- A load that never finishes fails the attempt after the load timeout; the README adapter example removes its handlers.
- No ad is shown after remove-ads is bought during the load, or before the SDK initializer reports ready.
- An adapter exception returns a failure and publishes it.

## [2.0.0] - 2026-11-06

Breaking release. Outcomes are published as MessagePipe messages instead of C# events.

### Changed

- `AdsService` is `public sealed`; its constructor takes the three message publishers after the storage.
- Depends on `com.gdf.local-data-storage >= 3.0.0` and `com.cysharp.messagepipe >= 1.8.2`.

### Added

- `RewardedAdFinishedMessage` (`Placement`, `Result`), published once per `ShowRewardedAsync` call with any outcome.
- `InterstitialAdFinishedMessage` (`Placement`, `Shown`), published once per `ShowInterstitialAsync` call.
- `AdsDisabledChangedMessage` (`Disabled`), published when the remove-ads flag flips.

### Removed

- `IAdsService.AdsDisabledChanged` and `IAdsService.RewardedWatched` events.
- Zenject installer (`AdsZenjectInstaller`) and Reflex installer (`AdsReflexInstaller`). The README section
  "Using with Zenject / Reflex" shows the replacement bindings.

### Migration

1. Register MessagePipe once in the root scope: `builder.RegisterMessagePipe();`.
2. Replace `RewardedWatched += placement => ...` with a subscription to `RewardedAdFinishedMessage` filtered on
   `Result == EAdsRewardedResult.Rewarded`.
3. Replace `AdsDisabledChanged += disabled => ...` with a subscription to `AdsDisabledChangedMessage`.

## [1.0.1] - 2026-11-02

### Changed

- **Breaking:** root namespace renamed from `Ads` to `GDF.Ads`. Consumers must update
  `using Ads;` → `using GDF.Ads;` (and installer sub-namespaces similarly). The rename removes a
  potential conflict with Unity's built-in `UnityEngine.Advertisements` namespace and aligns with
  the GDF.* namespace discipline across the library family.

### Fixed

- VContainer installer compilation: added missing `using VContainer.Unity;` so `IInstaller`
  (which lives in `VContainer.Unity`, not `VContainer`) resolves. Without this fix the
  installer assembly failed with `CS0246`.

## [1.0.0] - 2026-11-02

Initial public release.

- Vendor-agnostic interfaces: `IAdsInitializer`, `IAdsBanner`, `IAdsInterstitial`, `IAdsRewarded`.
- `IAdsService` facade: `InitializeAsync`, `ShowBanner` / `HideBanner`, `ShowInterstitialAsync`, `ShowRewardedAsync`, cap management, remove-ads flag.
- Events: `AdsDisabledChanged(bool)`, `RewardedWatched(string placement)`.
- Enforces per-placement daily caps on rewarded videos (UTC day roll-over resets counters).
- IAP-driven remove-ads flag (`SetAdsDisabled`) persisted through `com.gdf.local-data-storage`.
- `EAdsRewardedResult`: `Rewarded`, `Skipped`, `Failed`, `CapReached`, `Disabled`.
- Non-vendor by design: no AppLovin / IronSource / UnityAds SDK is pulled; adapters live in the host project.
- DI installers for VContainer, Zenject and Reflex with fluent / override hooks for optional vendor adapters (banner-less games stay valid).
- EditMode tests cover disabled-flag gating, daily cap, rewarded-event firing and counter persistence.
