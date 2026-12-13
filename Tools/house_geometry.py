"""Просмотр запечённых воксельных моделей из опубликованной карты FoxLife."""

import argparse
import json
import math
import struct
import zlib
from pathlib import Path

from world_generation import GEOMETRY_FILE, resolve_world


HEADER = struct.Struct("<4sHHi")
PART = struct.Struct("<3H2B8fiHHi")


def models(directory):
    manifest = json.loads((directory / "world.json").read_bytes())
    if manifest["version"] not in (5, 6, 7, 8):
        raise ValueError("Для просмотра нужна карта формата 5–8.")
    names = []
    for site, record in enumerate(manifest["sites"]):
        for i, obj in enumerate(record["objs"]):
            components = obj.get("components") or []
            if not isinstance(components, list):
                raise ValueError(f"Неверные функциональные компоненты в месте {site}.")
            for ci, component in enumerate(components):
                kind = component.get("kind")
                values = component.get("v")
                expected = {"BridgeMark": 2, "Light": 6, "Turn": 1}.get(kind)
                if (expected is None or not isinstance(values, list) or len(values) != expected or
                    not isinstance(component.get("part"), int) or component["part"] < 0 or
                    not isinstance(component.get("parent"), int) or
                    component["parent"] not in (-1, -2) and not 0 <= component["parent"] < ci or
                    len(component.get("p", [])) != 3 or len(component.get("r", [])) != 4 or
                    not all(math.isfinite(x) for x in component["p"] + component["r"] + values)):
                    raise ValueError(f"Неверное описание компонента {kind!r} в месте {site}.")
                if kind == "Light" and (component.get("type") not in (0, 2) or values[0] <= 0 or
                    component["type"] == 0 and not 0 < values[2] <= 179):
                    raise ValueError(f"Неверные параметры света в месте {site}.")
                if kind == "BridgeMark" and min(values) <= 0:
                    raise ValueError(f"Неверные размеры моста в месте {site}.")
            if obj["k"] == "House":
                raise ValueError(f"Место {site} содержит рецепт дома.")
            if obj["k"] == "BakedHouse":
                first, count = obj["i"]
                if count not in (1, 2):
                    raise ValueError(f"Неверное число частей дома в месте {site}.")
                parts = ["дом"] * count
            elif obj["k"] == "BakedModel":
                first, *indices = obj["i"]
                strings = manifest["strings"]
                if manifest["version"] < 6 or not indices or any(
                    index < 0 or index >= len(strings) or not strings[index] for index in indices
                ):
                    raise ValueError(f"Неверные имена частей в месте {site}.")
                parts = [strings[index] for index in indices]
            else:
                continue
            if first != len(names):
                raise ValueError(f"Неверная ссылка в месте {site}.")
            if obj["k"] == "BakedModel" and any(c["part"] >= len(parts) for c in (obj.get("components") or [])):
                raise ValueError(f"Компонент ссылается на отсутствующую часть модели в месте {site}.")
            names.extend((site, i, part, name) for part, name in enumerate(parts))

    data = (directory / GEOMETRY_FILE).read_bytes()
    magic, version, reserved, count = HEADER.unpack_from(data)
    if (magic, version, reserved, count) != (b"FVOX", 1, 0, len(names)):
        raise ValueError("Неверный заголовок слоя геометрии.")
    offset = HEADER.size
    for site, obj, part, name in names:
        nx, ny, nz, material, flags, size, mx, my, mz, px, py, pz, yaw, filled, palette, reserved, packed = (
            PART.unpack_from(data, offset)
        )
        offset += PART.size
        cells = nx * ny * nz
        if not (0 < cells <= 1024**2 and 0 < filled <= cells and palette <= filled and
                material == 1 and flags <= 15 and not reserved and
                all(map(math.isfinite, (mx, my, mz, px, py, pz))) and 0 < size <= 2 and
                abs(yaw) <= 720 and 0 < packed <= len(data) - offset):
            raise ValueError(f"Неверный заголовок модели в месте {site}.")
        mask_size = (cells + 7) // 8
        width = (1 if palette <= 256 else 2) if palette else 4
        expected = mask_size + palette * 4 + filled * width
        decoder = zlib.decompressobj(wbits=-15)
        raw = decoder.decompress(data[offset:offset + packed], expected + 1)
        offset += packed
        if len(raw) != expected or not decoder.eof or decoder.unused_data:
            raise ValueError(f"Неверный поток Deflate в месте {site}.")
        mask = raw[:mask_size]
        if sum(b.bit_count() for b in mask) != filled or (cells % 8 and mask[-1] >> (cells % 8)):
            raise ValueError(f"Неверная маска заполненности в месте {site}.")
        colors = raw[mask_size + 4 * palette:]
        rgba = raw[mask_size:mask_size + 4 * palette]
        if palette:
            indices = (index[0] for index in struct.iter_unpack("<B" if width == 1 else "<H", colors))
            decoded = bytearray()
            for index in indices:
                if index >= palette:
                    raise ValueError(f"Цвет за пределами палитры в месте {site}.")
                decoded.extend(rgba[index * 4:index * 4 + 4])
            colors = decoded
        yield {
            "site": site, "object": obj, "part": part, "name": name, "shape": (nx, ny, nz), "voxel_m": size,
            "local_min": (mx, my, mz), "position": (px, py, pz), "yaw": yaw,
            "shadows": bool(flags & 1), "depth_bias": (flags >> 1) / 4,
            "palette": palette, "packed": packed, "filled": filled,
        }, mask, colors
    if offset != len(data):
        raise ValueError("Лишние байты в слое геометрии.")


