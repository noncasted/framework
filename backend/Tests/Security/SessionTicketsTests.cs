using System.Buffers.Text;
using Common.Network;
using FluentAssertions;
using Framework.Tests.Session;
using Xunit;

namespace Framework.Tests.Security;

// The tickets of the game gateway - HMAC-SHA256 "v1.payload.mac", 60 s, one use.
public class SessionTicketsTests
{
    [Fact]
    public void Issued_VerifiesWithItsUserAndSession()
    {
        var tickets = TestTickets.Create(new ManualTimeProvider());
        var userId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();

        var result = tickets.Verify(tickets.Issue(userId, sessionId));

        result.Check.Should().Be(SessionTicketCheck.Ok);
        result.Ticket.UserId.Should().Be(userId);
        result.Ticket.SessionId.Should().Be(sessionId);
    }

    [Fact]
    public void Format_IsVersionPayloadMac()
    {
        var ticket = TestTickets.Create().Issue(Guid.NewGuid(), Guid.NewGuid());
        var parts = ticket.Split('.');

        parts.Should().HaveCount(3);
        parts[0].Should().Be("v1");
        Base64Url.DecodeFromChars(parts[1]).Should().HaveCount(56);
        Base64Url.DecodeFromChars(parts[2]).Should().HaveCount(32);
    }

    [Fact]
    public void SecondUse_IsReplayed()
    {
        var tickets = TestTickets.Create(new ManualTimeProvider());
        var ticket = tickets.Issue(Guid.NewGuid(), Guid.NewGuid());

        tickets.Verify(ticket).Check.Should().Be(SessionTicketCheck.Ok);
        tickets.Verify(ticket).Check.Should().Be(SessionTicketCheck.Replayed);
    }

    [Fact]
    public void Expired_IsRefused_JustBeforeExpiry_IsAccepted()
    {
        var time = new ManualTimeProvider();
        var tickets = TestTickets.Create(time);
        var early = tickets.Issue(Guid.NewGuid(), Guid.NewGuid());
        var late = tickets.Issue(Guid.NewGuid(), Guid.NewGuid());

        time.Advance(SessionTickets.Lifetime - TimeSpan.FromSeconds(1));
        tickets.Verify(early).Check.Should().Be(SessionTicketCheck.Ok);

        time.Advance(TimeSpan.FromSeconds(1));
        tickets.Verify(late).Check.Should().Be(SessionTicketCheck.Expired);
    }

    [Fact]
    public void SignedWithAnotherKey_IsInvalid()
    {
        var other = new SessionTickets(new SessionTicketKey(new byte[32]), TimeProvider.System);
        var ticket = other.Issue(Guid.NewGuid(), Guid.NewGuid());

        TestTickets.Create().Verify(ticket).Check.Should().Be(SessionTicketCheck.Invalid);
    }

    // Another user or session written into a valid ticket: the mac no longer matches.
    [Fact]
    public void TamperedPayload_IsInvalid()
    {
        var tickets = TestTickets.Create();
        var parts = tickets.Issue(Guid.NewGuid(), Guid.NewGuid()).Split('.');
        var payload = Base64Url.DecodeFromChars(parts[1]);

        Guid.NewGuid().TryWriteBytes(payload.AsSpan(0, 16));
        var forged = $"{parts[0]}.{Base64Url.EncodeToString(payload)}.{parts[2]}";

        tickets.Verify(forged).Check.Should().Be(SessionTicketCheck.Invalid);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("v1")]
    [InlineData("v1.")]
    [InlineData("v1..")]
    [InlineData("v1...")]
    [InlineData("v2.AAAA.AAAA")]
    [InlineData("V1.AAAA.AAAA")]
    [InlineData("v1.not base64.AAAA")]
    [InlineData("v1.not-base64!.not-base64!")]
    [InlineData("v1.AAAA.AAAA")]
    [InlineData("v1.AAAA.AAAA.AAAA")]
    [InlineData("v1.AAAA+BBB.CCCC/DDD")]
    [InlineData("v1.AAAA=.BBBB=")]
    public void Malformed_IsInvalid(string? ticket)
    {
        TestTickets.Create().Verify(ticket!).Check.Should().Be(SessionTicketCheck.Invalid);
    }

    [Fact]
    public void MutatedValidTicket_ExtraSeparatorsEmptyOrMissingFieldsWhitespaceOrMalformedBase64_IsInvalid()
    {
        var tickets = TestTickets.Create(new ManualTimeProvider());
        var userId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        var valid = tickets.Issue(userId, sessionId);
        var parts = valid.Split('.');
        var version = parts[0];
        var payload = parts[1];
        var mac = parts[2];

        var tamperedMac = mac[..^1] + (mac[^1] == 'A' ? 'B' : 'A');

        string[] invalidVariants =
        [
            // Extra '.' separators
            valid + ".",
            valid + ".extra",
            "." + valid,
            $"{version}..{payload}.{mac}",
            $"{version}.{payload}..{mac}",
            $"{valid}.a.b",

            // Empty fields
            $".{payload}.{mac}",
            $"{version}..{mac}",
            $"{version}.{payload}.",

            // Missing fields
            $"{version}.{payload}",
            $"{payload}.{mac}",

            // Whitespace
            " " + valid,
            valid + " ",
            "\t" + valid,
            valid + "\n",
            $"{version}. {payload}.{mac}",
            $"{version}.{payload} .{mac}",
            $"{version}.{payload}. {mac}",

            // Version mismatch / casing
            $"V1.{payload}.{mac}",
            $"v2.{payload}.{mac}",

            // Malformed base64url / wrong length / tampered MAC
            $"{version}.{payload[..^1]}.{mac}",
            $"{version}.{payload}.{mac[..^1]}",
            $"{version}.{payload}==.{mac}",
            $"{version}.{payload}.{mac}=",
            $"{version}.{payload.Replace(payload[0], '!')}.{mac}",
            $"{version}.{payload}.{mac.Replace(mac[0], '+')}",
            $"{version}.{payload}.{tamperedMac}",
        ];

        foreach (var variant in invalidVariants)
        {
            var result = tickets.Verify(variant);
            result.Check.Should().Be(SessionTicketCheck.Invalid, because: $"variant '{variant}' must be rejected");
            result.Ticket.Should().Be(default(SessionTicket));
        }

        // Rejected variants must not consume the nonce of the valid ticket.
        var ok = tickets.Verify(valid);
        ok.Check.Should().Be(SessionTicketCheck.Ok);
        ok.Ticket.UserId.Should().Be(userId);
        ok.Ticket.SessionId.Should().Be(sessionId);
    }
}
