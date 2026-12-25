using System.Text.Json;
using FluentAssertions;
using Xunit;

namespace Framework.Inspect.Tests;

public sealed class SymbolsCommandTests : IDisposable
{
    private readonly string _tempDir;

    public SymbolsCommandTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"fw-inspect-symbols-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void Symbols_LookupFiltersByQueryAndKind()
    {
        File.WriteAllText(Path.Combine(_tempDir, "Sample.cs"), """
            namespace Game.Sample;

            public interface IWeaponService {}

            public sealed class WeaponController : IWeaponService
            {
                public void FireWeapon() {}
            }
            """);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var exitCode = Program.Run(
            ["symbols", "--root", _tempDir, "--query", "weapon", "--kind", "class"],
            stdout,
            stderr);

        exitCode.Should().Be(0);
        using var doc = JsonDocument.Parse(stdout.ToString());
        var symbols = doc.RootElement.GetProperty("symbols").EnumerateArray().ToArray();
        symbols.Should().HaveCount(1);
        symbols[0].GetProperty("name").GetString().Should().Be("WeaponController");
        symbols[0].GetProperty("kind").GetString().Should().Be("class");
    }

    [Fact]
    public void Symbols_AuditAllFindsAddComponentIsLocalAndSwitchWithExactLines()
    {
        File.WriteAllText(Path.Combine(_tempDir, "Smells.cs"), """
            namespace Game.Smells;

            public sealed class SmellyView
            {
                public bool IsLocal { get; }

                public int Run(int kind, dynamic go)
                {
                    go.AddComponent<SmellyView>();
                    if (IsLocal)
                    {
                        switch (kind)
                        {
                            case 1: return 1;
                            default: return 0;
                        }
                    }

                    return kind switch { 1 => 10, _ => 0 };
                }
            }
            """);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var exitCode = Program.Run(
            ["symbols", "--root", _tempDir, "--audit", "all", "--format", "json"],
            stdout,
            stderr);

        exitCode.Should().Be(0);
        stderr.ToString().Should().BeEmpty();

        using var doc = JsonDocument.Parse(stdout.ToString());
        var findings = doc.RootElement.GetProperty("findings").EnumerateArray().ToArray();

        findings.Should().Contain(f => f.GetProperty("rule").GetString() == "add-component" && f.GetProperty("line").GetInt32() == 9);
        findings.Should().Contain(f => f.GetProperty("rule").GetString() == "is-local" && f.GetProperty("line").GetInt32() == 10);
        findings.Should().Contain(f => f.GetProperty("rule").GetString() == "switch" && f.GetProperty("line").GetInt32() == 12);
        findings.Should().Contain(f => f.GetProperty("rule").GetString() == "switch" && f.GetProperty("line").GetInt32() == 19);
    }

    [Fact]
    public void Symbols_IsLocalAuditIgnoresBodyReferencesOutsideBranchCondition()
    {
        File.WriteAllText(Path.Combine(_tempDir, "BodyRef.cs"), """
            namespace Game.Ownership;

            public sealed class Reporter
            {
                public bool IsLocal { get; }
                public bool IsHost { get; }

                public int Check(bool enabled)
                {
                    if (enabled)
                    {
                        _ = IsLocal;
                        return IsHost ? 1 : 0;
                    }

                    return 0;
                }
            }
            """);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var exitCode = Program.Run(
            ["symbols", "--root", _tempDir, "--audit", "is-local", "--format", "json"],
            stdout,
            stderr);

        exitCode.Should().Be(0);
        using var doc = JsonDocument.Parse(stdout.ToString());
        var findings = doc.RootElement.GetProperty("findings").EnumerateArray().ToArray();
        findings.Should().HaveCount(1);
        findings[0].GetProperty("symbol").GetString().Should().Be("IsHost");
        findings[0].GetProperty("line").GetInt32().Should().Be(13);
    }

    [Fact]
    public void Symbols_InvalidFlagOrAudit_ReturnsNonZero()
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        Program.Run(["symbols", "--root", _tempDir, "--audit", "bogus"], stdout, stderr).Should().NotBe(0);
        stderr.ToString().Should().Contain("Invalid audit");

        using var stderr2 = new StringWriter();
        Program.Run(["symbols", "--root", _tempDir, "--nope"], stdout, stderr2).Should().NotBe(0);
        stderr2.ToString().Should().Contain("Unknown flag");
    }
}
