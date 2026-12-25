using System.Text.Json;
using FluentAssertions;
using Xunit;

namespace Framework.Inspect.Tests;

public sealed class DepsCommandTests : IDisposable
{
    private readonly string _tempDir;

    public DepsCommandTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"fw-inspect-deps-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void Deps_DetectsEdgesAndP14Inversions()
    {
        var commonDir = Path.Combine(_tempDir, "Common");
        var combatDir = Path.Combine(_tempDir, "Combat");
        var audioDir = Path.Combine(_tempDir, "Audio");
        Directory.CreateDirectory(commonDir);
        Directory.CreateDirectory(combatDir);
        Directory.CreateDirectory(audioDir);

        File.WriteAllText(Path.Combine(commonDir, "Helper.cs"), """
            using Game.Combat;
            namespace Game.Common;
            public sealed class Helper { public AttackAction? Last { get; } }
            """);

        File.WriteAllText(Path.Combine(combatDir, "AttackAction.cs"), """
            using Game.Audio;
            namespace Game.Combat;
            public sealed class AttackAction { public SoundCue? Cue { get; } }
            """);

        File.WriteAllText(Path.Combine(audioDir, "SoundCue.cs"), """
            namespace Game.Audio;
            public sealed class SoundCue {}
            """);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var exitCode = Program.Run(
            ["deps", "--root", _tempDir, "--feature-root", _tempDir, "--format", "json"],
            stdout,
            stderr);

        exitCode.Should().Be(0);
        stderr.ToString().Should().BeEmpty();

        using var doc = JsonDocument.Parse(stdout.ToString());
        var edges = doc.RootElement.GetProperty("edges").EnumerateArray().ToArray();
        edges.Should().Contain(e => e.GetProperty("from").GetString() == "Common" && e.GetProperty("to").GetString() == "Combat");
        edges.Should().Contain(e => e.GetProperty("from").GetString() == "Combat" && e.GetProperty("to").GetString() == "Audio");

        var inversions = doc.RootElement.GetProperty("inversions").EnumerateArray().ToArray();
        inversions.Should().Contain(i =>
            i.GetProperty("from").GetString() == "Common" &&
            i.GetProperty("to").GetString() == "Combat" &&
            i.GetProperty("reason").GetString()!.Contains("utility"));
        inversions.Should().Contain(i =>
            i.GetProperty("from").GetString() == "Combat" &&
            i.GetProperty("to").GetString() == "Audio" &&
            i.GetProperty("reason").GetString()!.Contains("sibling"));
    }

    [Fact]
    public void Deps_WritesMarkdownAndSkipsTestsByDefault()
    {
        var featureDir = Path.Combine(_tempDir, "FeatureA");
        var testsDir = Path.Combine(_tempDir, "Tests");
        Directory.CreateDirectory(featureDir);
        Directory.CreateDirectory(testsDir);

        File.WriteAllText(Path.Combine(featureDir, "Alpha.cs"), "namespace A; public class Alpha {}");
        File.WriteAllText(Path.Combine(testsDir, "AlphaTests.cs"), "using A; namespace T; public class AlphaTests { Alpha? _a; }");

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var exitCode = Program.Run(["deps", "--root", _tempDir, "--format", "md"], stdout, stderr);

        exitCode.Should().Be(0);
        stdout.ToString().Should().Contain("## Dependencies");
        stdout.ToString().Should().NotContain("Tests");
    }
}
