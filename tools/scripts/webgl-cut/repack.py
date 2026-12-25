"""Reversible UnityFS / IL2CPP packing for local Unity 7 players. Never edits the original."""

import argparse
import ctypes
import json
import struct
import subprocess
import sys
from pathlib import Path

_MEASURE = Path(__file__).resolve().parents[3] / "client/measurements/tools"
if str(_MEASURE) not in sys.path:
    sys.path.insert(0, str(_MEASURE))

from player import copy_build, data_entries, pack_data, read, replace, sha, webdata
import builtin_resources
import data_repack

META = b"Il2CppData/Metadata/global-metadata.dat"
ARCHIVE = b"data.unity3d"
BUILTIN_RESOURCES = builtin_resources.NAME.encode()


def uncompressed_blocks(src):
    # UnityFS v9 has 18-byte block records, with a 64-bit offset into the aligned payload.
    if not src.startswith(b"UnityFS\0\0\0\0\x09"):
        raise ValueError("Expected UnityFS 9")
    _, p = webdata.cstr(src, 12)
    version, p = webdata.cstr(src, p)
    size, packed, length, flags = struct.unpack_from(">QIII", src, p)
    if not version.startswith(b"7000.0.0") or size != len(src) or flags != 0x243:
        raise ValueError((version, size, len(src), flags))
    offset = (p + 35) & ~15
    table = bytearray(webdata.lz4_block(src[offset : offset + packed], length))
    raw = webdata.unityfs(src)
    (blocks,) = struct.unpack_from(">I", table, 16)
    payload = bytearray()
    position = 0
    for i in range(blocks):
        q = 20 + 18 * i
        n, _, mode, _ = struct.unpack_from(">IIHQ", table, q)
        struct.pack_into(">IIHQ", table, q, n, n, mode & ~63, len(payload))
        payload.extend(raw[position : position + n])
        payload.extend(bytes(-n % 16))
        position += n
    buf = ctypes.create_string_buffer(2 * length)
    count = ctypes.CDLL("liblz4.so.1").LZ4_compress_HC(
        bytes(table), buf, length, len(buf), 12
    )
    if count <= 0 or position != len(raw):
        raise ValueError("Invalid rewritten block table")
    head = bytearray(src[:offset]) + buf.raw[:count]
    head.extend(bytes(-len(head) % 16))
    struct.pack_into(">QI", head, p, len(head) + len(payload), count)
    return bytes(head + payload)


def transpose(data):
    out, version, plan = data_repack.transform_metadata(data)
    return out, version, plan


def pack(source, target, mode, loader_br, *, entries=None, drop_data=None, drop_builtin_resources=None):
    if entries is None:
        entries = data_entries(read(source, ".data.br"))
    files = dict(entries)
    if len(files) != len(entries):
        raise ValueError("Duplicate entry")
    if drop_data:
        drop_keys = [name.encode() if isinstance(name, str) else name for name in drop_data]
        missing = [k.decode() for k in drop_keys if k not in files]
        if missing:
            raise ValueError(f"drop_data entries not found in .data.br: {missing}")
        for k in drop_keys:
            dropped_size = len(files.pop(k))
            print(f"[repack] Dropped data entry: {k.decode()} ({dropped_size:,} B raw)")
    if drop_builtin_resources:
        if BUILTIN_RESOURCES not in files:
            raise ValueError(f"Missing {builtin_resources.NAME} in .data.br")
        before_len = len(files[BUILTIN_RESOURCES])
        files[BUILTIN_RESOURCES], dropped_objs = builtin_resources.drop(
            files[BUILTIN_RESOURCES], list(drop_builtin_resources)
        )
        print(
            f"[repack] Dropped {len(dropped_objs)} objects from {builtin_resources.NAME}: "
            f"{before_len:,} -> {len(files[BUILTIN_RESOURCES]):,} B raw"
        )
    if mode in ("bundle", "both"):
        files[ARCHIVE] = uncompressed_blocks(files[ARCHIVE])
    loader = read(source, ".loader.js")
    if mode in ("metadata", "both"):
        files[META], version, plan = transpose(files[META])
        decoder = data_repack.build_decoder_js(version, plan)
        hook = b"m.FS_createDataFile(f,null,h,"
        if loader.count(hook) != 1:
            raise ValueError("Unsupported Unity loader")
        loader = loader.replace(hook, decoder.encode() + hook)
        # Execute precisely the decoder that ships, with a Uint8Array view as in Unity.
        data_repack.verify_decoder_roundtrip(dict(entries)[META], files[META], decoder)
    copy_build(source, target)
    replace(target, ".data.br", pack_data(files.items()))
    if loader_br or mode in ("metadata", "both"):
        replace(
            target,
            ".loader.js",
            loader,
            new_suffix=".loader.js.br" if loader_br else None,
        )
    if data_entries(read(target, ".data.br")) != list(files.items()):
        raise ValueError("Container round trip failed")
    if webdata.unityfs(files[ARCHIVE]) != webdata.unityfs(dict(entries)[ARCHIVE]):
        raise ValueError("UnityFS payload changed")
    print(
        json.dumps(
            {
                name.decode(): sha(webdata.unityfs(data) if name == ARCHIVE else data)
                for name, data in files.items()
            }
        )
    )


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("source", type=Path)
    cli.add_argument("target", type=Path)
    cli.add_argument("mode", choices=["bundle", "metadata", "both", "brotli"])
    cli.add_argument("--loader-br", action="store_true")
    cli.add_argument("--drop-data", action="append", default=[])
    cli.add_argument("--drop-builtin-resources", action="append", default=[])
    args = cli.parse_args()
    pack(
        args.source,
        args.target,
        args.mode,
        args.loader_br,
        drop_data=args.drop_data or None,
        drop_builtin_resources=args.drop_builtin_resources or None,
    )
