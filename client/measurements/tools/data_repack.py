#!/usr/bin/env python3
"""Reversible post-build repacking of WebGL .data.br (UnityFS blocks + IL2CPP global-metadata.dat).

1. Unpacks internal LZ4/LZ4HC blocks of `data.unity3d` (UnityFS v9) so outer Brotli -q 11
   compresses the raw serialized assets directly.
2. Applies a lossless, DP-selected per-table layout transform to `Il2CppData/Metadata/global-metadata.dat`
   (keeping row-major whenever transposition does not shrink a table, keeping multi-byte categorical IDs
   intact, and using unsigned / zigzag / sentinel-skipping multi-byte deltas on monotonic fields), injects
   the inverse decoder into `*.loader.js` right before `m.FS_createDataFile(f,null,h,`, and verifies
   byte-for-byte round-trip by running the exact shipped JS decoder in Node.
"""
import ctypes
import glob
import json
import os
import struct
import subprocess
from pathlib import Path

META_NAME = b'Il2CppData/Metadata/global-metadata.dat'
ARCHIVE_NAME = b'data.unity3d'
LOADER_HOOK = b'm.FS_createDataFile(f,null,h,'

# Transform opcodes shared with the JS decoder:
#   0: raw byte-split (k separate byte planes)
#   1: bdelta (k=1 byte delta)
#   2: keep (k bytes interleaved intact — preserves multi-byte ID correlations)
#   3: ud (k-byte unsigned delta, byte-split)
#   4: zd (k-byte zigzag signed delta, byte-split)
#   5: udk (k-byte unsigned delta, interleaved)
#   6: zdk (k-byte zigzag signed delta, interleaved)
#   7: su (k-byte sentinel-skipping unsigned delta, byte-split; sentinel = 2^(8k)-1)
#   8: sz (k-byte sentinel-skipping zigzag delta, byte-split; sentinel = 2^(8k)-1)
OP_RAW = 0
OP_BDELTA = 1
OP_KEEP = 2
OP_UD = 3
OP_ZD = 4
OP_UDK = 5
OP_ZDK = 6
OP_SU = 7
OP_SZ = 8


class DataRepackError(Exception):
    pass


def _br_size(data, quality=6):
    return len(subprocess.run(['brotli', '-c', '-q', str(quality)], input=data, stdout=subprocess.PIPE, check=True).stdout)


def _cstr(data, pos):
    end = data.index(0, pos)
    return data[pos:end], end + 1


def _lz4_decompress(block, raw_size):
    buf = ctypes.create_string_buffer(raw_size)
    lib = ctypes.CDLL('liblz4.so.1')
    n = lib.LZ4_decompress_safe(block, buf, len(block), raw_size)
    if n != raw_size:
        raise DataRepackError(f'LZ4_decompress_safe returned {n}, expected {raw_size}')
    return buf.raw


def _unityfs_payload(src):
    if not src.startswith(b'UnityFS\0\0\0\0\x09'):
        raise DataRepackError('Expected UnityFS v9')
    _, p = _cstr(src, 12)
    _, p = _cstr(src, p)
    size, packed, length, flags = struct.unpack_from('>QIII', src, p)
    if size != len(src) or (flags & 0x3F) not in (2, 3):
        raise DataRepackError(f'Unsupported UnityFS header: size={size}/{len(src)} flags={flags:#x}')
    offset = (p + 35) & ~15
    table = _lz4_decompress(src[offset : offset + packed], length)
    (blocks,) = struct.unpack_from('>I', table, 16)
    data_start = (offset + packed + 15) & ~15
    out = bytearray()
    for i in range(blocks):
        raw_len, comp_len, mode, rel = struct.unpack_from('>IIHQ', table, 20 + 18 * i)
        chunk = src[data_start + rel : data_start + rel + comp_len]
        compression = mode & 0x3F
        if compression == 0:
            if comp_len != raw_len:
                raise DataRepackError(f'Uncompressed UnityFS block mismatch: {comp_len} != {raw_len}')
            out.extend(chunk)
        elif compression in (2, 3):
            out.extend(_lz4_decompress(chunk, raw_len))
        else:
            raise DataRepackError(f'Unsupported UnityFS block compression {compression}')
    return bytes(out)


