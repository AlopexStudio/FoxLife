"""Проверки независимого декодера геометрии долины."""
import copy
import json
import struct
import unittest
import zlib

from town_geometry import check_scene, read_scene


def packed_scene(scene):
    data = json.dumps(scene).encode("utf-8")
    compressor = zlib.compressobj(wbits=-zlib.MAX_WBITS)
    packed = compressor.compress(data) + compressor.flush()
    return struct.pack("<3i", 0x314E5354, len(data), len(packed)) + packed + struct.pack("<i", 0)


def example():
    vector = dict(x=0, y=0, z=0)
    scene = dict(version=1, styles=[dict(kind=2, parts=[dict(name="Сиденье", style=dict(pattern="Гладкий"))])],
                 nodes=[dict(parent=-1, mesh=-1, colliderMesh=-1, style=0, ownStyle=0,
                             part=0, pos=vector, scale=dict(x=1, y=1, z=1),
                             rot=dict(x=0, y=0, z=0, w=1), collider=0, materials=[0], anchor=5, arg=0)],
                 meshes=[], rooms=[], edges=[], roofs=[], doors=[],
                 furniture=[dict(id="chair", style=0, root=0, w=1, d=1,
                                 position=vector, scale=dict(x=1, y=1, z=1), rotation=dict(x=0, y=0, z=0, w=1),
                                 slots=[dict(pose=vector, yaw=0, stands=[dict(x=0, y=-1)])])])
    town = dict(rooms=[], edges=[], furniture=[dict(id="chair")])
    return scene, town


class TownGeometryTests(unittest.TestCase):
    def test_roundtrip(self):
        scene, town = example()
        decoded, grids = read_scene(packed_scene(scene))
        self.assertEqual(check_scene(decoded, grids, town)["slots"], 1)

    def test_corrupt_header_and_trailing_bytes(self):
        scene, _ = example()
        raw = packed_scene(scene)
        for damaged in (b"bad!" + raw[4:], raw[:-1], raw + b"x"):
            with self.subTest(length=len(damaged)), self.assertRaises(ValueError):
                read_scene(damaged)

    def test_invalid_references(self):
        scene, town = example()
        for field, value in (("parent", 0), ("style", 1), ("part", 1), ("materials", [256])):
            damaged = copy.deepcopy(scene)
            damaged["nodes"][0][field] = value
            with self.subTest(field=field), self.assertRaises(ValueError):
                check_scene(damaged, [], town)

    def test_wrong_furniture_and_transform(self):
        scene, town = example()
        scene["furniture"][0]["id"] = "table"
        with self.assertRaises(ValueError):
            check_scene(scene, [], town)
        scene, town = example()
        scene["nodes"][0]["rot"]["w"] = float("nan")
        with self.assertRaises(ValueError):
            check_scene(scene, [], town)


if __name__ == "__main__":
    unittest.main()
