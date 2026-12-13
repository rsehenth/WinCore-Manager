using System.Buffers.Binary;
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using WinCoreManager.Services.SelfUpdate;

try
{
    if (args.Length is not (6 or 9))
        throw new ArgumentException("Expected ZIP, SPKI file, fingerprint, version, commit, channel and optional dual distribution assets.");
    var archive = args[0];
    var publicKeyFile = args[1];
    var fingerprint = args[2];
    var versionText = args[3];
    var commit = args[4];
    var channel = args[5];
    if (!UpdateVersion.TryParse(versionText, out var version) || channel is not ("Candidate" or "Published"))
        throw new ArgumentException("Invalid release version or channel.");

    var publicKey = File.ReadAllText(publicKeyFile).Trim();
    var der = Convert.FromBase64String(publicKey);
    if (Convert.ToBase64String(der) != publicKey ||
        ((channel == "Published" || fingerprint != "-") &&
         !Convert.ToHexString(SHA256.HashData(der)).Equals(fingerprint, StringComparison.OrdinalIgnoreCase)))
        throw new InvalidDataException("SPKI differs from the approved fingerprint or is not canonical Base64.");

    using var zip = PortableFileSystem.OpenRead(archive);
    using var signature = PortableFileSystem.OpenRead(archive + ".sig");
    VerifySignature(zip, signature, publicKey, "portable ZIP");
    VerifyBootstrapFiles(zip, publicKey);

    var scratch = Directory.CreateTempSubdirectory("wincore-release-");
    try
    {
        var payload = Path.Combine(scratch.FullName, "p");
        PortablePackage.Extract(archive, payload, CancellationToken.None);
        try { PortablePackage.ReadSignedManifest(payload, publicKey); }
        catch (UpdateException ex) { throw new InvalidDataException("Invalid signed internal manifest.", ex); }
        PortablePackage.VerifyLayout(payload, version);
        using var app = File.OpenRead(Path.Combine(payload, "WinCoreManager.dll"));
        VerifyIdentity(app, "WinCoreManager", publicKey, versionText, commit, channel);
        using var helper = ReadBundledUpdater(Path.Combine(payload, PortablePackage.Helper));
        VerifyIdentity(helper, "WinCoreManager.Update", publicKey, versionText, commit, channel);
    }
    finally { scratch.Delete(recursive: true); }

    if (args.Length == 9)
    {
        var setupPath = args[6];
        var manifestPath = args[7];
        var sourcePath = args[8];
        using var setup = PortableFileSystem.OpenRead(setupPath);
        using var setupSignature = PortableFileSystem.OpenRead(setupPath + ".sig");
        VerifySignature(setup, setupSignature, publicKey, "installed EXE");
        using var source = PortableFileSystem.OpenRead(sourcePath);
        using var manifest = PortableFileSystem.OpenRead(manifestPath);
        using var manifestSignature = PortableFileSystem.OpenRead(manifestPath + ".sig");
        DistributionManifest.Verify(manifest, manifestSignature, publicKey, version, commit,
            DistributionManifest.Digest(setup), DistributionManifest.Digest(zip), DistributionManifest.Digest(source));
        Console.WriteLine("Verified installed EXE and distribution manifest P-256 signatures.");
    }

    Console.WriteLine("Verified P-256 signatures, portable layout, app and updater identity.");
    return 0;
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or
    BadImageFormatException or UpdateException or ArgumentException or InvalidOperationException or FormatException)
{
    Console.WriteLine($"Portable release refused: {ex.Message}");
    return 1;
}

static void VerifySignature(Stream data, Stream proof, string spki, string description)
{
    try { ReleaseTrust.Verify(data, proof, spki); }
    catch (UpdateException ex) { throw new InvalidDataException($"Invalid P-256 signature for {description}.", ex); }
}

static void VerifyBootstrapFiles(Stream zip, string publicKey)
{
    zip.Position = 0;
    using var archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
    foreach (var name in new[] { "Data/", "settings.json", "RECUPERACAO-RECOVERY.md", "Recovery/WinCoreManager.Recover.exe",
        "Recovery/" + RecoveryDeclaration.FileName, "Recovery/" + RecoveryDeclaration.SignatureName })
        _ = Find(name);
    // S4: the fixed recoverer must carry the publisher's recovery declaration for this exact image and contract.
    try { RecoveryDeclaration.VerifyArchive(archive, publicKey); }
    catch (UpdateException ex) { throw new InvalidDataException("Invalid P-256 recovery declaration.", ex); }

    var updater = Find("WinCoreManager.Update.exe");
    var recovery = Find("Recovery/WinCoreManager.Recover.exe");
    if (updater.Length is <= 0 or > 32 * 1024 * 1024 || recovery.Length != updater.Length)
        throw new InvalidDataException("Invalid bootstrap recovery image.");
    using var updaterBytes = updater.Open();
    using var recoveryBytes = recovery.Open();
    if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(updaterBytes), SHA256.HashData(recoveryBytes)))
        throw new InvalidDataException("Bootstrap recovery image differs from the authenticated updater.");

    ZipArchiveEntry Find(string name) =>
        archive.GetEntry("WinCoreManager/" + name) ?? throw new InvalidDataException($"Missing portable entry: {name}");
}

