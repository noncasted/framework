"""Unit tests for tools/data_repack.py."""
import os
import struct
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import data_repack  # noqa: E402


def _make_synthetic_metadata(version=113):
    """Build a valid synthetic global-metadata.dat covering monotonic, signed, sentinel, and categorical columns."""
    header_size = 8 + 12 * 3  # 3 tables
    # Table 0: width=12, 200 rows:
    #   [0..4): monotonic uint32 offsets (+17 per row)
    #   [4..6): sentinel-heavy uint16 (0xFFFF on even rows, monotonic on odd rows)
    #   [6..8): small signed oscillating uint16 (zigzag delta)
    #   [8..10): categorical 2-byte IDs repeating in pairs (keep2)
    #   [10..12): flags/bytes
    t0 = bytearray()
    off = 100
    sent_v = 10
    osc = 500
    cats = [0x5E9F, 0x1234, 0x5E9F, 0xABCD]
    for r in range(200):
        off += 17 + (r % 5)
        sv = 0xFFFF if (r % 3 != 0) else (sent_v := sent_v + 2)
        osc = (osc + (3 if r % 2 == 0 else -2)) & 0xFFFF
        cat = cats[r % len(cats)]
        t0 += struct.pack('<IHHHBB', off, sv, osc, cat, r & 7, 0x80)

    # Table 1: width=4, 150 rows: sentinel uint32 (0xFFFFFFFF) mixed with signed zigzag deltas
    t1 = bytearray()
    cur = 10000
    for r in range(150):
        if r % 4 == 0:
            val = 0xFFFFFFFF
        else:
            cur = (cur + (5 if r % 2 == 0 else -3)) & 0xFFFFFFFF
            val = cur
        t1 += struct.pack('<I', val)

    # Table 2: variable-length blob (count=0 -> skipped)
    t2 = b'hello\0world\0metadata\0'

    o0 = header_size
    o1 = o0 + len(t0)
    o2 = o1 + len(t1)
    hdr = struct.pack(
        '<II III III III',
        0xFAB11BAF,
        version,
        o0, len(t0), 200,
        o1, len(t1), 150,
        o2, len(t2), 0,
    )
    return bytes(hdr) + bytes(t0) + bytes(t1) + t2


class DataRepackTests(unittest.TestCase):
    def test_synthetic_metadata_roundtrip_via_node(self):
        original = _make_synthetic_metadata(version=113)
        transformed, version, plan = data_repack.transform_metadata(original)
        self.assertEqual(version, 113)
        self.assertGreaterEqual(len(plan), 1)
        decoder = data_repack.build_decoder_js(version, plan)
        data_repack.verify_decoder_roundtrip(original, transformed, decoder)

    def test_all_opcodes_roundtrip_explicitly(self):
        """Force every single opcode (0..8) through the JS decoder for k=1,2,3,4."""
        rows = 64
        # Build 1 table of width 25 bytes exercising all opcodes:
        # k=1 raw(0), k=1 bdelta(1), k=2 keep(2), k=2 ud(3), k=2 zd(4),
        # k=3 udk(5), k=3 zdk(6), k=2 su(7), k=4 sz(8), k=4 su(7), k=1 raw(0) -> sum=25
        spec = [
            (1, data_repack.OP_RAW),
            (1, data_repack.OP_BDELTA),
            (2, data_repack.OP_KEEP),
            (2, data_repack.OP_UD),
            (2, data_repack.OP_ZD),
            (3, data_repack.OP_UDK),
            (3, data_repack.OP_ZDK),
            (2, data_repack.OP_SU),
            (4, data_repack.OP_SZ),
            (4, data_repack.OP_SU),
            (1, data_repack.OP_RAW),
        ]
        width = sum(k for k, _ in spec)
        table = bytearray()
        for r in range(rows):
            row = bytearray()
            row.append((r * 37) & 0xFF)
            row.append((r * 13) & 0xFF)
            row += struct.pack('<H', (r * 257) & 0xFFFF)
            row += struct.pack('<H', (1000 + r * 70) & 0xFFFF)
            row += struct.pack('<H', (30000 + (50 if r % 2 == 0 else -40) * (r % 5)) & 0xFFFF)
            row += ((r * 1000) & 0xFFFFFF).to_bytes(3, 'little')
            row += ((500000 + ((-700) if r % 3 == 0 else 400) * r) & 0xFFFFFF).to_bytes(3, 'little')
            row += struct.pack('<H', 0xFFFF if r % 2 == 0 else (10 + r * 3))
            row += struct.pack('<I', 0xFFFFFFFF if r % 3 == 0 else (100000 + (-15 if r % 2 else 25) * r))
            row += struct.pack('<I', 0xFFFFFFFF if r % 4 == 0 else (500 + r * 11))
            row.append(r & 0xFF)
            self.assertEqual(len(row), width)
            table += row

        header_size = 8 + 12
        original = struct.pack('<II III', 0xFAB11BAF, 112, header_size, len(table), rows) + bytes(table)

        # Manually encode each chunk with its specific opcode
        enc = bytearray()
        pos = 0
        for k, op in spec:
            if op == data_repack.OP_KEEP:
                for r in range(rows):
                    enc += table[r * width + pos : r * width + pos + k]
            elif op == data_repack.OP_RAW:
                for b in range(k):
                    enc += table[pos + b : len(table) : width]
            elif op == data_repack.OP_BDELTA:
                col = table[pos : len(table) : width]
                enc += bytes((x - y) & 255 for x, y in zip(col, b'\0' + col))
            else:
                vals = [int.from_bytes(table[r * width + pos : r * width + pos + k], 'little') for r in range(rows)]
                mask = (1 << (8 * k)) - 1
                sign = 1 << (8 * k - 1)
                buf = bytearray(rows * k)
                prev = 0
                for r, v in enumerate(vals):
                    if op in (data_repack.OP_SU, data_repack.OP_SZ) and v == mask:
                        out_v = mask
                    else:
                        diff = (v - prev) & mask
                        prev = v
                        if op in (data_repack.OP_ZD, data_repack.OP_ZDK, data_repack.OP_SZ):
                            sdiff = diff - (mask + 1) if diff >= sign else diff
                            out_v = ((sdiff << 1) ^ (sdiff >> (8 * k - 1))) & mask
                        else:
                            out_v = diff
                    for b in range(k):
                        byte = (out_v >> (8 * b)) & 255
                        if op in (data_repack.OP_UDK, data_repack.OP_ZDK):
                            buf[r * k + b] = byte
                        else:
                            buf[b * rows + r] = byte
                enc += buf
            pos += k

        transformed = original[:header_size] + bytes(enc)
        plan = [[header_size, rows, width, [[k, op] for k, op in spec]]]
        decoder = data_repack.build_decoder_js(112, plan)
        data_repack.verify_decoder_roundtrip(original, transformed, decoder)

    def test_version_mismatch_throws(self):
        original = _make_synthetic_metadata(version=113)
        transformed, _, plan = data_repack.transform_metadata(original)
        bad_decoder = data_repack.build_decoder_js(112, plan)
        with self.assertRaises(Exception):
            data_repack.verify_decoder_roundtrip(original, transformed, bad_decoder)


if __name__ == '__main__':
    unittest.main()