def unpack_unityfs_blocks(src):
    """Rewrite a UnityFS v9 archive so its data blocks are stored uncompressed (outer Brotli compresses better)."""
    if not src.startswith(b'UnityFS\0\0\0\0\x09'):
        raise DataRepackError('Expected UnityFS v9')
    _, p = _cstr(src, 12)
    _, p = _cstr(src, p)
    size, packed, length, flags = struct.unpack_from('>QIII', src, p)
    if size != len(src) or flags != 0x243:
        raise DataRepackError(f'Unsupported UnityFS v9 layout: size={size}/{len(src)} flags={flags:#x}')
    offset = (p + 35) & ~15
    table = bytearray(_lz4_decompress(src[offset : offset + packed], length))
    raw = _unityfs_payload(src)
    (blocks,) = struct.unpack_from('>I', table, 16)
    payload = bytearray()
    position = 0
    for i in range(blocks):
        q = 20 + 18 * i
        n, _, mode, _ = struct.unpack_from('>IIHQ', table, q)
        struct.pack_into('>IIHQ', table, q, n, n, mode & ~63, len(payload))
        payload.extend(raw[position : position + n])
        payload.extend(bytes(-n % 16))
        position += n
    buf = ctypes.create_string_buffer(2 * length)
    count = ctypes.CDLL('liblz4.so.1').LZ4_compress_HC(bytes(table), buf, length, len(buf), 12)
    if count <= 0 or position != len(raw):
        raise DataRepackError('Failed to rewrite UnityFS block table')
    head = bytearray(src[:offset]) + buf.raw[:count]
    head.extend(bytes(-len(head) % 16))
    struct.pack_into('>QI', head, p, len(head) + len(payload), count)
    rebuilt = bytes(head + payload)
    if _unityfs_payload(rebuilt) != raw:
        raise DataRepackError('UnityFS payload round-trip mismatch')
    return rebuilt


def _encode_chunk(data, start, size, count, width, pos, k):
    """Evaluate candidate lossless encodings for columns [pos, pos+k) and return (cost, op, bytes)."""
    cands = []
    if k > 1:
        packed = bytearray(count * k)
        for r in range(count):
            packed[r * k : (r + 1) * k] = data[start + r * width + pos : start + r * width + pos + k]
        cands.append((OP_KEEP, bytes(packed)))

    cols_raw = [data[start + pos + b : start + size : width] for b in range(k)]
    cands.append((OP_RAW, b''.join(cols_raw)))

    if k == 1:
        col = cols_raw[0]
        cands.append((OP_BDELTA, bytes((x - y) & 255 for x, y in zip(col, b'\0' + col))))
    else:
        vals = [
            int.from_bytes(data[start + r * width + pos : start + r * width + pos + k], 'little')
            for r in range(count)
        ]
        mask = (1 << (8 * k)) - 1
        sign = 1 << (8 * k - 1)
        ud = bytearray(count * k)
        zd = bytearray(count * k)
        udk = bytearray(count * k)
        zdk = bytearray(count * k)
        has_sentinel = mask in vals
        su_ok = has_sentinel
        sz_ok = has_sentinel
        su = bytearray(count * k) if has_sentinel else None
        sz = bytearray(count * k) if has_sentinel else None
        prev = 0
        prev_s = 0
        for r, v in enumerate(vals):
            diff = (v - prev) & mask
            sdiff = diff - (mask + 1) if diff >= sign else diff
            zz = ((sdiff << 1) ^ (sdiff >> (8 * k - 1))) & mask
            prev = v
            if su_ok or sz_ok:
                if v == mask:
                    sv_u = mask
                    sv_z = mask
                else:
                    sd = (v - prev_s) & mask
                    ss = sd - (mask + 1) if sd >= sign else sd
                    sv_u = sd
                    sv_z = ((ss << 1) ^ (ss >> (8 * k - 1))) & mask
                    if sv_u == mask:
                        su_ok = False
                    if sv_z == mask:
                        sz_ok = False
                    prev_s = v
            else:
                sv_u = sv_z = 0
            for b in range(k):
                ub = (diff >> (8 * b)) & 255
                zb = (zz >> (8 * b)) & 255
                ud[b * count + r] = ub
                zd[b * count + r] = zb
                udk[r * k + b] = ub
                zdk[r * k + b] = zb
                if su_ok:
                    su[b * count + r] = (sv_u >> (8 * b)) & 255
                if sz_ok:
                    sz[b * count + r] = (sv_z >> (8 * b)) & 255
        cands.append((OP_UD, bytes(ud)))
        cands.append((OP_ZD, bytes(zd)))
        cands.append((OP_UDK, bytes(udk)))
        cands.append((OP_ZDK, bytes(zdk)))
        if su_ok:
            cands.append((OP_SU, bytes(su)))
        if sz_ok:
            cands.append((OP_SZ, bytes(sz)))

    best_cost, best_op, best_bytes = 10**12, OP_RAW, b''
    for op, payload in cands:
        cost = _br_size(payload, quality=6)
        if cost < best_cost:
            best_cost, best_op, best_bytes = cost, op, payload
    return best_cost, best_op, best_bytes


