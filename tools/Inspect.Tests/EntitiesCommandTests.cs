using System.Text.Json;
using FluentAssertions;
using Xunit;

namespace Framework.Inspect.Tests;

public sealed class EntitiesCommandTests : IDisposable
{
    private readonly string _tempDir;

    public EntitiesCommandTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"fw-inspect-entities-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void Entities_FindsViewsComponentsVariantsAndCSharp14Extensions()
    {
        File.WriteAllText(Path.Combine(_tempDir, "PlayerEntity.cs"), """
            namespace Game.Player;

            public interface ILocalPlayer {}
            public interface IRemotePlayer {}

            public sealed class LocalPlayerView : ScopeEntityView, ILocalPlayer
            {
                public void Build(IEntityBuilder builder) => builder.Register<PlayerInput>();
            }

            public sealed class RemotePlayerComponent : IEntityComponent, IRemotePlayer
            {
                public void Register(IEntityBuilder builder) => builder.Register<RemoteInterpolation>();
            }

            public static class PlayerEntityExtensions
            {
                extension(IEntityBuilder builder)
                {
                    public IEntityBuilder AddHealth()
                    {
                        builder.Register<HealthComponent>();
                        return builder;
                    }
                }
            }
            """);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var exitCode = Program.Run(["entities", "--root", _tempDir, "--format", "json"], stdout, stderr);

        exitCode.Should().Be(0);
        stderr.ToString().Should().BeEmpty();

        using var doc = JsonDocument.Parse(stdout.ToString());
        var entities = doc.RootElement.GetProperty("entities").EnumerateArray().ToArray();
        entities.Should().Contain(e =>
            e.GetProperty("name").GetString() == "LocalPlayerView" &&
            e.GetProperty("kind").GetString() == "entity-view" &&
            e.GetProperty("variant").GetString() == "local");
        entities.Should().Contain(e =>
            e.GetProperty("name").GetString() == "RemotePlayerComponent" &&
            e.GetProperty("kind").GetString() == "entity-component" &&
            e.GetProperty("variant").GetString() == "remote");

        var extensions = doc.RootElement.GetProperty("extensions").EnumerateArray().ToArray();
        extensions.Should().Contain(ext =>
            ext.GetProperty("methodName").GetString() == "AddHealth" &&
            ext.GetProperty("isExtensionBlock").GetBoolean());
    }

    [Fact]
    public void Entities_WritesMarkdown()
    {
        File.WriteAllText(Path.Combine(_tempDir, "EnemyView.cs"), """
            public sealed class EnemyView : ScopeEntityView {}
            """);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var exitCode = Program.Run(["entities", "--root", _tempDir, "--format", "md"], stdout, stderr);

        exitCode.Should().Be(0);
        stdout.ToString().Should().Contain("## Entities").And.Contain("EnemyView");
    }
}
