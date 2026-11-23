using System.Threading;
using Cysharp.Threading.Tasks;

namespace GDF.Ads.Tests.EditMode.Fakes
{
    /// <summary>SDK initializer that reports success when the test calls the facade's <c>InitializeAsync</c>.</summary>
    internal sealed class ControlledInitializer : IAdsInitializer
    {
        public bool IsReady { get; private set; }

        public UniTask<bool> InitializeAsync(CancellationToken cancellationToken = default)
        {
            IsReady = true;
            return UniTask.FromResult(true);
        }
    }
}
