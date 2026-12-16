"""Эталон открытых единичных граней для выгрузки -foxbench-export."""

import argparse
import base64
import gzip
import hashlib
import json
import struct
from pathlib import Path


NORMALS = ((0, 1, 0), (0, -1, 0), (1, 0, 0), (-1, 0, 0), (0, 0, 1), (0, 0, -1))
U = ((1, 0, 0), (0, 0, 1), (0, 0, 1), (0, 1, 0), (0, 1, 0), (1, 0, 0))
V = ((0, 0, 1), (1, 0, 0), (0, 1, 0), (0, 0, 1), (1, 0, 0), (0, 1, 0))
CORNERS = ((-1, -1), (-1, 1), (1, 1), (1, -1))


def reference(row):
    """Проверить вход и вычислить хеш граней с цветом или индексом и AO."""
    nx, ny, nz = row['dimensions']
    size = nx * ny * nz
    width = row['valueBytes']
    mask = base64.b64decode(row['maskBase64'], validate=True)
    values = base64.b64decode(row['valuesBase64'], validate=True)
    if min(nx, ny, nz) <= 0 or width not in (1, 4) or len(mask) != (size + 7) // 8:
        raise ValueError('Неверные размеры сетки')
    if size % 8 and mask[-1] >> (size % 8):
        raise ValueError('Лишние биты маски')
    if hashlib.sha256(mask + values).hexdigest() != row['sha256']:
        raise ValueError('Контрольная сумма не совпадает')
    occupied = [i for i in range(size) if mask[i >> 3] & (1 << (i & 7))]
    if len(occupied) != row['filled'] or len(values) != len(occupied) * width:
        raise ValueError('Неверное число значений')
    colors = {i: values[k * width:(k + 1) * width] for k, i in enumerate(occupied)}

    def filled(x, y, z):
        return 0 <= x < nx and 0 <= y < ny and 0 <= z < nz and (y * nz + z) * nx + x in colors

    digest = hashlib.sha256()
    counts = [0] * 6
    shaded = 0
    for face, (normal, u, v) in enumerate(zip(NORMALS, U, V)):
        for i in occupied:
            x, z, y = i % nx, (i // nx) % nz, i // (nx * nz)
            ox, oy, oz = x + normal[0], y + normal[1], z + normal[2]
            if filled(ox, oy, oz):
                continue
            ao = []
            for du, dv in CORNERS:
                a = (ox + u[0] * du, oy + u[1] * du, oz + u[2] * du)
                b = (ox + v[0] * dv, oy + v[1] * dv, oz + v[2] * dv)
                side1, side2 = filled(*a), filled(*b)
                corner = filled(a[0] + v[0] * dv, a[1] + v[1] * dv, a[2] + v[2] * dv)
                ao.append(0 if side1 and side2 else 3 - side1 - side2 - corner)
            counts[face] += 1
            shaded += ao != [3, 3, 3, 3]
            digest.update(struct.pack('<IIIB', x, y, z, face))
            digest.update(colors[i])
            digest.update(bytes(ao))
    return {'source': row['source'], 'id': row['id'], 'inputSha256': row['sha256'],
            'dimensions': row['dimensions'], 'filled': len(occupied), 'facesByDirection': counts,
            'unitFaces': sum(counts), 'shadedFaces': shaded, 'faceSha256': digest.hexdigest()}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('input', type=Path)
    parser.add_argument('output', type=Path)
    parser.add_argument('--check', action='store_true', help='Сверить существующий эталон')
    args = parser.parse_args()
    opener = gzip.open if args.input.suffix == '.gz' else open
    with opener(args.input, 'rt', encoding='utf-8-sig') as f:
        rows = [json.loads(line) for line in f if line.strip()]
    result = {'schema': 1, 'generation': rows[0]['generation'] if rows else None,
              'models': [reference(row) for row in rows]}
    if not rows or any(row['generation'] != result['generation'] for row in rows):
        raise ValueError('Пустая выгрузка или смешаны поколения')
    text = json.dumps(result, ensure_ascii=False, indent=2) + '\n'
    if args.check:
        if args.output.read_text(encoding='utf-8-sig') != text:
            raise SystemExit('Эталон не совпадает')
    else:
        args.output.write_text(text, encoding='utf-8-sig')


if __name__ == '__main__':
    main()
