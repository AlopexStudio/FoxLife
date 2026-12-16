import base64
import hashlib
import unittest

from bench_reference import reference


def model(dims, occupied):
    size = dims[0] * dims[1] * dims[2]
    mask = bytearray((size + 7) // 8)
    values = bytearray()
    for index, value in sorted(occupied.items()):
        mask[index >> 3] |= 1 << (index & 7)
        values.append(value)
    return {'source': 'editable-grid', 'id': 0, 'dimensions': dims, 'filled': len(occupied),
            'valueBytes': 1, 'maskBase64': base64.b64encode(mask).decode(),
            'valuesBase64': base64.b64encode(values).decode(),
            'sha256': hashlib.sha256(mask + values).hexdigest()}


class ReferenceTests(unittest.TestCase):
    def test_single_voxel(self):
        r = reference(model([1, 1, 1], {0: 1}))
        self.assertEqual(r['facesByDirection'], [1] * 6)
        self.assertEqual(r['shadedFaces'], 0)

    def test_adjacent_different_parts_hide_internal_faces(self):
        r = reference(model([2, 1, 1], {0: 1, 1: 2}))
        self.assertEqual(r['facesByDirection'], [2, 2, 1, 1, 2, 2])
        self.assertEqual(r['unitFaces'], 10)

    def test_ao_and_input_validation(self):
        # Угол у открытой грани нижнего вокселя затеняется соседним верхним.
        row = model([2, 2, 2], {0: 1, 5: 1})
        self.assertGreater(reference(row)['shadedFaces'], 0)
        row['sha256'] = '0' * 64
        with self.assertRaises(ValueError):
            reference(row)


if __name__ == '__main__':
    unittest.main()
