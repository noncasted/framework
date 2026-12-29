using System.Net;
using System.Reflection;
using BlazorBlueprint.Components;
using Cluster.Discovery;
using Console;
using Console.Common;
using Console.Infrastructure.BackendTraces;
using Console.Infrastructure.ClientTelemetry;
using Console.Infrastructure.Debug;
using FluentAssertions;
using Framework.Tests.ClientTelemetry;
using Game.ClientTelemetry;
using Infrastructure.State;
using Internal;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shared;
using Xunit;

namespace Framework.Tests.Console;

public class AuditRegressionConsoleTests
{
    [Fact]
    public void ServiceHealthRules_OfRole_StaleBeatsWarningAndHealthy()
    {
        var now = DateTime.UtcNow;
        var healthy = new ServiceOverview { Id = Guid.NewGuid(), Tag = new ServiceTag("meta"), UpdateTime = now };
        var warning = new ServiceOverview { Id = Guid.NewGuid(), Tag = new ServiceTag("meta"), UpdateTime = now - TimeSpan.FromSeconds(30) };
        var stale = new ServiceOverview { Id = Guid.NewGuid(), Tag = new ServiceTag("meta"), UpdateTime = now - TimeSpan.FromSeconds(90) };

        ServiceHealthRules.OfRole([healthy, warning, stale], now).Should().Be(ServiceHealth.Stale);
        ServiceHealthRules.OfRole([stale], now).Should().Be(ServiceHealth.Stale);
        ServiceHealthRules.OfRole([healthy, warning], now).Should().Be(ServiceHealth.Warning);
        ServiceHealthRules.OfRole([healthy], now).Should().Be(ServiceHealth.Healthy);
    }

    [Fact]
    public void TelemetryValueFormat_Time_Above24Hours_DoesNotWrap()
    {
        var twentyFiveHours = (long)TimeSpan.FromHours(25).Add(TimeSpan.FromMinutes(3)).Add(TimeSpan.FromSeconds(4)).TotalMilliseconds;
        TelemetryValueFormat.Time(twentyFiveHours).Should().Be("25:03:04");
        TelemetryValueFormat.Duration(TimeSpan.FromHours(48)).Should().Be("48:00:00");
    }

    [Fact]
    public async Task TelemetryRefreshLoop_LateRefreshAfterTermination_DoesNotOverwriteError()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var redraws = 0;

        var loop = new TelemetryRefreshLoop(
            async () =>
            {
                entered.TrySetResult();
                await release.Task;
                throw new InvalidOperationException("late error");
            },
            () => true,
            () =>
            {
                redraws++;
                return Task.CompletedTask;
            },
            TimeSpan.FromMilliseconds(10));

        var run = new Lifetime();
        var refreshing = loop.Refresh(run);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        run.Terminate();
        release.TrySetResult();
        await refreshing;

        loop.Error.Should().BeNull();
        redraws.Should().Be(0);
    }

    [Fact]
    public async Task BackendTraceHttp_204NoContent_ReturnsFailed()
    {
        using var client = new HttpClient(new StubHandler(HttpStatusCode.NoContent)) { BaseAddress = new Uri("http://localhost/") };
        var store = new BackendTraceStore("TestStore", "missing");

        var result = await BackendTraceHttp.Read(
            client,
            "trace/1",
            "trace-1",
            store,
            _ => throw new InvalidOperationException("parser must not be called for 204"),
            NullLogger.Instance,
            TestContext.Current.CancellationToken);

        result.Should().BeOfType<BackendTraceResult.Failed>();
    }

    [Theory]
    [InlineData(GrainKeyType.String, "second+config", null)]
    [InlineData(GrainKeyType.IntegerAndString, "42+one+two", "one+two")]
    [InlineData(GrainKeyType.GuidAndString, "e1960186-a330-46cf-ae86-d1af735d94cd+two", "two")]
    public async Task StateExplorer_TwoStatesSharingTable_LoadsSelectedByName(GrainKeyType type, string key, string? extension)
    {
        var registry = Substitute.For<IGrainStatesRegistry>();
        registry.All.Returns([
            new GrainStateInfo { TableName = "configs", KeyType = GrainKeyType.String, Type = typeof(object), Name = "first_config" },
            new GrainStateInfo { TableName = "configs", KeyType = type, Type = typeof(object), Name = "second_config" }
        ]);

        StateIdentity? requested = null;
        var storage = Substitute.For<IStateStorage>();
        storage.Registry.Returns(registry);
        storage.ReadRawJson(Arg.Do<StateIdentity>(id => requested = id)).Returns("{}");

        var services = new ServiceCollection();
        services.AddBlazorBlueprintComponents();
        services.AddSingleton(storage);
        services.AddSingleton(Substitute.For<IClipboard>());
        services.AddSingleton(Substitute.For<IConsoleNavigation>());
        await using var provider = services.BuildServiceProvider();
        using var renderer = new ClickingRenderer(provider);

        var page = await renderer.RenderPage(typeof(StateExplorer), new());
        page.GetType().GetField("_selectedName", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(page, "second_config");
        page.GetType().GetField("_selectedTable", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(page, "configs");
        page.GetType().GetField("_grainKey", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(page, key);

        await renderer.Handle(page, "Load");

        requested.Should().NotBeNull();
        requested!.Type.Should().Be("second_config");
        requested.TableName.Should().Be("configs");
        requested.Extension.Should().Be(extension);
        requested.Key.ToString().Should().Be(extension == null ? key : key.Split('+')[0]);
    }

    private sealed class StubHandler(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(status));
        }
    }
}
