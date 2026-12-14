#!/usr/bin/env python3
"""Create a signed Linux system update from a complete terminal publish."""

import argparse
import base64
import binascii
import hashlib
import platform
import re
import struct
import subprocess
import sys
import tempfile
from pathlib import Path
from shutil import copyfileobj
from zipfile import BadZipFile, ZIP_DEFLATED, ZipFile

DOMAIN = b"SoloTerm release 1\0"
VERSION = re.compile(r"(0|[1-9][0-9]{0,9})\.(0|[1-9][0-9]{0,9})\.(0|[1-9][0-9]{0,9})")
MAXIMUM_ARCHIVE = 256 * 1024 * 1024
MAXIMUM_PAYLOAD = 512 * 1024 * 1024
MAXIMUM_ENTRIES = 4096


def valid_version(version):
    return bool(VERSION.fullmatch(version)) and all(int(part) <= 2147483647 for part in version.split("."))


def version_parts(version):
    if not valid_version(version):
        raise ValueError("The release version is invalid.")
    return tuple(map(int, version.split(".")))


def valid_payload_path(name):
    return (len(name) <= 512 and name.startswith("payload/") and
            all(part not in {".", ".."} and re.fullmatch(r"[A-Za-z0-9._-]+", part)
                for part in name.split("/")))


def check_native(platform_name, paths):
    machine = {"linux-x64": 62, "linux-arm64": 183}[platform_name]
    for path in paths:
        size = path.stat().st_size
        with path.open("rb") as executable:
            header = executable.read(64)
            if len(header) != 64 or not header.startswith(b"\x7fELF\x02\x01\x01"):
                raise ValueError(f"The native publish file {path} has an invalid ELF header.")
            kind, arch, version, entry, programs, header_size, program_size, program_count = (
                struct.unpack("<16xHHIQQ12xHHH6x", header))
            if (kind not in {2, 3} or arch != machine or version != 1 or header_size != 64 or
                    program_size != 56 or program_count == 0 or programs < header_size or
                    programs + program_size * program_count > size):
                raise ValueError(f"The native publish file {path} has an invalid target or program table.")
            executable.seek(programs)
            has_entry = False
            for _ in range(program_count):
                segment, flags, offset, address, length, memory = struct.unpack("<IIQQ8xQQ8x", executable.read(56))
                if segment != 1:
                    continue
                if offset + length > size or length > memory:
                    raise ValueError(f"The native publish file {path} has a truncated load segment.")
                has_entry |= bool(flags & 1) and address <= entry < address + length
            if not has_entry:
                raise ValueError(f"The native publish file {path} has no executable entry point.")


def write_file(write, name, length, data):
    path = name.encode("ascii")
    write(struct.pack(">I", len(path)))
    write(path)
    write(struct.pack(">Q", length))
    remaining = length
    while chunk := data.read(64 * 1024):
        remaining -= len(chunk)
        if remaining < 0:
            raise ValueError("A release file exceeds its declared length.")
        write(chunk)
    if remaining:
        raise ValueError("A release file is truncated.")


def payload_files(publish):
    for source in publish.rglob("*"):
        name = "payload/" + source.relative_to(publish).as_posix()
        if source.is_symlink() or (not source.is_dir() and not source.is_file()):
            raise ValueError(f"Only plain files and directories may be packaged: {source}")
        if source.is_dir():
            continue
        if not valid_payload_path(name):
            raise ValueError(f"Unsupported update path: {name}")
        yield name, source


def sign(archive, signing_key):
    with subprocess.Popen(
        ["openssl", "dgst", "-sha256", "-sign", str(signing_key)],
        stdin=subprocess.PIPE,
        stdout=subprocess.PIPE,
    ) as signer:
        with signer.stdin as canonical:
            canonical.write(DOMAIN)
            for entry in sorted(archive.infolist(), key=lambda item: item.filename):
                with archive.open(entry) as data:
                    write_file(canonical.write, entry.filename, entry.file_size, data)
        signature = signer.stdout.read()
        if signer.wait() != 0:
            raise ValueError("OpenSSL could not sign the release.")
    return base64.b64encode(signature) + b"\n"


