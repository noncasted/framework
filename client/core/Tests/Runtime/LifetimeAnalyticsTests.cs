#if UNITY_EDITOR
using System.Runtime.CompilerServices;
using NUnit.Framework;

namespace Internal.Tests;

public class LifetimeAnalyticsTests
{
    [Test]
    public void CreatedEvent_OwnerResolvesToCaller_NotTrackerInfrastructure()
    {
        var wasEnabled = LifetimeAnalytics.IsEnabled;
        Lifetime lifetime = null;

        try
        {
            LifetimeAnalytics.SetEnabled(true);
            LifetimeAnalytics.ClearQueue();

            lifetime = CreateTrackedLifetime();

            var found = false;
            LifetimeEvent created = default;

            while (LifetimeAnalytics.TryDequeue(out var lifetimeEvent))
            {
                if (lifetimeEvent.Kind == LifetimeEventKind.Created && lifetimeEvent.Id == lifetime.TrackingId)
                {
                    created = lifetimeEvent;
                    found = true;
                    break;
                }
            }

            Assert.IsTrue(found, "Created event was not enqueued");
            Assert.AreEqual($"{nameof(LifetimeAnalyticsTests)}:{nameof(CreateTrackedLifetime)}", created.Owner);
        }
        finally
        {
            lifetime?.Terminate();
            LifetimeAnalytics.ClearQueue();
            LifetimeAnalytics.SetEnabled(wasEnabled);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Lifetime CreateTrackedLifetime()
    {
        return new Lifetime();
    }
}
#endif
