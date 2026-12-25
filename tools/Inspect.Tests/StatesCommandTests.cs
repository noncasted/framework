using System.Text.Json;
using FluentAssertions;
using Xunit;

namespace Framework.Inspect.Tests;

public sealed class StatesCommandTests : IDisposable
{
    private readonly string _tempDir;

    public StatesCommandTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"fw-inspect-states-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void States_FindsStatesMachinesDefinitionsAndTransitions()
    {
        File.WriteAllText(Path.Combine(_tempDir, "MatchStates.cs"), """
            namespace Game.Match;

            public sealed class LobbyState : IState
            {
                private readonly IStateMachine _machine;
                public void Start() => _machine.Enter<PlayingState>();
            }

            public sealed class PlayingState : IState
            {
                public void Finish(IStateMachine machine) => machine.Switch<ResultsState>();
            }

            public static class MatchStateDefs
            {
                public static readonly ObjectStateDefinition Idle = new(Guid.Empty, "Idle");
            }
            """);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var exitCode = Program.Run(["states", "--root", _tempDir, "--format", "json"], stdout, stderr);

        exitCode.Should().Be(0);
        stderr.ToString().Should().BeEmpty();

        using var doc = JsonDocument.Parse(stdout.ToString());
        var states = doc.RootElement.GetProperty("states").EnumerateArray().ToArray();
        states.Should().Contain(s => s.GetProperty("name").GetString() == "LobbyState");
        states.Should().Contain(s => s.GetProperty("name").GetString() == "PlayingState");
        states.Should().Contain(s => s.GetProperty("name").GetString() == "MatchStateDefs.Idle");

        var machines = doc.RootElement.GetProperty("machines").EnumerateArray().ToArray();
        machines.Should().Contain(m => m.GetProperty("name").GetString() == "LobbyState");

        var transitions = doc.RootElement.GetProperty("transitions").EnumerateArray().ToArray();
        transitions.Should().Contain(t =>
            t.GetProperty("fromType").GetString() == "LobbyState" &&
            t.GetProperty("method").GetString() == "Enter" &&
            t.GetProperty("targetState").GetString() == "PlayingState");
        transitions.Should().Contain(t =>
            t.GetProperty("fromType").GetString() == "PlayingState" &&
            t.GetProperty("method").GetString() == "Switch" &&
            t.GetProperty("targetState").GetString() == "ResultsState");
    }

    [Fact]
    public void States_WritesMarkdown()
    {
        File.WriteAllText(Path.Combine(_tempDir, "IdleState.cs"), """
            public sealed class IdleState : IState {}
            """);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var exitCode = Program.Run(["states", "--root", _tempDir, "--format", "md"], stdout, stderr);

        exitCode.Should().Be(0);
        stdout.ToString().Should().Contain("## States").And.Contain("IdleState");
    }

    [Fact]
    public void States_HandlesQualifiedGenericTypesAndDoesNotDuplicateNestedTransitions()
    {
        File.WriteAllText(Path.Combine(_tempDir, "NestedAndGeneric.cs"), """
            namespace Game.Flow;

            public sealed class GenericState : global::Game.Core.IState<Game.Context>
            {
                private readonly global::Game.Core.IStateMachine<Game.Context> _machine;

                public sealed class NestedHelper
                {
                    public void Go(global::Game.Core.IStateMachine<Game.Context> m) => m.Enter<NextState>();
                }
            }
            """);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var exitCode = Program.Run(["states", "--root", _tempDir, "--format", "json"], stdout, stderr);

        exitCode.Should().Be(0);
        using var doc = JsonDocument.Parse(stdout.ToString());

        var states = doc.RootElement.GetProperty("states").EnumerateArray().ToArray();
        states.Should().Contain(s => s.GetProperty("name").GetString() == "GenericState");

        var machines = doc.RootElement.GetProperty("machines").EnumerateArray().ToArray();
        machines.Should().Contain(m => m.GetProperty("name").GetString() == "GenericState");

        var transitions = doc.RootElement.GetProperty("transitions").EnumerateArray().ToArray();
        transitions.Should().HaveCount(1);
        transitions[0].GetProperty("fromType").GetString().Should().Be("NestedHelper");
        transitions[0].GetProperty("targetState").GetString().Should().Be("NextState");
    }
}
