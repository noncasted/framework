using System.Text.Json;
using FluentAssertions;
using Xunit;

namespace Framework.Inspect.Tests;

public sealed class ScopesCommandTests : IDisposable
{
    private readonly string _tempDir;

    public ScopesCommandTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"fw-inspect-scopes-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void Scopes_FindsExtensionBlocksClassicExtensionsSetupsAndGeneratedManifests()
    {
        File.WriteAllText(Path.Combine(_tempDir, "AudioExtensions.cs"), """
            namespace Game.Audio;
            public static class AudioExtensions
            {
                extension(IScopeBuilder builder)
                {
                    public IScopeBuilder AddAudio(AudioOptions options)
                    {
                        builder.Register<AudioService>();
                        return builder;
                    }
                }

                public static IScopeBuilder AddLegacyAudio(this IScopeBuilder builder)
                {
                    builder.Register<LegacyAudio>();
                    return builder;
                }
            }
            """);

        File.WriteAllText(Path.Combine(_tempDir, "GameplayScopeSetup.cs"), """
            namespace Game.Gameplay;
            public sealed class GameplayScopeSetup : IScopeSetup
            {
                public void Setup(IScopeBuilder builder)
                {
                    builder.AddAudio(null!);
                    builder.Register<MatchService>();
                }
            }
            """);

        File.WriteAllText(Path.Combine(_tempDir, "ContainerGraph.g.cs"), """
            [assembly: ContainerManifest("GameplayScope", "MatchService")]
            namespace Generated;
            public static class ContainerGraph
            {
                public static void RegisterAll(IScopeBuilder builder)
                {
                    builder.Register<GeneratedService>();
                }
            }
            """);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var exitCode = Program.Run(["scopes", "--root", _tempDir, "--format", "json"], stdout, stderr);

        exitCode.Should().Be(0);
        stderr.ToString().Should().BeEmpty();

        using var doc = JsonDocument.Parse(stdout.ToString());
        var scopes = doc.RootElement.GetProperty("scopes").EnumerateArray().ToArray();
        scopes.Should().Contain(s =>
            s.GetProperty("name").GetString() == "AudioExtensions.AddAudio" &&
            s.GetProperty("kind").GetString() == "scope-extension-block");
        scopes.Should().Contain(s =>
            s.GetProperty("name").GetString() == "AudioExtensions.AddLegacyAudio" &&
            s.GetProperty("kind").GetString() == "scope-extension");
        scopes.Should().Contain(s =>
            s.GetProperty("name").GetString() == "GameplayScopeSetup" &&
            s.GetProperty("kind").GetString() == "scope-setup");

        var manifests = doc.RootElement.GetProperty("manifests").EnumerateArray().ToArray();
        manifests.Should().Contain(m => m.GetProperty("name").GetString() == "GameplayScope");
        manifests.Should().Contain(m => m.GetProperty("name").GetString() == "ContainerGraph");
    }

    [Fact]
    public void Scopes_WritesMarkdownTable()
    {
        File.WriteAllText(Path.Combine(_tempDir, "RootScope.cs"), """
            public sealed class RootScope : IScopeSetup
            {
                public void Configure(IScopeBuilder builder) => builder.Register<Clock>();
            }
            """);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var exitCode = Program.Run(["scopes", "--root", _tempDir, "--format", "md"], stdout, stderr);

        exitCode.Should().Be(0);
        var output = stdout.ToString();
        output.Should().Contain("## Scopes");
        output.Should().Contain("| RootScope |");
    }

    [Fact]
    public void InvalidCommandOrMissingRoot_ReturnsNonZero()
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        Program.Run(["unknown-cmd"], stdout, stderr).Should().NotBe(0);
        stderr.ToString().Should().Contain("Unknown command");

        using var stderr2 = new StringWriter();
        Program.Run(["scopes", "--root", Path.Combine(_tempDir, "does-not-exist")], stdout, stderr2).Should().NotBe(0);
        stderr2.ToString().Should().Contain("does not exist");
    }
}
