"""Inspect Windows release payloads and check their exact NuGet versions against OSV."""
import argparse
from datetime import datetime, timezone
from hashlib import sha256, file_digest
from io import BytesIO
import json
from pathlib import Path
import re
import struct
from urllib.request import Request, urlopen
from xml.etree import ElementTree
from zipfile import ZipFile
import zlib

ROOT = "WinCoreManager/"
CORE = "Microsoft.NETCore.App.Runtime.win-x64"
DESKTOP = "Microsoft.WindowsDesktop.App.Runtime.win-x64"
AOT = "Microsoft.NETCore.App.Runtime.NativeAOT.win-x64"
COMPILERS = {"Microsoft.DotNet.ILCompiler", "runtime.win-x64.Microsoft.DotNet.ILCompiler"}
AOT_RECORD = "Licencas/WinCoreManager-NativeAOT.txt"
BUNDLE_SIGNATURE = bytes.fromhex("8b1202b96a612038727b930214d7a03213f5b9e6efae3318ee3b2dce24b36aae")
MAX_IMAGE = 96 * 1024 * 1024
OSV = "https://api.osv.dev/v1"


def minimum_runtime():
    return ElementTree.parse(Path(__file__).resolve().parent.parent / "Directory.Build.props").findtext(
        "./PropertyGroup/WinCoreRuntimeVersion"
    )


def version_parts(version):
    if not isinstance(version, str) or not re.fullmatch(r"\d+\.\d+\.\d+", version):
        raise ValueError(f"Invalid stable runtime version: {version}")
    return tuple(map(int, version.split(".")))


def require(condition, message):
    if not condition:
        raise ValueError(message)


def package_versions(deps):
    packages = {}
    for identity, item in deps["libraries"].items():
        if item["type"] in ("package", "runtimepack"):
            name, version = identity.rsplit("/", 1)
            packages[name.removeprefix("runtimepack.")] = version
    return packages


def bundle_entries(image, selected):
    def read_string(stream):
        length = 0
        for shift in range(0, 35, 7):
            value = stream.read(1)[0]
            length |= (value & 127) << shift
            if not value & 128:
                require(length < 4096, "Oversized bundle entry name")
                return stream.read(length).decode("utf-8")
        raise ValueError("Invalid bundle string")

    marker = image.find(BUNDLE_SIGNATURE)
    require(marker >= 8, "Missing .NET bundle marker")
    offset, = struct.unpack_from("<q", image, marker - 8)
    require(0 < offset <= len(image) - 12, "Invalid .NET bundle header offset")
    header = BytesIO(image)
    header.seek(offset)
    major, minor, count = struct.unpack("<III", header.read(12))
    require((major, minor) == (6, 0) and 0 < count <= 4096, "Unexpected .NET bundle format")
    read_string(header)
    header.seek(40, 1)
    names = set()
    blobs = {}
    for _ in range(count):
        start, size, compressed, _kind = struct.unpack("<qqqB", header.read(25))
        name = read_string(header)
        end = start + (compressed or size)
        require(name not in names and 0 < start <= end <= offset and 0 <= size <= MAX_IMAGE and
                0 <= compressed <= MAX_IMAGE, f"Invalid .NET bundle entry: {name}")
        names.add(name)
        if name in selected:
            data = image[start:end]
            if compressed:
                decoder = zlib.decompressobj(-15)
                data = decoder.decompress(data, size + 1)
                require(decoder.eof and not decoder.unused_data, f"Invalid compressed entry: {name}")
            require(len(data) == size, f"Invalid bundle entry size: {name}")
            blobs[name] = data
    return names, blobs


