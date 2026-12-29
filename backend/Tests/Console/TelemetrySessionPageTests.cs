using BlazorBlueprint.Components;
using Console;
using Console.Infrastructure.ClientTelemetry;
using Framework.Tests.ClientTelemetry;
using Game.ClientTelemetry;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using TelemetryStartupPage = Console.Infrastructure.ClientTelemetry.TelemetryStartupPage;
using static Framework.Tests.ClientTelemetry.TelemetryConsoleSamples;

namespace Framework.Tests.Console;

public class TelemetrySessionPageTests
{
    [Fact]
    public async Task ErrorGroupSwitch_DiscardsAnOldResponseBeforeReadingItsExample()
    {
        var reader = Substitute.For<IClientTelemetryReader>();
        var stale = new TaskCompletionSource<TelemetryGlobalErrorGroup?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = Guid.NewGuid();
        reader.GetErrorGroup("previous").Returns(stale.Task);
        reader.GetErrorGroup("current").Returns(Group("current", 1, DateTime.UnixEpoch));
        await using var services = new ServiceCollection()
            .AddBlazorBlueprintComponents()
            .AddSingleton(Substitute.For<IConsoleNavigation>())
            .AddSingleton(reader)
            .BuildServiceProvider();
        using var renderer = new ClickingRenderer(services);

        const string parameter = nameof(TelemetryErrorGroupPage.Fingerprint);
        var initial = renderer.RenderPage(typeof(TelemetryErrorGroupPage), new() { [parameter] = "previous" });
        var next = renderer.SetPageParameters(new() { [parameter] = "current" });
        stale.SetResult(Group("previous", 1, DateTime.UnixEpoch, session));
        await Task.WhenAll(initial, next).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        await reader.Received(1).GetErrorGroup("current");
        await reader.DidNotReceive().GetErrors(session, Arg.Any<long>(), Arg.Any<int>());
    }

    [Fact]
    public async Task ANewStartupWithTheSameTimestamp_ReadsItsOwnSpans()
    {
        var reader = Substitute.For<IClientTelemetryReader>();
        var first = Startup(new TelemetryDevice(), DateTime.UnixEpoch, 1, true);
        var second = first with { Id = Guid.NewGuid() };
        reader.GetStartup(first.Id).Returns(first);
        reader.GetStartup(second.Id).Returns(second);
        reader.GetStartupSpans(Arg.Any<Guid>()).Returns([]);
        reader.GetSessions(Arg.Any<TelemetrySessionFilter>()).Returns([]);
        await using var services = new ServiceCollection()
            .AddBlazorBlueprintComponents()
            .AddSingleton(Substitute.For<IConsoleNavigation>())
            .AddSingleton(reader)
            .BuildServiceProvider();
        using var renderer = new ClickingRenderer(services);

        await renderer.RenderPage(typeof(TelemetryStartupPage), new() { [nameof(TelemetryStartupPage.Id)] = first.Id });
        await renderer.SetPageParameters(new() { [nameof(TelemetryStartupPage.Id)] = second.Id });
        await reader.Received(1).GetStartupSpans(second.Id);
    }

    // The links to the previous and the next session go to the same route: the router keeps the component and sets the new Id.
    [Fact]
    public async Task ANewId_ReadsTheOtherSession()
    {
        var reader = new FakeTelemetryReader();
        var first = SessionOf(TelemetrySessionStatus.Live);
        var second = SessionOf(TelemetrySessionStatus.Live);
        reader.Set(first);
        reader.Set(second);

        await using var services = new ServiceCollection()
            .AddBlazorBlueprintComponents()
            .AddSingleton(Substitute.For<IConsoleNavigation>())
            .AddSingleton<IClientTelemetryReader>(reader)
            .BuildServiceProvider();
        using var renderer = new ClickingRenderer(services);

        await renderer.RenderPage(typeof(TelemetrySessionPage), new() { [nameof(TelemetrySessionPage.Id)] = first.Id });
        await renderer.SetPageParameters(new() { [nameof(TelemetrySessionPage.Id)] = second.Id });

        // The render of new parameters waits for their reads.
        Assert.Contains(second.Id, reader.ErrorReads);
    }
}