def transform_metadata(data):
    """Losslessly transform IL2CPP global-metadata.dat tables and return (transformed_bytes, version, plan)."""
    if len(data) < 20:
        raise DataRepackError('global-metadata.dat too small')
    sanity, version, first_off = struct.unpack_from('<III', data, 0)
    if sanity != 0xFAB11BAF or first_off < 20 or (first_off - 8) % 12 != 0 or first_off > len(data):
        raise DataRepackError(f'Unsupported IL2CPP metadata header: sanity={sanity:#x} ver={version} first_off={first_off}')

    out = bytearray(data)
    plan = []
    for offset in range(8, first_off, 12):
        start, size, count = struct.unpack_from('<III', data, offset)
        if not count or size % count or size <= count:
            continue
        width = size // count
        if start < first_off or start + size > len(data) or width > 256:
            raise DataRepackError(f'Invalid metadata table at header {offset}: start={start} size={size} count={count}')
        raw_cost = _br_size(data[start : start + size], quality=6)
        dp = [(10**12, [])] * (width + 1)
        dp[0] = (0, [])
        for i in range(width):
            if dp[i][0] >= 10**12:
                continue
            for k in (1, 2, 3, 4):
                if i + k <= width:
                    cost, op, payload = _encode_chunk(data, start, size, count, width, i, k)
                    if dp[i][0] + cost < dp[i + k][0]:
                        dp[i + k] = (dp[i][0] + cost, dp[i][1] + [(k, op, payload)])
        candidate = b''.join(item[2] for item in dp[width][1])
        if _br_size(candidate, quality=6) < raw_cost:
            out[start : start + size] = candidate
            # Merge adjacent identical OP_RAW chunks to keep the plan compact.
            ops = []
            for k, op, _ in dp[width][1]:
                if op == OP_RAW and ops and ops[-1][1] == OP_RAW:
                    ops[-1] = [ops[-1][0] + k, OP_RAW]
                else:
                    ops.append([k, op])
            plan.append([start, count, width, ops])
    return bytes(out), version, plan


def build_decoder_js(version, plan):
    """Build compact ES decoder injected before Unity's m.FS_createDataFile(f,null,h,...)."""
    plan_json = json.dumps(plan, separators=(',', ':'))
    lines = [
        'if(f.endsWith("global-metadata.dat")){',
        'let v=new DataView(h.buffer,h.byteOffset,h.length);',
        f'if(v.getUint32(4,true)!=={int(version)})throw Error("metadata version");',
        f'for(let[o,n,w,s]of {plan_json}){{',
        'let x=h.slice(o,o+n*w),p=0,c=0;',
        'for(let[k,t]of s){',
        'let m=k===4?4294967295:(1<<(8*k))-1,a=0;',
        'if(t===2){for(let j=0;j<n;j++){let q=p+j*k,d=o+j*w+c;for(let b=0;b<k;b++)h[d+b]=x[q+b]}}',
        'else if(t===0){for(let b=0;b<k;b++)for(let j=0;j<n;j++)h[o+j*w+c+b]=x[p+b*n+j]}',
        'else if(t===1){for(let j=0;j<n;j++)h[o+j*w+c]=(a=(a+x[p+j])&255)}',
        'else{let K=t===5||t===6,Z=t===4||t===6||t===8,S=t===7||t===8;',
        'for(let j=0;j<n;j++){let u=0;',
        'if(K)for(let b=0;b<k;b++)u|=x[p+j*k+b]<<(8*b);',
        'else for(let b=0;b<k;b++)u|=x[p+b*n+j]<<(8*b);',
        'u>>>=0;let r;',
        'if(S&&u===m)r=m;',
        'else{let d=Z?((u>>>1)^-(u&1))>>>0:u;a=(a+d)>>>0;if(k<4)a&=m;r=a}',
        'let d=o+j*w+c;for(let b=0;b<k;b++)h[d+b]=(r>>>(8*b))&255}}',
        'p+=k*n;c+=k}}}',
    ]
    return ''.join(lines)


def verify_decoder_roundtrip(original, transformed, decoder_js):
    """Execute the exact shipped JS decoder in Node and assert byte-for-byte restoration."""
    script = (
        'const f="global-metadata.dat",h=new Uint8Array(require("fs").readFileSync(0));'
        + decoder_js
        + 'process.stdout.write(h);'
    )
    restored = subprocess.run(['node', '-e', script], input=transformed, stdout=subprocess.PIPE, check=True).stdout
    if restored != original:
        first = next((i for i, (a, b) in enumerate(zip(original, restored)) if a != b), min(len(original), len(restored)))
        raise DataRepackError(f'Metadata JS decoder round-trip failed at byte {first} (len {len(restored)} vs {len(original)})')


