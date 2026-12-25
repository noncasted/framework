using System.Text.Json;
using FluentAssertions;
using Xunit;

namespace Framework.Inspect.Tests;

public sealed class NetworkCommandTests : IDisposable
{
    private readonly string _tempDir;

    public NetworkCommandTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"fw-inspect-network-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void Network_FindsMemoryPackablesUnionsPropertiesAndExplicitIds()
    {
        File.WriteAllText(Path.Combine(_tempDir, "Protocol.cs"), """
            namespace Game.Protocol;

            [MemoryPackable]
            [MemoryPackUnion(0, typeof(OneWayMessageFromClient))]
            [MemoryPackUnion(1, typeof(ResponseMessageFromClient))]
            public partial interface IMessageFromClient {}

            [MemoryPackable]
            public partial class OneWayMessageFromClient : IMessageFromClient {}

            [MemoryPackable]
            public partial class ResponseMessageFromClient : IMessageFromClient {}

            public sealed class UnitAsset
            {
                private int _id = 42;
                public NetworkProperty<int> Health { get; }
            }
            """);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var exitCode = Program.Run(["network", "--root", _tempDir, "--format", "json"], stdout, stderr);

        exitCode.Should().Be(0);
        stderr.ToString().Should().BeEmpty();

        using var doc = JsonDocument.Parse(stdout.ToString());
        var messages = doc.RootElement.GetProperty("messages").EnumerateArray().ToArray();
        messages.Should().Contain(m => m.GetProperty("name").GetString() == "OneWayMessageFromClient");
        messages.Should().Contain(m => m.GetProperty("name").GetString() == "ResponseMessageFromClient");

        var unions = doc.RootElement.GetProperty("unions").EnumerateArray().ToArray();
        unions.Should().Contain(u =>
            u.GetProperty("baseType").GetString() == "IMessageFromClient" &&
            u.GetProperty("tag").GetString() == "0" &&
            u.GetProperty("targetType").GetString() == "OneWayMessageFromClient");

        var props = doc.RootElement.GetProperty("properties").EnumerateArray().ToArray();
        props.Should().Contain(p =>
            p.GetProperty("containerType").GetString() == "UnitAsset" &&
            p.GetProperty("memberName").GetString() == "Health");

        var ids = doc.RootElement.GetProperty("explicitIds").EnumerateArray().ToArray();
        ids.Should().Contain(i =>
            i.GetProperty("containerType").GetString() == "UnitAsset" &&
            i.GetProperty("fieldName").GetString() == "_id" &&
            i.GetProperty("initializer").GetString() == "42");
    }

    [Fact]
    public void Network_WritesMarkdown()
    {
        File.WriteAllText(Path.Combine(_tempDir, "Ping.cs"), """
            [MemoryPackable]
            public partial class PingPayload {}
            """);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var exitCode = Program.Run(["network", "--root", _tempDir, "--format", "md"], stdout, stderr);

        exitCode.Should().Be(0);
        stdout.ToString().Should().Contain("## Network Messages").And.Contain("PingPayload");
    }

    [Fact]
    public void Network_HandlesQualifiedGenericArguments()
    {
        File.WriteAllText(Path.Combine(_tempDir, "GenericNet.cs"), """
            namespace Game.Net;

            public sealed class MoveMessage : global::Protocol.OneWayMessage<Protocol.Payload>
            {
                public global::Net.NetworkProperty<Game.State> Position { get; }
            }
            """);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var exitCode = Program.Run(["network", "--root", _tempDir, "--format", "json"], stdout, stderr);

        exitCode.Should().Be(0);
        using var doc = JsonDocument.Parse(stdout.ToString());

        var messages = doc.RootElement.GetProperty("messages").EnumerateArray().ToArray();
        messages.Should().Contain(m =>
            m.GetProperty("name").GetString() == "MoveMessage" &&
            m.GetProperty("kind").GetString() == "message");

        var props = doc.RootElement.GetProperty("properties").EnumerateArray().ToArray();
        props.Should().Contain(p =>
            p.GetProperty("containerType").GetString() == "MoveMessage" &&
            p.GetProperty("memberName").GetString() == "Position");
    }
}
