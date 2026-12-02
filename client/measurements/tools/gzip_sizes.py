#!/usr/bin/env python3
"""The gzip sizes of the last builds of measured projects: what a CDN that serves gzip only (the games on Reddit)
sends. Each file of Build/ unpacked and compressed with gzip -9, as measure.py records it in the "gzip" field of new
results; this reads the builds, so it also gives the numbers of results measured before that field.

Usage: tools/gzip_sizes.py <version>-<variant> ...   e.g. 7000.0.0a21-aggressive-lean 7000.0.0a23-aggressive-lean
Prints KiB per kind (wasm, data, framework.js, loader.js) and the total, then the difference of each project to the
first one.
"""
import glob
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import measure  # noqa: E402

KINDS = ('wasm', 'data', 'framework', 'loader')


def sizes(name):
    build = os.path.join(measure.ROOT, 'projects', name, 'Build-WebGL', 'Build')
    paths = sorted(glob.glob(os.path.join(build, '*')))
    if not paths:
        sys.exit(f'no build in {build}')
    result = dict.fromkeys(KINDS, 0)
    for path in paths:
        kind = measure.file_kind(os.path.basename(path))
        if kind in result:
            result[kind] += measure.gzip_size(measure.decompress(path))
    result['total'] = sum(result.values())
    return result


def main():
    names = sys.argv[1:]
    if not names:
        sys.exit(__doc__)
    rows = [(name, sizes(name)) for name in names]
    columns = KINDS + ('total',)
    width = max(len(name) for name in names)
    print(f'{"gzip KiB":<{width}} ' + ' '.join(f'{column:>10}' for column in columns))
    for name, row in rows:
        print(f'{name:<{width}} ' + ' '.join(f'{row[column] / 1024:>10,.1f}' for column in columns))
    first = rows[0][1]
    for name, row in rows[1:]:
        print(f'{name + " - first":<{width}} ' + ' '.join(f'{(row[column] - first[column]) / 1024:>+10,.1f}' for column in columns))


if __name__ == '__main__':
    main()
