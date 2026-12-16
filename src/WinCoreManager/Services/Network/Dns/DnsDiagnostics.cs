// Paired DNSSEC probes and sinkhole interpretation adapted from DNS Hop
// DnsBenchmarkService v2.4.10 (center2055 and contributors), GPL-3.0.
using System.Net;
using DnsClient;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network.Dns;

internal static class DnsDiagnostics
{
    internal static readonly DnsProbe Precheck = new("example.org", QueryType.A, DnsExpectation.Positive);
    internal static readonly DnsProbe GoodSignature = new("iana.org", QueryType.A, DnsExpectation.SignedControl);
    internal static readonly DnsProbe BadSignature = new("dnssec-failed.org", QueryType.A, DnsExpectation.BadSignature);

    public static DnsAttemptStatus Classify(DnsCandidate candidate, DnsProbe probe, DnsExchange exchange)
    {
        if (exchange.Error is { } error)
            return error;
        var reply = exchange.Reply!;
        if (reply.ExtendedError == 6 && probe.Expectation == DnsExpectation.BadSignature && reply.Code == 2)
            return DnsAttemptStatus.Success;

        var declaredFilter = candidate.Filtering is not (DnsFiltering.Unknown or DnsFiltering.Unfiltered);
        if (reply.ExtendedError is >= 15 and <= 18 || declaredFilter && reply.OnlySinkholeAddresses)
            return DnsAttemptStatus.DeclaredFilterSuspected;

        if (reply.Code == 3 && probe.Expectation == DnsExpectation.NxDomain && !reply.HasExpectedAnswer)
            return DnsAttemptStatus.Success;

        if (reply.Code == 0 && reply.HasExpectedAnswer)
        {
            return probe.Expectation is DnsExpectation.NxDomain or DnsExpectation.BadSignature || reply.OnlySinkholeAddresses
                ? DnsAttemptStatus.UnexpectedAnswer : DnsAttemptStatus.Success;
        }
        if (reply.Code == 0 && probe.Expectation == DnsExpectation.NxDomain ||
            reply.Code == 3 && reply.HasExpectedAnswer)
            return DnsAttemptStatus.UnexpectedAnswer;
        if (probe.Expectation == DnsExpectation.BadSignature && reply.Code == 2)
            return DnsAttemptStatus.Success;
        if (reply.Code == 3 && declaredFilter && probe.Expectation == DnsExpectation.Positive)
            return DnsAttemptStatus.DeclaredFilterSuspected;
        return DnsAttemptStatus.NegativeResponse;
    }

    public static DnsDiagnosis EvaluateDnssec(DnsReply? good, DnsReply? bad, bool attempted)
    {
        if (!attempted)
            return DnsDiagnosis.NotRun;
        if (good is not { Code: 0, HasExpectedAnswer: true, OnlySinkholeAddresses: false } ||
            bad is null || good.ExtendedError is >= 15 and <= 18 || bad.ExtendedError is >= 15 and <= 18)
            return DnsDiagnosis.Inconclusive;
        if (bad is { Code: 2, HasExpectedAnswer: false } &&
            (good.AuthenticatedData || bad.ExtendedError == 6))
            return DnsDiagnosis.Passed;
        if (bad is { Code: 0, HasExpectedAnswer: true, OnlySinkholeAddresses: false })
            return DnsDiagnosis.Failed;
        return DnsDiagnosis.Inconclusive;
    }

    public static DnsDiagnosis EvaluateNxDomain(IReadOnlyList<DnsAttemptStatus> statuses, int expected,
        bool controlConfirmed)
    {
        if (statuses.Count == 0)
            return DnsDiagnosis.NotRun;
        var deviations = statuses.Count(status => status == DnsAttemptStatus.UnexpectedAnswer);
        if (deviations >= 2 || deviations == 1 && controlConfirmed)
            return DnsDiagnosis.Failed;
        return statuses.Count == expected && statuses.All(status => status == DnsAttemptStatus.Success)
            ? DnsDiagnosis.Passed : DnsDiagnosis.Inconclusive;
    }

    public static bool IsLikelySinkholeAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.IPv6Any) ||
            address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal || address.IsIPv6Multicast)
            return true;
        if (address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
            return false;

        var octets = address.GetAddressBytes();
        return octets[0] is 0 or 10 or 127 or >= 224 ||
            octets[0] == 169 && octets[1] == 254 ||
            octets[0] == 172 && octets[1] is >= 16 and <= 31 ||
            octets[0] == 192 && octets[1] == 168 ||
            octets[0] == 100 && octets[1] is >= 64 and <= 127;
    }
}