def native_aot_record(assets, image, runtime):
    model = json.loads(assets.read_bytes())
    target = model["targets"]["net10.0-windows/win-x64"]
    # Compiler and linker packages are build inputs, not ordinary runtime assets in deps.json.
    packages = package_versions({"libraries": {name: model["libraries"][name] for name in target}})
    runtime_downloads = {
        entry["name"]: entry["version"]
        for framework in model["project"]["frameworks"].values()
        for entry in framework.get("downloadDependencies", [])
    }
    require(runtime_downloads.get(AOT) == f"[{runtime}, {runtime}]", "Unexpected NativeAOT runtime pack")
    require(all(packages.get(name) == runtime for name in COMPILERS | {"Microsoft.NET.ILLink.Tasks"}),
            "NativeAOT toolchain version differs from the published runtime")
    return {"runtime": runtime, "packages": {**packages, AOT: runtime}, "sha256": file_hash(image)}


def file_hash(path):
    with path.open("rb") as stream:
        return file_digest(stream, "sha256").hexdigest()


def has_version(data, version):
    # A prefix boundary distinguishes 10.0.16 from a different patch such as 10.0.160.
    for encoding in ("ascii", "utf-16le"):
        length = len("0".encode(encoding))
        needle = version.encode(encoding)
        offset = data.find(needle)
        while offset >= 0:
            after = offset + len(needle)
            if data[after:after + length] not in {str(number).encode(encoding) for number in range(10)}:
                return True
            offset = data.find(needle, after)
    return False


def is_native_x64(image):
    if not image.startswith(b"MZ") or len(image) < 64:
        return False
    offset, = struct.unpack_from("<I", image, 0x3c)
    if offset > len(image) - 264 or image[offset:offset + 6] != b"PE\x00\x00\x64\x86":
        return False
    optional = offset + 24
    return image[optional:optional + 2] == b"\x0b\x02" and image[optional + 224:optional + 232] == bytes(8)


def inspect(portable):
    floor = version_parts(minimum_runtime())
    with ZipFile(portable) as zip_file:
        listing = zip_file.namelist()
        require(len(listing) == len(set(listing)) and all(name.startswith(ROOT) for name in listing),
                "Unexpected portable ZIP layout")
        def read(name):
            entry = zip_file.getinfo(ROOT + name)
            require(0 < entry.file_size <= MAX_IMAGE, f"Invalid release entry size: {name}")
            return zip_file.read(entry)

        app_runtime = json.loads(read("WinCoreManager.runtimeconfig.json"))["runtimeOptions"]
        frameworks = {item["name"]: item["version"] for item in app_runtime["includedFrameworks"]}
        runtime = frameworks["Microsoft.NETCore.App"]
        parsed = version_parts(runtime)
        require(parsed[:2] == floor[:2] and parsed >= floor and
                frameworks == {"Microsoft.NETCore.App": runtime, "Microsoft.WindowsDesktop.App": runtime},
                f"App runtime {runtime} is below the supported security baseline {minimum_runtime()}")
        app_packages = package_versions(json.loads(read("WinCoreManager.deps.json")))
        require(app_packages.get(CORE) == app_packages.get(DESKTOP) == runtime, "App runtime pack mismatch")
        for name in ("coreclr.dll", "hostfxr.dll", "hostpolicy.dll", "System.Private.CoreLib.dll",
                     "System.Net.Sockets.dll", "System.Net.Quic.dll", "System.Text.Json.dll",
                     "System.IO.Compression.dll", "PresentationFramework.dll"):
            require(has_version(read(name), runtime), f"{name} does not identify runtime {runtime}")
        read("msquic.dll")
        read("MIGRACAO-PORTATIL.md")

        updater_image = read("WinCoreManager.Update.exe")
        require(updater_image == read("Recovery/WinCoreManager.Recover.exe"), "Updater and recoverer differ")
        blob_names = {"WinCoreManager.Update.deps.json", "WinCoreManager.Update.runtimeconfig.json",
                      "System.Private.CoreLib.dll", "System.Text.Json.dll", "System.IO.Compression.dll"}
        _, blobs = bundle_entries(updater_image, blob_names)
        updater = json.loads(blobs["WinCoreManager.Update.runtimeconfig.json"])["runtimeOptions"]
        updater_packages = package_versions(json.loads(blobs["WinCoreManager.Update.deps.json"]))
        require(updater["includedFrameworks"] == [{"name": "Microsoft.NETCore.App", "version": runtime}]
                and updater_packages.get(CORE) == runtime, "Updater runtime pack mismatch")
        for name in blob_names - {"WinCoreManager.Update.deps.json", "WinCoreManager.Update.runtimeconfig.json"}:
            require(has_version(blobs[name], runtime), f"Updater {name} does not identify runtime {runtime}")

        entries, blobs = bundle_entries(read("SensorHost/WinCore.SensorHost.exe"),
                                        {"WinCore.SensorHost.runtimeconfig.json", "WinCore.SensorHost.deps.json"})
        host = json.loads(blobs["WinCore.SensorHost.runtimeconfig.json"])["runtimeOptions"]
        host_packages = package_versions(json.loads(blobs["WinCore.SensorHost.deps.json"]))
        host_floor = host["framework"]["version"]
        require(host["framework"]["name"] == "Microsoft.NETCore.App" and version_parts(host_floor) == floor
                and host["rollForward"] == "LatestPatch" and "includedFrameworks" not in host
                and "coreclr.dll" not in entries and CORE not in host_packages,
                "SensorHost does not require the patched machine-wide runtime")

        aot = json.loads(read(AOT_RECORD))
        image = read("WinCore.SensorSetup.exe")
        require(aot["runtime"] == runtime and aot["sha256"] == sha256(image).hexdigest()
                and is_native_x64(image)
                and re.search(re.escape(runtime.encode()) + rb"\+[0-9a-f]{40}(?![0-9a-f])", image)
                and all(aot["packages"].get(name) == runtime for name in COMPILERS | {AOT, "Microsoft.NET.ILLink.Tasks"}),
                "SensorSetup NativeAOT binary or toolchain does not match the release runtime")
    return {"app": app_packages, "updater": updater_packages, "sensorHost": host_packages,
            "sensorSetup": aot["packages"], "sharedRuntimeMinimum": host_floor, "embeddedRuntime": runtime}


