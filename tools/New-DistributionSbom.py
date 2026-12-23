"""Produce a deterministic CycloneDX inventory from a matched WinCore EXE and ZIP."""

import argparse
from hashlib import file_digest
import json
from pathlib import Path
import re
from zipfile import ZipFile

from distribution_runtime import AOT_RECORD, CORE, inspect


LICENSES = {
    "Apache-2.0": {
        "hidsharp", "sqlitepclraw.bundle_e_sqlite3", "sqlitepclraw.config.e_sqlite3",
        "sqlitepclraw.core", "sqlitepclraw.provider.e_sqlite3",
    },
    "BSD-3-Clause": {
        "microsoft.web.webview2", "microsoft.web.webview2.core",
        "microsoft.web.webview2.winforms", "microsoft.web.webview2.wpf",
    },
    "MIT": {
        "communitytoolkit.mvvm", "microsoft.data.sqlite", "microsoft.data.sqlite.core",
        "microsoft.extensions.dependencyinjection", "microsoft.extensions.dependencyinjection.abstractions",
        "mono.posix.netstandard", "system.codedom", "system.io.ports", "system.management", "yamldotnet",
        "microsoft.netcore.app.runtime.win-x64", "microsoft.windowsdesktop.app.runtime.win-x64",
    },
    "MPL-2.0": {"blacksharp.core", "diskinfotoolkit", "librehardwaremonitorlib", "ramspdtoolkit-ndd"},
}


def license_fields(identifier):
    return {"licenses": [{"license": {"id": identifier}}]} if identifier else {}


def digest(path):
    with path.open("rb") as stream:
        return [{"alg": "SHA-256", "content": file_digest(stream, "sha256").hexdigest()}]