def read_release(metadata):
    fields = metadata.decode("ascii").split("\n")
    if len(fields) != 3 or fields[2] != "" or not valid_version(fields[1]):
        raise ValueError("The release has an invalid version.")
    target = {"x86_64": "linux-x64", "aarch64": "linux-arm64"}.get(platform.machine())
    if fields[0] != target:
        raise ValueError("The release targets a different platform.")
    return fields[1]


def verify_signature(digest, signatures, public_key, staging):
    with tempfile.TemporaryDirectory(dir=staging) as scratch:
        detached = Path(scratch) / "signature.der"
        for line in signatures.splitlines():
            try:
                signature = base64.b64decode(line.strip(), validate=True)
            except binascii.Error:
                continue
            if not 8 <= len(signature) <= 72:
                continue
            detached.write_bytes(signature)
            checked = subprocess.run(
                ["/usr/bin/openssl", "pkeyutl", "-verify", "-pubin", "-inkey", str(public_key),
                 "-pkeyopt", "digest:sha256", "-sigfile", str(detached)],
                input=digest, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, check=False,
            )
            if checked.returncode == 0:
                return
    raise ValueError("The release has no trusted signature.")


def verify_install(payload, metadata, signatures, public_key):
    if not 0 < metadata.stat().st_size <= 128 or not 0 < signatures.stat().st_size <= 8192:
        raise ValueError("The initial release has invalid metadata or signatures.")
    version = read_release(metadata.read_bytes())
    files = [("release.txt", metadata)]
    files.extend(payload_files(payload))
    if len(files) >= MAXIMUM_ENTRIES:
        raise ValueError("The initial release has too many files.")

    digest = hashlib.sha256(DOMAIN)
    remaining = MAXIMUM_PAYLOAD
    for name, source in sorted(files):
        with source.open("rb") as data:
            length = source.stat().st_size
            remaining -= length
            if remaining < 0:
                raise ValueError("The initial release payload is too large.")
            write_file(digest.update, name, length, data)
    verify_signature(digest.digest(), signatures.read_bytes(), public_key, metadata.parent)
    return version


def copy_archive(source, destination):
    remaining = MAXIMUM_ARCHIVE
    while chunk := source.read(64 * 1024):
        remaining -= len(chunk)
        if remaining < 0:
            raise ValueError("The update ZIP is too large.")
        destination.write(chunk)
    destination.seek(0)


def read_entries(archive):
    entries = {}
    remaining = MAXIMUM_PAYLOAD
    for entry in archive.infolist():
        name = entry.filename
        if (name in entries or len(entries) == MAXIMUM_ENTRIES or
                (name not in {"release.txt", "SIGNATURE.txt"} and not valid_payload_path(name))):
            raise ValueError("The update ZIP has an invalid payload entry.")
        entries[name] = entry
        remaining -= entry.file_size
        if remaining < 0:
            raise ValueError("The release payload is too large.")
    if ("release.txt" not in entries or not 0 < entries["release.txt"].file_size <= 128 or
            "SIGNATURE.txt" not in entries or not 0 < entries["SIGNATURE.txt"].file_size <= 8192):
        raise ValueError("The update ZIP has invalid release metadata or signatures.")
    return entries


