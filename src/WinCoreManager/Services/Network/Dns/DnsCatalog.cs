// Metadata lookup concept adapted from DNS Hop ResolverMetadataService, v2.4.10.
// GPL-3.0. See distribution/licenses/NOTICE-DNSHop.md.
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network.Dns;

public sealed class DnsCatalog
{
    private static readonly Lazy<DnsCatalogSnapshot> Embedded = new(ReadEmbedded);

    public DnsCatalogSnapshot GetSnapshot() => Embedded.Value;

    private static DnsCatalogSnapshot ReadEmbedded()
    {
        using var stream = typeof(DnsCatalog).Assembly.GetManifestResourceStream("WinCoreManager.Network.dns-catalog.json")
            ?? throw new InvalidDataException("Embedded DNS catalog missing.");
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        var snapshot = JsonSerializer.Deserialize<DnsCatalogSnapshot>(stream, options)
            ?? throw new InvalidDataException("Empty DNS catalog.");
        return snapshot with
        {
            Profiles = Array.AsReadOnly(snapshot.Profiles.Select(profile => profile with
            {
                Addresses = Array.AsReadOnly(profile.Addresses.ToArray()),
                Protocols = Array.AsReadOnly(profile.Protocols.ToArray()),
                DohAddresses = Freeze(profile.DohAddresses),
                DotAddresses = Freeze(profile.DotAddresses),
            }).ToArray()),
        };
    }

    private static IReadOnlyList<string>? Freeze(IReadOnlyList<string>? values) =>
        values is null ? null : Array.AsReadOnly(values.ToArray());
}