def verify_msquic(portable, runtime):
    # MsQuic has its own file version. Check the actual bytes against the approved .NET package.
    name = CORE.lower()
    uri = f"https://api.nuget.org/v3-flatcontainer/{name}/{runtime}/{name}.{runtime}.nupkg"
    with urlopen(uri, timeout=60) as response:
        package = response.read(MAX_IMAGE + 1)
    require(len(package) <= MAX_IMAGE, "Official runtime pack exceeds the inspection limit")
    with ZipFile(BytesIO(package)) as runtime_pack, ZipFile(portable) as release:
        expected = runtime_pack.read("runtimes/win-x64/native/msquic.dll")
        actual = release.read(ROOT + "msquic.dll")
        require(expected == actual, "Bundled MsQuic differs from the approved .NET runtime pack")
        return sha256(actual).hexdigest()


def api(path, body=None):
    payload = json.dumps(body).encode() if body is not None else None
    request = Request(OSV + path, data=payload, headers={"Content-Type": "application/json"})
    with urlopen(request, timeout=30) as response:
        return json.load(response)


def high_or_critical(detail):
    severity = detail.get("database_specific", {}).get("severity", "").upper()
    if severity in {"LOW", "MODERATE", "MEDIUM", "HIGH", "CRITICAL"}:
        return severity in {"HIGH", "CRITICAL"}
    # Evaluate base CVSS v3 when an advisory does not provide a severity class.
    scores = []
    for metric in detail.get("severity", []):
        if metric["type"] != "CVSS_V3":
            continue
        value = dict(item.split(":") for item in metric["score"].split("/")[1:])
        changed = value["S"] == "C"
        impact = 1 - (1 - {"H": .56, "L": .22, "N": 0}[value["C"]]) * (
            1 - {"H": .56, "L": .22, "N": 0}[value["I"]]) * (1 - {"H": .56, "L": .22, "N": 0}[value["A"]])
        if impact == 0:
            scores.append(0)
            continue
        impact = 7.52 * (impact - .029) - 3.25 * (impact - .02) ** 15 if changed else 6.42 * impact
        exploitability = 8.22 * {"N": .85, "A": .62, "L": .55, "P": .20}[value["AV"]] * (
            {"L": .77, "H": .44}[value["AC"]]) * (
            {"N": .85, "L": .68 if changed else .62, "H": .50 if changed else .27}[value["PR"]]) * (
            {"N": .85, "R": .62}[value["UI"]])
        scores.append((1.08 if changed else 1) * (impact + exploitability))
    require(scores, f"Advisory {detail['id']} has no supported severity data")
    return max(scores) > 6.9