def projections(output, model, mask, colors, scale):
    from PIL import Image

    nx, ny, nz = model["shape"]
    front, side, top = (Image.new("RGB", dims, "#262635")
                        for dims in ((nx, ny), (nz, ny), (nx, nz)))
    glow = [Image.new("L", image.size) for image in (front, side, top)]
    front_depth = [nz] * (nx * ny)
    color_at = 0
    # Обход: X быстрее Z, Z быстрее Y. Справа ближе +X, сверху ближе +Y.
    for i in range(nx * ny * nz):
        if not mask[i >> 3] & (1 << (i & 7)):
            continue
        x, y, z = i % nx, i // (nx * nz), i // nx % nz
        r, g, b, a = colors[color_at:color_at + 4]
        color_at += 4
        row = ny - 1 - y
        if z < front_depth[x + nx * y]:
            front_depth[x + nx * y] = z
            front.putpixel((x, row), (r, g, b))
            glow[0].putpixel((x, row), 255 - a)
        for image, light, pixel in ((side, glow[1], (z, row)), (top, glow[2], (x, z))):
            image.putpixel(pixel, (r, g, b))
            light.putpixel(pixel, 255 - a)
    output.mkdir(parents=True, exist_ok=True)
    prefix = f"{model['site']:04d}-{model['object']:02d}-{model['part']}"
    for name, image, light in zip(("front", "right", "top"), (front, side, top), glow):
        for suffix, view in (("", image), ("-glow", light)):
            view.resize((view.width * scale, view.height * scale), Image.Resampling.NEAREST).save(
                output / f"{prefix}-{name}{suffix}.png"
            )
    (output / f"{prefix}.json").write_text(json.dumps(model, indent=2) + "\n", encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("world", type=Path, help="Папка карты с active.txt")
    parser.add_argument("--site", type=int, help="Номер места для проекций")
    parser.add_argument("--output", type=Path, default=Path("house-projections"))
    parser.add_argument("--scale", type=int, choices=range(1, 13), default=6)
    args = parser.parse_args()
    try:
        directory = resolve_world(args.world)
        sites = set()
        parts = filled = glowing = indexed = raw_dense = 0
        for model, mask, colors in models(directory):
            sites.add(model["site"])
            parts += 1
            filled += model["filled"]
            glowing += sum(a < 255 for a in colors[3::4])
            indexed += bool(model["palette"])
            raw_dense += 5 * math.prod(model["shape"])
            if args.site == model["site"]:
                projections(args.output, model, mask, colors, args.scale)
        if args.site is not None and args.site not in sites:
            parser.error(f"Место {args.site} не содержит запечённых моделей.")
        size = (directory / GEOMETRY_FILE).stat().st_size
        print(f"Мест с готовой геометрией: {len(sites)}. Моделей: {parts}, с палитрой: {indexed}. "
              f"Занятых клеток: {filled}, светящихся: {glowing}. Слой: {size} Б. "
              f"Плотные массивы Vox: {raw_dense} Б без заголовков.")
    except (OSError, ValueError, struct.error, zlib.error) as error:
        parser.exit(1, f"Ошибка формата: {error}\n")


if __name__ == "__main__":
    main()