def _data_entries(content):
    magic = b'UnityWebData1.0\0'
    if not content.startswith(magic):
        raise DataRepackError('Not a UnityWebData1.0 container')
    offset = len(magic)
    header = struct.unpack_from('<I', content, offset)[0]
    offset += 4
    entries = []
    while offset < header:
        start, size, length = struct.unpack_from('<III', content, offset)
        offset += 12
        name = content[offset : offset + length]
        offset += length
        entries.append((name, content[start : start + size]))
    return entries


def _pack_data(entries):
    magic = b'UnityWebData1.0\0'
    header = len(magic) + 4 + sum(12 + len(name) for name, _ in entries)
    table, body, start = bytearray(), bytearray(), header
    for name, data in entries:
        table += struct.pack('<III', start, len(data), len(name)) + name
        body += data
        start += len(data)
    return magic + struct.pack('<I', header) + bytes(table) + bytes(body)


def repack_build(build_dir, *, unpack_unityfs=True, transform_meta=True):
    """Repack Build/*.data.br and inject the metadata decoder into Build/*.loader.js in-place."""
    data_paths = glob.glob(os.path.join(build_dir, '*.data.br'))
    loader_paths = glob.glob(os.path.join(build_dir, '*.loader.js'))
    if len(data_paths) != 1 or len(loader_paths) != 1:
        raise DataRepackError(f'Expected one .data.br and one .loader.js in {build_dir}, found {data_paths} and {loader_paths}')
    data_path, loader_path = data_paths[0], loader_paths[0]

    data_br_before = os.path.getsize(data_path)
    loader_before = os.path.getsize(loader_path)
    raw_container = subprocess.run(['brotli', '-d', '-c', data_path], stdout=subprocess.PIPE, check=True).stdout
    entries = _data_entries(raw_container)
    files = dict(entries)
    if len(files) != len(entries):
        raise DataRepackError('Duplicate entries in UnityWebData container')

    unityfs_stats = None
    if unpack_unityfs and ARCHIVE_NAME in files:
        orig_du = files[ARCHIVE_NAME]
        new_du = unpack_unityfs_blocks(orig_du)
        br_before = _br_size(orig_du, quality=11)
        br_after = _br_size(new_du, quality=11)
        if br_after < br_before:
            files[ARCHIVE_NAME] = new_du
            unityfs_stats = {'brotliBefore': br_before, 'brotliAfter': br_after}

    meta_stats = None
    loader_bytes = Path(loader_path).read_bytes()
    if transform_meta and META_NAME in files:
        orig_meta = files[META_NAME]
        new_meta, version, plan = transform_metadata(orig_meta)
        decoder_js = build_decoder_js(version, plan)
        verify_decoder_roundtrip(orig_meta, new_meta, decoder_js)
        if loader_bytes.count(LOADER_HOOK) != 1:
            raise DataRepackError('Expected one FS_createDataFile hook in loader.js')
        br_before = _br_size(orig_meta, quality=11)
        br_after = _br_size(new_meta, quality=11)
        if br_after + len(decoder_js.encode()) < br_before:
            files[META_NAME] = new_meta
            loader_bytes = loader_bytes.replace(LOADER_HOOK, decoder_js.encode() + LOADER_HOOK)
            meta_stats = {
                'version': version,
                'tablesTransformed': len(plan),
                'decoderBytes': len(decoder_js.encode()),
                'brotliBefore': br_before,
                'brotliAfter': br_after,
            }

    ordered = [(name, files[name]) for name, _ in entries]
    packed_container = _pack_data(ordered)
    compressed = subprocess.run(['brotli', '-c', '-q', '11'], input=packed_container, stdout=subprocess.PIPE, check=True).stdout
    Path(data_path).write_bytes(compressed)
    Path(loader_path).write_bytes(loader_bytes)

    stats = {
        'dataBrotliBefore': data_br_before,
        'dataBrotliAfter': len(compressed),
        'loaderBefore': loader_before,
        'loaderAfter': len(loader_bytes),
        'unityfs': unityfs_stats,
        'metadata': meta_stats,
    }
    print(
        f'Repacked {os.path.basename(data_path)}: {data_br_before // 1024} -> {len(compressed) // 1024} KiB brotli '
        f'({(len(compressed) - data_br_before) / 1024:+.1f} KiB; loader {loader_before} -> {len(loader_bytes)} B)',
        flush=True,
    )
    return stats