def verify_and_unpack(destination, installed, public_key):
    with tempfile.TemporaryFile(dir=destination) as private_archive:
        copy_archive(sys.stdin.buffer, private_archive)
        with ZipFile(private_archive) as archive:
            entries = read_entries(archive)
            signatures = entries.pop("SIGNATURE.txt")
            digest = hashlib.sha256(DOMAIN)
            for name, entry in sorted(entries.items()):
                with archive.open(entry) as data:
                    write_file(digest.update, name, entry.file_size, data)
            verify_signature(digest.digest(), archive.read(signatures), public_key, destination)
            version = read_release(archive.read(entries.pop("release.txt")))
            if installed and version_parts(version) <= version_parts(installed):
                raise ValueError("The update must be newer than the installed release.")
            for name, entry in entries.items():
                target = destination / name
                target.parent.mkdir(parents=True, exist_ok=True)
                with archive.open(entry) as data, target.open("xb") as output:
                    copyfileobj(data, output)
            return version


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--framework-dependent-only", action="store_true",
                        help="sign an update for an existing framework-dependent installation")
    parser.add_argument("--macos-package", action="store_true",
                        help="sign a native paired macOS installer with the existing release key")
    parser.add_argument("platform", choices=("linux-x64", "linux-arm64", "osx-x64", "osx-arm64"))
    parser.add_argument("version")
    parser.add_argument("publish", type=Path)
    parser.add_argument("signing_key", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()

    if not valid_version(args.version):
        parser.error("Use a three-part release version such as 0.2.0.")
    publish = args.publish.resolve()
    output = args.output.resolve()
    if output.is_relative_to(publish):
        parser.error("Place the update ZIP outside the publish directory.")
    if args.macos_package:
        if not args.platform.startswith("osx-") or args.framework_dependent_only:
            parser.error("Use a paired osx target for a native macOS installer.")
        package = publish / "installer" / args.platform / "SoloTerm.pkg"
        if list(payload_files(publish)) != [(f"payload/installer/{args.platform}/SoloTerm.pkg", package)]:
            parser.error("Provide only the exact native installer under installer/TARGET/SoloTerm.pkg.")
        with package.open("rb") as content:
            if content.read(4) != b"xar!":
                parser.error("The native installer is not a flat macOS package.")
    else:
        if not args.platform.startswith("linux-"):
            parser.error("Use --macos-package for a native macOS installer.")
        managed = publish / "managed"
        for name in ("SoloUI.Terminal.dll", "SoloUI.Terminal.deps.json", "SoloUI.Terminal.runtimeconfig.json"):
            if (managed / name).stat().st_size == 0:
                parser.error(f"The managed publish file {name} is empty.")
        native_files = [publish / "framework-dependent" / args.platform / "soloterm",
                        publish / "common" / args.platform / "soloui-pty"]
        native_aot = publish / "native-aot"
        if args.framework_dependent_only:
            if native_aot.exists() or native_aot.is_symlink():
                parser.error("A framework-dependent-only update must omit the NativeAOT payload.")
        else:
            native_files.append(native_aot / args.platform / "soloterm")
        check_native(args.platform, native_files)

    with tempfile.TemporaryDirectory(dir=output.parent) as scratch:
        staging = Path(scratch) / "update.zip"
        with ZipFile(staging, "w", compression=ZIP_DEFLATED) as archive:
            archive.writestr("release.txt", f"{args.platform}\n{args.version}\n")
            for name, source in payload_files(publish):
                archive.write(source, name)
            if args.macos_package:
                detached = subprocess.run(["openssl", "dgst", "-sha256", "-sign", str(args.signing_key.resolve()),
                                           str(package)], check=True, stdout=subprocess.PIPE).stdout
                archive.writestr(f"payload/installer/{args.platform}/SoloTerm.pkg.sig", detached)
        with ZipFile(staging, "r") as archive:
            signature = sign(archive, args.signing_key.resolve())
        with ZipFile(staging, "a") as archive:
            archive.writestr("SIGNATURE.txt", signature)
        output.hardlink_to(staging)


if __name__ == "__main__":
    try:
        if len(sys.argv) == 6 and sys.argv[1] == "--verify-install":
            print(verify_install(*map(Path, sys.argv[2:])))
        elif len(sys.argv) == 5 and sys.argv[1] == "--unpack-update":
            print(verify_and_unpack(Path(sys.argv[2]), sys.argv[3], Path(sys.argv[4])))
        else:
            main()
    except (BadZipFile, RuntimeError, ValueError, OSError) as failure:
        sys.exit(f"soloterm release: {failure}")
