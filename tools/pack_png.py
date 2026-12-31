"""Verify standalone pack PNGs with the standard library, without retaining decoded pixels."""
from __future__ import annotations

import struct
import zlib
from collections.abc import Iterator
from pathlib import Path
from typing import NamedTuple


class PngInfo(NamedTuple):
    size: tuple[int, int]
    has_alpha: bool


# Start column, start row, horizontal and vertical steps for the seven Adam7 passes.
ADAM7 = ((0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4),
         (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2))
CHANNELS = {0: 1, 2: 3, 3: 1, 4: 2, 6: 4}


def scanlines(width: int, height: int, bits: int, interlaced: int) -> Iterator[int]:
    for x, y, dx, dy in ADAM7 if interlaced else ((0, 0, 1, 1),):
        if x < width:
            length = (len(range(x, width, dx)) * bits + 7) // 8
            for _ in range(y, height, dy):
                yield length


def inspect_png(data: memoryview) -> PngInfo:
    if data[:8] != b"\x89PNG\r\n\x1a\n":
        raise ValueError("invalid signature")
    offset = 8
    seen: set[bytes] = set()
    previous = b""
    decoder = zlib.decompressobj()
    remaining = 0
    while offset + 12 <= len(data):
        length, kind = struct.unpack_from(">I4s", data, offset)
        end = offset + 8 + length
        if end + 4 > len(data) or zlib.crc32(data[offset + 4:end]) != struct.unpack_from(">I", data, end)[0]:
            raise ValueError("truncated chunk or bad checksum")
        payload = data[offset + 8:end]
        offset = end + 4
        if not seen and kind != b"IHDR":
            raise ValueError("missing header")
        if kind == b"IHDR":
            if seen or length != 13:
                raise ValueError("invalid header")
            width, height, depth, colour, compression, filtering, interlace = struct.unpack(">IIBBBBB", payload)
            if (not 0 < width < 2**31 or not 0 < height < 2**31 or colour not in CHANNELS
                    or depth not in (1, 2, 4, 8, 16) or (depth < 8 and colour not in (0, 3))
                    or (depth == 16 and colour == 3) or compression or filtering or interlace > 1):
                raise ValueError("invalid image format")
            rows = scanlines(width, height, depth * CHANNELS[colour], interlace)
        elif kind == b"PLTE":
            if (kind in seen or b"IDAT" in seen or colour in (0, 4) or length % 3
                    or not 0 < length <= 768 or (colour == 3 and length > 3 * (1 << depth))):
                raise ValueError("invalid palette")
            entries = length // 3
        elif kind == b"tRNS":
            if (kind in seen or b"IDAT" in seen or colour in (4, 6)
                    or (colour == 3 and (b"PLTE" not in seen or not 0 < length <= entries))
                    or (colour != 3 and length != 2 * CHANNELS[colour])):
                raise ValueError("invalid transparency chunk")
        elif kind == b"IDAT":
            if (kind in seen and previous != kind) or (colour == 3 and b"PLTE" not in seen):
                raise ValueError("invalid image chunk order")
            # Compressed chunks can cross row boundaries, and a single chunk may
            # describe the entire image. Limit each inflation step in both directions.
            for start in range(0, length, 65536):
                block = payload[start:start + 65536]
                while block:
                    decoded = decoder.decompress(block, 65536)
                    if decoder.unused_data:
                        raise ValueError("extra compressed data")
                    block = decoder.unconsumed_tail
                    index = 0
                    while index < len(decoded):
                        if remaining == 0:
                            remaining = next(rows, 0)
                            if remaining == 0 or decoded[index] > 4:
                                raise ValueError("invalid scanline or filter")
                            index += 1
                        consumed = min(remaining, len(decoded) - index)
                        index += consumed
                        remaining -= consumed
        elif kind == b"IEND":
            if length or offset != len(data) or not decoder.eof or remaining or next(rows, 0):
                raise ValueError("incomplete or excess image data")
            return PngInfo((width, height), colour in (4, 6) or b"tRNS" in seen)
        elif not kind.isalpha() or kind[:1].isupper():
            raise ValueError("unknown critical chunk")
        previous = kind
        seen.add(kind)
    raise ValueError("incomplete image")


def read_png(path: Path) -> PngInfo:
    try:
        return inspect_png(memoryview(path.read_bytes()))
    except (ValueError, zlib.error) as error:
        raise ValueError(f"expected a PNG image: {path} ({error})") from error
