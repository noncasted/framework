"""The objects of 'Resources/unity default resources' in the .data file of a WebGL build: the built-in resources the
engine ships with every player whatever the game uses (the primitive meshes of GameObject.CreatePrimitive, the legacy
font, the watermark textures of the trial, educational and development players, the IMGUI skin, a few shaders).

The file is a SerializedFile of format 22 or later, little endian, without type trees. drop() writes it again without
the objects whose class and name match a pattern: only the object table and the data change, the types, the script
types and the externals stay. A dropped object is gone for the player: a reference to it reads as missing and
GetBuiltinResource returns null.

Usage: tools/builtin_resources.py <build dir>   lists the objects of the file in the build
"""
import fnmatch
import glob
import os
import struct
import sys

NAME = 'Resources/unity default resources'
CLASSES = {21: 'Material', 28: 'Texture2D', 43: 'Mesh', 48: 'Shader', 72: 'ComputeShader', 114: 'MonoBehaviour',
           115: 'MonoScript', 128: 'Font'}
HEADER = 48


class ResourcesError(Exception):
    pass


def objects(content):
    """(path id, class name, object name, size) of every object of the file."""
    layout = parse(content)
    return [(path_id, class_name(layout['types'][type_index]), object_name(content, layout['data'] + start), size)
            for path_id, start, size, type_index in layout['objects']]


def drop(content, patterns):
    """The file without the objects matching a pattern "<class>:<name glob>" (e.g. "Mesh:*", "Texture2D:UnityWatermark-*"),
    and the names of the dropped objects. A pattern that matches nothing raises: the file of another Unity version
    differs."""
    layout = parse(content)
    matched, kept, dropped = set(), [], []
    for path_id, start, size, type_index in layout['objects']:
        label = f'{class_name(layout["types"][type_index])}:{object_name(content, layout["data"] + start)}'
        hits = [pattern for pattern in patterns if fnmatch.fnmatchcase(label, pattern)]
        matched.update(hits)
        if hits:
            dropped.append(label)
        else:
            kept.append((path_id, start, size, type_index))
    unmatched = [pattern for pattern in patterns if pattern not in matched]
    if unmatched:
        raise ResourcesError(f'no object of {NAME} matches {unmatched}')

    metadata = bytearray(content[HEADER:layout['table']]) + struct.pack('<i', len(kept))
    data, table = bytearray(), []
    for path_id, start, size, type_index in kept:
        data += bytes(-len(data) % 8)
        table.append((path_id, len(data), size, type_index))
        data += content[layout['data'] + start:layout['data'] + start + size]
    for entry in table:
        metadata += bytes(-(HEADER + len(metadata)) % 4)
        metadata += struct.pack('<qqIi', *entry)
    metadata += content[layout['rest']:HEADER + layout['metadata']]
    data_offset = HEADER + len(metadata) + (-(HEADER + len(metadata)) % 16)
    result = bytearray(content[:HEADER]) + metadata
    result += bytes(data_offset - len(result)) + data
    struct.pack_into('>IQQ', result, 20, len(metadata), len(result), data_offset)
    return bytes(result), dropped


def parse(content):
    """Offsets of the parts of the file: the metadata size, the types (class ids), the object table and what follows it
    (script types, externals, reference types, user information), the data."""
    version = struct.unpack_from('>I', content, 8)[0]
    if version < 22 or content[16] != 0:
        raise ResourcesError(f'{NAME}: format {version}, endianness {content[16]}: only 22+ little endian is read')
    metadata, _, data = struct.unpack_from('>IQQ', content, 20)
    position = content.index(b'\0', HEADER) + 1 + 4
    if content[position]:
        raise ResourcesError(f'{NAME} has type trees: not read')
    position += 1
    count = struct.unpack_from('<i', content, position)[0]
    position += 4
    types = []
    for _ in range(count):
        class_id = struct.unpack_from('<i', content, position)[0]
        position += 4 + 1 + 2 + (16 if class_id == 114 else 0) + 16
        types.append(class_id)
    table = position
    count = struct.unpack_from('<i', content, position)[0]
    position += 4
    entries = []
    for _ in range(count):
        position += -position % 4
        entries.append(struct.unpack_from('<qqIi', content, position))
        position += 24
    return {'metadata': metadata, 'data': data, 'types': types, 'table': table, 'objects': entries, 'rest': position}


def class_name(class_id):
    return CLASSES.get(class_id, str(class_id))


def object_name(content, offset):
    """The m_Name every named object starts with; empty for the others (shaders keep their name in the parsed form)."""
    length = struct.unpack_from('<i', content, offset)[0]
    if not 0 < length < 256:
        return ''
    return content[offset + 4:offset + 4 + length].decode('utf-8', 'replace')


def main():
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    import measure
    paths = glob.glob(os.path.join(sys.argv[1], 'Build', '*.data*')) or glob.glob(os.path.join(sys.argv[1], '*.data*'))
    if len(paths) != 1:
        sys.exit(f'expected one .data file in {sys.argv[1]}, found {paths}')
    entries = dict(measure.data_entries(measure.decompress(paths[0])))
    for path_id, class_name_, name, size in objects(entries[NAME.encode()]):
        print(f'{path_id}\t{class_name_}\t{size}\t{name}')


if __name__ == '__main__':
    main()
