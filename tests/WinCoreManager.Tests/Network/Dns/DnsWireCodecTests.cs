using DnsClient;
using WinCoreManager.Services.Network.Dns;
using Xunit;

namespace WinCoreManager.Tests.Network.Dns;

public sealed class DnsWireCodecTests
{
    private static readonly DnsProbe Probe = new("example.org", QueryType.A, DnsExpectation.Positive);

    [Fact]
    public void Wire_codec_accepts_a_valid_compressed_answer_and_uses_zero_ID_for_DoH()
    {
        var query = DnsWireCodec.BuildQuestion(Probe, true);
        Assert.Equal(new byte[] { 0, 0 }, query[..2]);
        var result = DnsWireCodec.ParseResponse(DnsPacketFixture.Reply(query), query, Probe);

        Assert.True(result.HasExpectedAnswer);
        Assert.Equal("203.0.113.10", Assert.Single(result.Addresses).ToString());
    }

    [Theory]
    [InlineData("id")]
    [InlineData("qr")]
    [InlineData("opcode")]
    [InlineData("question-type")]
    [InlineData("question-class")]
    [InlineData("question-name")]
    [InlineData("questions")]
    [InlineData("header-count")]
    [InlineData("cyclic-name")]
    [InlineData("invalid-pointer")]
    [InlineData("short-RDATA")]
    [InlineData("invalid-A-length")]
    [InlineData("trailing")]
    [InlineData("empty")]
    public void DNS_codec_rejects_malformed_or_mismatched_responses(string defect)
    {
        var query = DnsWireCodec.BuildQuestion(Probe, false);
        var response = DnsPacketFixture.Reply(query);
        var answerOffset = DnsPacketFixture.QuestionEnd(query);
        switch (defect)
        {
            case "id": response[1] ^= 1; break;
            case "qr": response[2] &= 0x7f; break;
            case "opcode": response[2] |= 8; break;
            case "question-type": response[answerOffset - 3] = 28; break;
            case "question-class": response[answerOffset - 1] = 3; break;
            case "question-name": response[13] ^= 1; break;
            case "questions": response[5] = 2; break;
            case "header-count": response[6] = 255; break;
            case "cyclic-name": response[answerOffset + 1] = (byte)answerOffset; break;
            case "invalid-pointer": response[answerOffset + 1] = 13; break;
            case "short-RDATA": response = response[..^1]; break;
            case "invalid-A-length": response[^5] = 3; break;
            case "trailing": response = [.. response, 0]; break;
            case "empty": response = []; break;
        }

        Assert.Throws<DnsPacketException>(() => DnsWireCodec.ParseResponse(response, query, Probe));
    }

    [Fact]
    public void Enclosing_answers_do_not_satisfy_the_requested_name_and_type()
    {
        var query = DnsWireCodec.BuildQuestion(Probe, false);
        var response = DnsPacketFixture.Reply(query);
        response[DnsPacketFixture.QuestionEnd(query) + 1] = 20; // points to the org label
        var result = DnsWireCodec.ParseResponse(response, query, Probe);

        Assert.False(result.HasExpectedAnswer);
    }
}