def build_inventory(portable, setup, commit, inno_version, file_hashes=False):
    match = re.fullmatch(r"WinCoreManager-(.+)-win-x64-portable\.zip", portable.name)
    if match is None or setup.name != f"WinCoreManager-{match[1]}-win-x64-setup.exe":
        raise ValueError("Expected the release ZIP and EXE with matching WinCore filenames.")
    version = match[1]
    root = "WinCoreManager/"
    app_ref = f"wincore:{version}"
    origin = f"https://github.com/rsehenth/WinCore-Manager/tree/{commit}"
    components = []
    ref_by_library = {}
    dependencies = {}

    with ZipFile(portable) as archive:
        names = archive.namelist()
        if len(set(names)) != len(names) or any(not name.startswith(root) for name in names):
            raise ValueError("Expected unique entries rooted in WinCoreManager/.")
        model = json.loads(archive.read(root + "WinCoreManager.deps.json"))
        target = model["targets"][model["runtimeTarget"]["name"]]
        if f"WinCoreManager/{version}" not in target:
            raise ValueError("Release filename and .deps.json version differ.")
        ref_by_library[f"WinCoreManager/{version}"] = app_ref

        for library, metadata in sorted(model["libraries"].items()):
            if library in ref_by_library:
                continue
            name, resolved = library.rsplit("/", 1)
            runtime_pack = metadata["type"] == "runtimepack"
            if runtime_pack:
                name = name.removeprefix("runtimepack.")
            nuget = metadata["type"] == "package" or runtime_pack
            ref = f"pkg:nuget/{name}@{resolved}" if nuget else f"assembly:{library}"
            ref_by_library[library] = ref
            license_id = next((key for key, group in LICENSES.items() if name.lower() in group), None)
            component = {
                "type": "framework" if runtime_pack else "library",
                "bom-ref": ref,
                "name": name,
                "version": resolved,
                **license_fields("GPL-3.0-only" if metadata["type"] == "project" else license_id),
            }
            if nuget:
                component["purl"] = ref
            if name == "SQLite":
                component["licenses"] = [{"license": {"name": "Public domain (SQLite)"}}]
                component["description"] = "Includes the native x64 e_sqlite3.dll."
            if metadata["type"] == "project":
                component["externalReferences"] = [{"type": "vcs", "url": origin}]
            components.append(component)

        for library, metadata in sorted(target.items()):
            refs = (f"{name}/{value}" for name, value in metadata.get("dependencies", {}).items())
            dependencies[ref_by_library[library]] = {ref_by_library[ref] for ref in refs}

        # The project builds these binaries separately. Their internal graphs are not in the main .deps.json.
        for path, description in {
            "SensorHost/WinCore.SensorHost.exe": "Framework-dependent sensor helper bundle.",
            "WinCore.SensorSetup.exe": "Native AOT sensor provisioning helper.",
            "WinCoreManager.Update.exe": "Self-contained updater bundle.",
            "Recovery/WinCoreManager.Recover.exe": "Portable recovery entry point.",
        }.items():
            with archive.open(root + path) as stream:
                hashes = [{"alg": "SHA-256", "content": file_digest(stream, "sha256").hexdigest()}]
            components.append({
                "type": "application", "bom-ref": f"portable:{path}", "name": path,
                "description": description, "hashes": hashes,
                "externalReferences": [{"type": "vcs", "url": origin}],
                **license_fields("GPL-3.0-only"),
            })
        loader = root + "Components/UnhobbleX/PhysXLoader.dll"
        if loader in names:
            with archive.open(loader) as stream:
                hashes = [{"alg": "SHA-256", "content": file_digest(stream, "sha256").hexdigest()}]
            components.append({
                "type": "library", "bom-ref": "portable:Components/UnhobbleX/PhysXLoader.dll", "name": "UnhobbleX",
                "version": "0.0.1", "description": "Official x86 PhysXLoader.dll, redistributed without changes.", "hashes": hashes,
                "externalReferences": [{"type": "vcs", "url": "https://github.com/villevu/UnhobbleX/tree/a94d24443fe70670b5e4f76e961624e5a92862e6"}],
                **license_fields("MIT"),
            })
        capture = root + "Components/PresentMon/PresentMon.exe"
        if capture in names:
            with archive.open(capture) as stream:
                hashes = [{"alg": "SHA-256", "content": file_digest(stream, "sha256").hexdigest()}]
            components.append({
                "type": "application", "bom-ref": "portable:Components/PresentMon/PresentMon.exe", "name": "PresentMon",
                "version": "2.6.1", "description": "Official x64 console application, redistributed without changes.", "hashes": hashes,
                "externalReferences": [{"type": "vcs", "url": "https://github.com/GameTechDev/PresentMon/tree/95d0312ab564d89f4b98278a3501ba347259f6cb"}],
                **license_fields("MIT"),
            })
        if file_hashes:
            for info in sorted(archive.infolist(), key=lambda item: item.filename):
                if info.is_dir():
                    continue
                with archive.open(info) as stream:
                    hashes = [{"alg": "SHA-256", "content": file_digest(stream, "sha256").hexdigest()}]
                components.append({
                    "type": "file", "bom-ref": f"file:{info.filename}",
                    "name": info.filename, "hashes": hashes,
                })

    setup_ref = "distribution:setup"
    zip_ref = "distribution:portable"
    inno_ref = f"inno:{inno_version}"
    components.extend([
        {"type": "file", "bom-ref": setup_ref, "name": setup.name, "hashes": digest(setup)},
        {"type": "file", "bom-ref": zip_ref, "name": portable.name, "hashes": digest(portable)},
        {
            "type": "application", "bom-ref": inno_ref, "name": "Inno Setup engine",
            "version": inno_version,
            "licenses": [{"license": {"name": "Inno Setup License", "url": "https://jrsoftware.org/files/is/license.txt"}}],
            "externalReferences": [{"type": "vcs", "url": f"https://github.com/jrsoftware/issrc/tree/is-{inno_version}"}],
        },
    ])
    if root + AOT_RECORD in names:
        runtime = inspect(portable)
        helper_graphs = {
            "portable:WinCoreManager.Update.exe": runtime["updater"],
            "portable:Recovery/WinCoreManager.Recover.exe": runtime["updater"],
            "portable:SensorHost/WinCore.SensorHost.exe": runtime["sensorHost"],
            "portable:WinCore.SensorSetup.exe": runtime["sensorSetup"],
        }
        refs = {component["bom-ref"] for component in components}
        for helper, packages in helper_graphs.items():
            dependencies[helper] = set()
            for name, patch in sorted(packages.items()):
                ref = f"pkg:nuget/{name}@{patch}"
                dependencies[helper].add(ref)
                if ref not in refs:
                    refs.add(ref)
                    components.append({"type": "library", "bom-ref": ref, "purl": ref,
                                       "name": name, "version": patch})
        shared = "framework:Microsoft.NETCore.App:machine-x64"
        components.append({"type": "framework", "bom-ref": shared, "name": "Microsoft.NETCore.App",
                           "version": runtime["sharedRuntimeMinimum"],
                           "description": "Minimum machine-wide x64 runtime required by SensorHost."})
        dependencies["portable:SensorHost/WinCore.SensorHost.exe"].add(shared)
        for component in components:
            if component["bom-ref"] == "portable:WinCore.SensorSetup.exe":
                component["description"] += " Dependencies include the resolved AOT build inputs."
            if component["bom-ref"] == f"pkg:nuget/{CORE}@{runtime['embeddedRuntime']}":
                component["description"] = "Includes native msquic.dll from the Windows x64 runtime pack."
    dependencies[setup_ref] = {app_ref, inno_ref}
    dependencies[zip_ref] = {app_ref}
    return {
        "bomFormat": "CycloneDX",
        "specVersion": "1.6",
        "version": 1,
        "metadata": {
            "component": {
                "type": "application", "bom-ref": app_ref, "name": "WinCore Manager", "version": version,
                "externalReferences": [{"type": "vcs", "url": origin}],
                **license_fields("GPL-3.0-only"),
            },
            "properties": [
                {"name": "wincore:inventory:scope", "value": "Distributed Windows x64 binaries"},
                {"name": "wincore:inventory:limitations", "value": (
                    "Main runtime graph, helper images and installer engine. "
                    "Includes helper graphs when build provenance is present. "
                    "Native code and embedded assets may require manual reconciliation."
                )},
            ],
        },
        "components": components,
        "dependencies": [
            {"ref": ref, "dependsOn": sorted(children)} for ref, children in sorted(dependencies.items())
        ],
        "compositions": [{"aggregate": "incomplete", "assemblies": [app_ref, setup_ref, zip_ref]}],
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--portable", required=True, type=Path)
    parser.add_argument("--setup", required=True, type=Path)
    parser.add_argument("--commit", required=True, help="Full commit from the approved build")
    parser.add_argument("--inno-version", required=True, help="Pinned compiler from the build record")
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--file-hashes", action="store_true", help="Include all files in the portable payload")
    args = parser.parse_args()
    if not re.fullmatch(r"[a-f0-9]{40}", args.commit):
        parser.error("--commit must be a full lowercase Git SHA")
    if not re.fullmatch(r"\d+\.\d+\.\d+", args.inno_version):
        parser.error("--inno-version must have the form x.y.z")
    bom = build_inventory(args.portable, args.setup, args.commit, args.inno_version, args.file_hashes)
    args.output.write_text(json.dumps(bom, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")


if __name__ == "__main__":
    main()
