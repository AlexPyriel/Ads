using System;
using GDF.Ads.Installers.VContainer;
using NUnit.Framework;
using VContainer;

namespace GDF.Ads.Tests.VContainer
{
    /// <summary>The installer registers the device clock, or the game's clock when it asks for one.</summary>
    public sealed class AdsClockInstallerTests
    {
        [Test]
        public void Install_RegistersTheDeviceClock_ByDefault()
        {
            using IObjectResolver container = Build(new AdsVContainerInstaller());

            Assert.That(container.Resolve<IAdsClock>(), Is.TypeOf<Internal.SystemAdsClock>());
        }

        [Test]
        public void WithClock_RegistersTheGameClock()
        {
            using IObjectResolver container = Build(new AdsVContainerInstaller().WithClock<GameClock>());

            Assert.That(container.Resolve<IAdsClock>(), Is.TypeOf<GameClock>());
            Assert.That(container.Resolve<IAdsClock>().UtcNow, Is.EqualTo(GameClock.Moment));
        }

        private static IObjectResolver Build(AdsVContainerInstaller installer)
        {
            ContainerBuilder builder = new();
            installer.Install(builder);
            return builder.Build();
        }

        private sealed class GameClock : IAdsClock
        {
            public static readonly DateTime Moment = new(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);

            public DateTime UtcNow => Moment;
        }
    }
}