def audit(packages):
    queries = [{"package": {"ecosystem": "NuGet", "name": name}, "version": version}
               for name, version in sorted(set(packages))]
    results = api("/querybatch", {"queries": queries})["results"]
    require(len(results) == len(queries), "OSV returned an incomplete batch")
    details = {}
    report = []
    for query, result in zip(queries, results, strict=True):
        require(not result.get("next_page_token"), "OSV result pagination requires review")
        require(set(result) <= {"vulns", "next_page_token"}, "Unexpected OSV result fields")
        alerts = []
        for row in result.get("vulns", []):
            advisory = row["id"]
            require(re.fullmatch(r"[A-Za-z0-9_-]+", advisory), "Invalid OSV advisory identifier")
            if advisory not in details:
                details[advisory] = api("/vulns/" + advisory)
            detail = details[advisory]
            require(detail.get("id") == advisory, "OSV advisory identifier mismatch")
            if not detail.get("withdrawn"):
                alerts.append({"id": advisory, "blocking": high_or_critical(detail)})
        report.append({**query, "advisories": alerts})
    return report


def main():
    parser = argparse.ArgumentParser()
    sub = parser.add_subparsers(dest="command", required=True)
    create = sub.add_parser("record-aot")
    create.add_argument("assets", type=Path)
    create.add_argument("image", type=Path)
    create.add_argument("runtime")
    create.add_argument("output", type=Path)
    check = sub.add_parser("check")
    check.add_argument("portable", type=Path)
    check.add_argument("installer", type=Path)
    check.add_argument("report", type=Path)
    probe = sub.add_parser("probe-runtime")
    probe.add_argument("version")
    probe.add_argument("report", type=Path)
    args = parser.parse_args()
    if args.command == "record-aot":
        record = native_aot_record(args.assets, args.image, args.runtime)
        args.output.write_text(json.dumps(record, sort_keys=True) + "\n", encoding="utf-8")
        return 0
    if args.command == "check":
        inventory = inspect(args.portable)
        inventory["msquicSha256"] = verify_msquic(args.portable, inventory["embeddedRuntime"])
        digests = {path.name: file_hash(path) for path in (args.portable, args.installer)}
        packages = [(name, version) for item in inventory.values() if isinstance(item, dict)
                    for name, version in item.items()]
        packages.append((CORE, inventory["sharedRuntimeMinimum"]))
    else:
        inventory, digests = {}, {}
        packages = [(CORE, args.version)]
    findings = audit(packages)
    blocked = [f"{entry['package']['name']} {entry['version']} {alert['id']}"
               for entry in findings for alert in entry["advisories"] if alert["blocking"]]
    args.report.write_text(json.dumps({
        "checkedUtc": datetime.now(timezone.utc).isoformat(), "source": OSV,
        "inventory": inventory, "sha256": digests, "results": findings, "blocked": blocked
    }, indent=2) + "\n", encoding="utf-8")
    if blocked:
        print("\n".join(blocked))
        return 3
    print(f"Security audit passed for {len(findings)} exact NuGet package versions.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