static void VerifyIdentity(Stream image, string name, string pin, string version, string commit, string channel)
{
    using var pe = new PEReader(image);
    var reader = pe.GetMetadataReader();
    var assembly = reader.GetAssemblyDefinition();
    var metadata = new Dictionary<string, string?>(StringComparer.Ordinal);
    string? actualVersion = null;

    foreach (var handle in assembly.GetCustomAttributes())
    {
        var attribute = reader.GetCustomAttribute(handle);
        if (attribute.Constructor.Kind != HandleKind.MemberReference)
            continue;
        var parent = reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent;
        if (parent.Kind != HandleKind.TypeReference)
            continue;
        var type = reader.GetTypeReference((TypeReferenceHandle)parent);
        if (!reader.StringComparer.Equals(type.Namespace, "System.Reflection"))
            continue;

        var blob = reader.GetBlobReader(attribute.Value);
        if (reader.StringComparer.Equals(type.Name, "AssemblyMetadataAttribute"))
        {
            if (blob.ReadUInt16() != 1 || blob.ReadSerializedString() is not { } key ||
                !metadata.TryAdd(key, blob.ReadSerializedString()))
                throw new InvalidDataException($"Invalid or duplicate assembly metadata in {name}.");
        }
        else if (reader.StringComparer.Equals(type.Name, "AssemblyInformationalVersionAttribute"))
        {
            if (actualVersion is not null || blob.ReadUInt16() != 1)
                throw new InvalidDataException($"Invalid version metadata in {name}.");
            actualVersion = blob.ReadSerializedString();
        }
    }

    if (reader.GetString(assembly.Name) != name || actualVersion != version ||
        metadata.GetValueOrDefault("WinCoreReleaseCommit") != commit ||
        metadata.GetValueOrDefault("WinCoreBuildChannel") != channel)
        throw new InvalidDataException($"Unexpected name, version, commit or build channel in {name}.");
    if (metadata.GetValueOrDefault("WinCoreUpdatePublisherPublicKey") != pin)
        throw new InvalidDataException($"Embedded SPKI mismatch in {name}.");
}

// .NET 10 emits bundle format 6.0. Read the actual managed updater without running the package.
// The apphost marker survives Authenticode signing. Compression is disabled by the packager.
static Stream ReadBundledUpdater(string path)
{
    ReadOnlySpan<byte> marker = Convert.FromHexString("8b1202b96a612038727b930214d7a03213f5b9e6efae3318ee3b2dce24b36aae");
    var bytes = File.ReadAllBytes(path);
    var markerOffset = bytes.AsSpan().IndexOf(marker);
    if (markerOffset < sizeof(long) || bytes.AsSpan(markerOffset + marker.Length).IndexOf(marker) >= 0)
        throw new InvalidDataException("Missing or ambiguous .NET bundle marker.");
    var headerOffset = BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(markerOffset - sizeof(long)));
    if (headerOffset <= markerOffset + marker.Length || headerOffset >= bytes.Length)
        throw new InvalidDataException("Invalid .NET bundle header offset.");

    using var bundle = new MemoryStream(bytes, writable: false) { Position = headerOffset };
    using var reader = new BinaryReader(bundle);
    if (reader.ReadUInt32() != 6 || reader.ReadUInt32() != 0)
        throw new InvalidDataException("Unsupported .NET bundle format.");
    var count = reader.ReadInt32();
    if (count is <= 0 or > 4096)
        throw new InvalidDataException("Invalid .NET bundle entry count.");

    _ = reader.ReadString(); // bundle identifier
    bundle.Position += 5 * sizeof(long); // deps.json and runtimeconfig.json locations, then flags
    int assemblyOffset = 0;
    int assemblySize = 0;
    for (var i = 0; i < count; i++)
    {
        var offset = reader.ReadInt64();
        var size = reader.ReadInt64();
        var compressedSize = reader.ReadInt64();
        var type = reader.ReadByte();
        if (reader.ReadString() != "WinCoreManager.Update.dll")
            continue;
        if (assemblySize != 0 || type != 1 || compressedSize != 0 || size <= 0 ||
            offset <= markerOffset + marker.Length || offset >= headerOffset || size > headerOffset - offset)
            throw new InvalidDataException("Invalid or ambiguous bundled updater assembly.");
        assemblyOffset = (int)offset;
        assemblySize = (int)size;
    }

    return assemblySize > 0 ? new MemoryStream(bytes, assemblyOffset, assemblySize, writable: false)
        : throw new InvalidDataException("Missing bundled updater assembly.");
}
