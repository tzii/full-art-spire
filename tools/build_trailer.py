#!/usr/bin/env python3
"""Builds the beat-synced 30.00s 1080p30 trailer for Full Art Spire.

Uses:
- Read-only FMOD decoding of Slay the Spire 2's Underdocks battle theme
  (STS2_Underdocks_1b_B_Combat_v1-2, 140.0 BPM) and real card/UI SFX.
- Real 2560x1440 captures and screenshots in dist/screenshots/ (with raw
  microphone/background audio stripped via -an).
- Real 36-frame Godot shader renders in site/_build/out/renders/.
- Headless Chrome brand overlays & animated End Card via tools/trailer_gfx.mjs.

Usage:
  python tools/build_trailer.py
  python tools/build_trailer.py --ost path/to/track.mp3 --ost-start 207.429
"""

from __future__ import annotations

import argparse
import ctypes
import json
import math
import shutil
import struct
import subprocess
import tempfile
from dataclasses import dataclass
from pathlib import Path
from typing import Callable

import cv2
import imageio_ffmpeg
import numpy as np
from scipy.signal import resample_poly

W, H, FPS = 1920, 1080, 30
TARGET_SR = 48000
TOTAL_FRAMES = 900
TOTAL_SEC = TOTAL_FRAMES / FPS  # 30.000s

BPM = 140.0
BEAT_SEC = 60.0 / BPM           # 0.428571s
BAR_SEC = BEAT_SEC * 4.0        # 1.714286s
OST_BANK = "act1_b2.bank"
OST_TRACK = "STS2_Underdocks_1b_B_Combat_v1-2"
OST_START_BAR = 121             # 0-based (Bar 122 Beat 1 = 207.4286s)
OST_START_SEC = OST_START_BAR * BAR_SEC

DEFAULT_STS2_DIR = Path(r"C:\Program Files (x86)\Steam\steamapps\common\Slay the Spire 2")

# Exact frame-locked scene table (17.5 bars = 900 frames @ 30fps)
SCENES = [
    {"id": "01_hook_wipe",       "bars": "122-123", "start": 0,   "count": 103, "desc": "Reaper Form vanilla -> full-art split wipe"},
    {"id": "02_depth",           "bars": "124",     "start": 103, "count": 51,  "desc": "Forbidden Grimoire Ancient 3D parallax"},
    {"id": "03_finishes",        "bars": "125",     "start": 154, "count": 52,  "desc": "4-beat rarity shader ladder escalation"},
    {"id": "04_fool_combat",     "bars": "126-127", "start": 206, "count": 103, "desc": "The Fool combat: Neow's Fury + Discard Pick"},
    {"id": "05_lethal_combo",    "bars": "128",     "start": 309, "count": 51,  "desc": "Lethal Strike combo finishing Shrinker Beetle"},
    {"id": "06_ironclad_scroll", "bars": "129",     "start": 360, "count": 51,  "desc": "Ironclad full-art Compendium scroll"},
    {"id": "07_regent_grid",     "bars": "130",     "start": 411, "count": 52,  "desc": "Regent 15-card Compendium grid pull-out"},
    {"id": "08_brightest_flame", "bars": "131",     "start": 463, "count": 51,  "desc": "Ancient Compendium -> Brightest Flame inspect"},
    {"id": "09_shop",            "bars": "132",     "start": 514, "count": 52,  "desc": "Merchant shop push-in on 7 full-art cards"},
    {"id": "10_live_toggles",    "bars": "133",     "start": 566, "count": 51,  "desc": "4-beat live pack toggle & BaseLib settings"},
    {"id": "11_honing_reward",   "bars": "134",     "start": 617, "count": 52,  "desc": "Glowing Rare Honing reward screen"},
    {"id": "12_neow_inspect",    "bars": "135",     "start": 669, "count": 51,  "desc": "Neow's Fury inspect close-up punch-in"},
    {"id": "13_honing_pick",     "bars": "136",     "start": 720, "count": 51,  "desc": "Selecting Rare Honing green-gold comet trail"},
    {"id": "14_end_card",        "bars": "137-139", "start": 771, "count": 129, "desc": "Animated Full Art Spire sunburst end card"},
]

# Real SFX cues from sfx.bank layered low (-12 to -18 dBFS vs -16 LUFS OST)
SFX_CUES = [
    {"time": 1.714,  "name": "STS2_SFX_CardTransform_DrawPile_v4_Sheen_1",       "peak": 0.16, "max_dur": 1.45},
    {"time": 1.714,  "name": "sts2_sfx_cardmvmt_slide_v1_rr2",                    "peak": 0.14, "max_dur": 0.50},
    {"time": 5.143,  "name": "sts2_sfx_cardmvmt_stack_v1_rr2",                    "peak": 0.14, "max_dur": 0.42},
    {"time": 5.571,  "name": "sts2_sfx_cardmvmt_stack_v1_rr2",                    "peak": 0.15, "max_dur": 0.42},
    {"time": 6.000,  "name": "sts2_sfx_cardmvmt_stack_v1_rr2",                    "peak": 0.16, "max_dur": 0.42},
    {"time": 6.429,  "name": "sts2_sfx_enchant_v2_tonal_shimmer",                 "peak": 0.15, "max_dur": 1.40},
    {"time": 6.857,  "name": "STS2_SFX_CardTransform_InHand_v4_Whoosh_3",         "peak": 0.14, "max_dur": 1.15},
    {"time": 19.286, "name": "sts2_sfx_ui_click_layer1_rr1_v1_unm",               "peak": 0.24, "max_dur": 0.08},
    {"time": 19.714, "name": "sts2_sfx_ui_click_layer1_rr1_v1_unm",               "peak": 0.24, "max_dur": 0.08},
    {"time": 24.850, "name": "sts2_sfx_cardmvmt_A_layer2_selecttodeck_v2_rr1",    "peak": 0.16, "max_dur": 1.10},
    {"time": 25.714, "name": "sts2_sfx_enchant_v2_tonal_shimmer",                 "peak": 0.13, "max_dur": 1.80},
]


class CREATESOUNDEXINFO(ctypes.Structure):
    _fields_ = [
        ("cbsize", ctypes.c_int), ("length", ctypes.c_uint), ("fileoffset", ctypes.c_uint),
        ("numchannels", ctypes.c_int), ("defaultfrequency", ctypes.c_int), ("format", ctypes.c_int),
        ("decodebuffersize", ctypes.c_uint), ("initialsubsound", ctypes.c_int), ("numsubsounds", ctypes.c_int),
        ("inclusionlist", ctypes.c_void_p), ("inclusionlistnum", ctypes.c_int),
        ("pcmreadcallback", ctypes.c_void_p), ("pcmsetposcallback", ctypes.c_void_p), ("nonblockcallback", ctypes.c_void_p),
        ("dlsname", ctypes.c_char_p), ("encryptionkey", ctypes.c_char_p), ("maxpolyphony", ctypes.c_int),
        ("userdata", ctypes.c_void_p), ("suggestedsoundtype", ctypes.c_int),
        ("fileuseropen", ctypes.c_void_p), ("fileuserclose", ctypes.c_void_p), ("fileuserread", ctypes.c_void_p),
        ("fileuserseek", ctypes.c_void_p), ("fileuserasyncread", ctypes.c_void_p), ("fileuserasynccancel", ctypes.c_void_p),
        ("fileuserdata", ctypes.c_void_p), ("filebuffersize", ctypes.c_int), ("channelorder", ctypes.c_int),
        ("initialsoundgroup", ctypes.c_void_p), ("initialseekposition", ctypes.c_uint), ("initialseekpostype", ctypes.c_int),
        ("ignoresetfilesystem", ctypes.c_int), ("audioqueuepolicy", ctypes.c_uint), ("minmidigranularity", ctypes.c_uint),
        ("nonblockthreadid", ctypes.c_int), ("fsbguid", ctypes.c_void_p),
    ]


def get_ffmpeg() -> str:
    exe = imageio_ffmpeg.get_ffmpeg_exe()
    if exe and Path(exe).exists():
        return exe
    for candidate in [shutil.which("ffmpeg"), r"C:\Program Files\ShareX\ffmpeg.exe"]:
        if candidate and Path(candidate).exists():
            return candidate
    raise FileNotFoundError("Could not locate ffmpeg binary.")


def run_cmd(cmd: list[str], *, capture: bool = False) -> subprocess.CompletedProcess[bytes]:
    if capture:
        return subprocess.run(cmd, check=True, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    return subprocess.run(cmd, check=True)


def discover_sts2_dir(explicit: Path | None) -> Path:
    if explicit is not None:
        return explicit
    try:
        import winreg
        with winreg.OpenKey(
            winreg.HKEY_LOCAL_MACHINE,
            r"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App 2868840",
        ) as k:
            val, _ = winreg.QueryValueEx(k, "InstallLocation")
            if val and Path(val).exists():
                return Path(val)
    except OSError:
        pass
    if DEFAULT_STS2_DIR.exists():
        return DEFAULT_STS2_DIR
    raise FileNotFoundError("Could not find Slay the Spire 2 install directory; pass --sts2-dir.")


def read_pck_banks(pck_path: Path, wanted_banks: set[str]) -> dict[str, bytes]:
    """Read-only extraction of FMOD .bank blobs from Godot 4 PCK v3."""
    banks: dict[str, bytes] = {}
    with pck_path.open("rb") as f:
        magic = f.read(4)
        if magic != b"GDPC":
            raise ValueError(f"Unexpected PCK header {magic!r} in {pck_path}")
        f.seek(24)
        file_base, dir_base = struct.unpack("<QQ", f.read(16))
        f.seek(dir_base)
        count = struct.unpack("<I", f.read(4))[0]
        entries: list[tuple[str, int, int]] = []
        for _ in range(count):
            plen = struct.unpack("<I", f.read(4))[0]
            path = f.read(plen).rstrip(b"\x00").decode("utf-8", errors="replace")
            ofs, sz = struct.unpack("<QQ", f.read(16))
            f.read(20)
            if path.startswith("banks/desktop/"):
                bname = path.split("/")[-1]
                if bname in wanted_banks:
                    entries.append((bname, file_base + ofs, sz))
        for bname, ofs, sz in entries:
            f.seek(ofs)
            banks[bname] = f.read(sz)
    missing = wanted_banks - set(banks.keys())
    if missing:
        raise FileNotFoundError(f"Missing FMOD banks in {pck_path}: {sorted(missing)}")
    return banks


def decode_fsb_subsounds(fmod_dll: Path, bank_bytes: bytes, wanted_names: set[str]) -> dict[str, tuple[np.ndarray, int]]:
    """Decode wanted FMOD FSB5 subsounds into stereo float32 arrays via fmod.dll (NOSOUND)."""
    pos = bank_bytes.find(b"FSB5")
    if pos < 0:
        raise ValueError("No FSB5 block found in bank data.")
    _ver, _ns, shdr_sz, name_sz, data_sz, _mode = struct.unpack("<6I", bank_bytes[pos + 4 : pos + 28])
    fsb_blob = bank_bytes[pos : pos + 60 + shdr_sz + name_sz + data_sz]

    fmod = ctypes.CDLL(str(fmod_dll))
    sys_ptr = ctypes.c_void_p()
    rc = fmod.FMOD_System_Create(ctypes.byref(sys_ptr), ctypes.c_uint(0x00020306))
    if rc != 0:
        raise RuntimeError(f"FMOD_System_Create failed with code {rc}")

    snd = ctypes.c_void_p()
    decoded: dict[str, tuple[np.ndarray, int]] = {}
    try:
        rc = fmod.FMOD_System_SetOutput(sys_ptr, 2)  # FMOD_OUTPUTTYPE_NOSOUND
        if rc != 0:
            raise RuntimeError(f"FMOD_System_SetOutput(NOSOUND) failed: {rc}")
        rc = fmod.FMOD_System_Init(sys_ptr, 32, 0, None)
        if rc != 0:
            raise RuntimeError(f"FMOD_System_Init failed: {rc}")

        ex = CREATESOUNDEXINFO()
        ex.cbsize = ctypes.sizeof(CREATESOUNDEXINFO)
        ex.length = len(fsb_blob)
        buf = ctypes.create_string_buffer(fsb_blob, len(fsb_blob))
        # FMOD_OPENMEMORY (0x800) | FMOD_CREATESAMPLE (0x2)
        rc = fmod.FMOD_System_CreateSound(sys_ptr, buf, ctypes.c_uint(0x00000802), ctypes.byref(ex), ctypes.byref(snd))
        if rc != 0:
            raise RuntimeError(f"FMOD_System_CreateSound failed: {rc}")

        num_sub = ctypes.c_int()
        fmod.FMOD_Sound_GetNumSubSounds(snd, ctypes.byref(num_sub))

        for i in range(num_sub.value):
            sub = ctypes.c_void_p()
            fmod.FMOD_Sound_GetSubSound(snd, i, ctypes.byref(sub))
            nb = ctypes.create_string_buffer(256)
            fmod.FMOD_Sound_GetName(sub, nb, 256)
            name = nb.value.decode("utf-8", errors="replace")
            if name not in wanted_names:
                continue

            lb = ctypes.c_uint()
            fmod.FMOD_Sound_GetLength(sub, ctypes.byref(lb), 4)  # FMOD_TIMEUNIT_PCMBYTES
            stype = ctypes.c_int()
            sfmt = ctypes.c_int()
            ch = ctypes.c_int()
            bits = ctypes.c_int()
            fmod.FMOD_Sound_GetFormat(sub, ctypes.byref(stype), ctypes.byref(sfmt), ctypes.byref(ch), ctypes.byref(bits))
            freq = ctypes.c_float()
            prio = ctypes.c_int()
            fmod.FMOD_Sound_GetDefaults(sub, ctypes.byref(freq), ctypes.byref(prio))

            p1 = ctypes.c_void_p()
            p2 = ctypes.c_void_p()
            l1 = ctypes.c_uint()
            l2 = ctypes.c_uint()
            rc = fmod.FMOD_Sound_Lock(sub, 0, lb.value, ctypes.byref(p1), ctypes.byref(p2), ctypes.byref(l1), ctypes.byref(l2))
            if rc != 0:
                raise RuntimeError(f"FMOD_Sound_Lock failed for {name}: {rc}")
            try:
                raw = ctypes.string_at(p1, l1.value)
                if l2.value > 0 and p2.value:
                    raw += ctypes.string_at(p2, l2.value)
            finally:
                fmod.FMOD_Sound_Unlock(sub, p1, p2, l1, l2)

            fmt_code = sfmt.value
            if fmt_code == 5:  # PCMFLOAT
                arr = np.frombuffer(raw, dtype=np.float32).copy()
            elif fmt_code == 2:  # PCM16
                arr = np.frombuffer(raw, dtype=np.int16).astype(np.float32) / 32768.0
            elif fmt_code == 4:  # PCM32
                arr = np.frombuffer(raw, dtype=np.int32).astype(np.float32) / 2147483648.0
            elif fmt_code == 1:  # PCM8
                arr = (np.frombuffer(raw, dtype=np.uint8).astype(np.float32) - 128.0) / 128.0
            else:
                raise RuntimeError(f"Unsupported FMOD PCM format {fmt_code} on {name}")

            nch = max(1, ch.value)
            arr = arr.reshape(-1, nch)
            if nch == 1:
                arr = np.column_stack([arr[:, 0], arr[:, 0]])
            elif nch > 2:
                arr = arr[:, :2]

            sr = int(round(freq.value))
            if sr != TARGET_SR:
                g = math.gcd(TARGET_SR, sr)
                arr = resample_poly(arr, TARGET_SR // g, sr // g, axis=0).astype(np.float32)
                sr = TARGET_SR

            decoded[name] = (arr, sr)
    finally:
        if snd.value:
            fmod.FMOD_Sound_Release(snd)
        fmod.FMOD_System_Release(sys_ptr)

    missing = wanted_names - set(decoded.keys())
    if missing:
        raise FileNotFoundError(f"Missing subsounds in FMOD bank: {sorted(missing)}")
    return decoded


def write_wav_float32_to_pcm16(path: Path, stereo: np.ndarray, sr: int = TARGET_SR) -> None:
    import wave
    clipped = np.clip(stereo, -0.999, 0.999)
    pcm16 = (clipped * 32767.0).astype(np.int16)
    with wave.open(str(path), "wb") as wf:
        wf.setnchannels(2)
        wf.setsampwidth(2)
        wf.setframerate(sr)
        wf.writeframes(pcm16.tobytes())


def extract_and_mix_audio(
    ffmpeg: str,
    sts2_dir: Path,
    tmp_dir: Path,
    ost_override: Path | None,
    ost_start: float | None,
) -> Path:
    """Create mastered 30.000s 48kHz stereo AAC audio from STS2 OST + SFX."""
    total_samples = int(round(TOTAL_SEC * TARGET_SR))

    if ost_override is not None:
        start_s = 0.0 if ost_start is None else ost_start
        res = run_cmd(
            [
                ffmpeg, "-y", "-ss", f"{start_s:.4f}", "-t", f"{TOTAL_SEC:.4f}",
                "-i", str(ost_override),
                "-f", "f32le", "-ac", "2", "-ar", str(TARGET_SR), "-",
            ],
            capture=True,
        )
        ost_arr = np.frombuffer(res.stdout, dtype=np.float32).reshape(-1, 2).copy()
        if len(ost_arr) < total_samples:
            pad = np.zeros((total_samples - len(ost_arr), 2), dtype=np.float32)
            ost_arr = np.vstack([ost_arr, pad])
        else:
            ost_arr = ost_arr[:total_samples]
        sfx_decoded = {}
        try:
            banks = read_pck_banks(sts2_dir / "SlayTheSpire2.pck", {"sfx.bank"})
            sfx_decoded = decode_fsb_subsounds(
                sts2_dir / "fmod.dll", banks["sfx.bank"], {c["name"] for c in SFX_CUES}
            )
        except Exception:
            pass
    else:
        banks = read_pck_banks(sts2_dir / "SlayTheSpire2.pck", {OST_BANK, "sfx.bank"})
        fmod_dll = sts2_dir / "fmod.dll"
        ost_dict = decode_fsb_subsounds(fmod_dll, banks[OST_BANK], {OST_TRACK})
        full_ost, _ = ost_dict[OST_TRACK]
        start_s = OST_START_SEC if ost_start is None else ost_start
        idx0 = int(round(start_s * TARGET_SR))
        idx1 = idx0 + total_samples
        if idx1 > len(full_ost):
            raise ValueError(f"OST window {start_s:.2f}s + 30s exceeds track length {len(full_ost)/TARGET_SR:.2f}s")
        ost_arr = full_ost[idx0:idx1].copy()
        sfx_decoded = decode_fsb_subsounds(fmod_dll, banks["sfx.bank"], {c["name"] for c in SFX_CUES})

    # Normalize OST gently before layering SFX so SFX relative peaks are consistent
    ost_rms = float(np.sqrt(np.mean(ost_arr**2)) + 1e-9)
    ost_norm_scale = min(0.16 / ost_rms, 0.85 / float(np.max(np.abs(ost_arr)) + 1e-9))
    mix = ost_arr * ost_norm_scale

    # Smooth cosine fade-in (0.12s) and musical fade-out across ring-out (28.70s -> 30.00s)
    fi_n = int(round(0.12 * TARGET_SR))
    fo_start = int(round(28.70 * TARGET_SR))
    fo_n = total_samples - fo_start
    mix[:fi_n] *= (0.5 - 0.5 * np.cos(np.linspace(0, math.pi, fi_n)))[:, None]
    mix[fo_start:] *= (0.5 + 0.5 * np.cos(np.linspace(0, math.pi, fo_n)))[:, None]

    # Layer tactile STS2 SFX at exact synced timestamps
    for cue in SFX_CUES:
        if cue["name"] not in sfx_decoded:
            continue
        sfx, _ = sfx_decoded[cue["name"]]
        max_n = min(len(sfx), int(round(cue["max_dur"] * TARGET_SR)))
        clip = sfx[:max_n].copy()
        pk = float(np.max(np.abs(clip)) + 1e-9)
        clip *= cue["peak"] / pk
        # Trim clean 40ms tail fade so SFX never clicks
        tail_n = min(max_n, int(round(0.05 * TARGET_SR)))
        clip[-tail_n:] *= np.linspace(1.0, 0.0, tail_n)[:, None]
        pos = int(round(cue["time"] * TARGET_SR))
        end_pos = min(total_samples, pos + len(clip))
        if end_pos > pos:
            mix[pos:end_pos] += clip[: end_pos - pos]

    # Soft ceiling protection prior to FFmpeg EBU R128 loudness normalization
    peak = float(np.max(np.abs(mix)))
    if peak > 0.95:
        mix = np.tanh(mix / 0.95) * 0.95

    raw_wav = tmp_dir / "mix_raw.wav"
    master_m4a = tmp_dir / "mix_master.m4a"
    write_wav_float32_to_pcm16(raw_wav, mix, TARGET_SR)

    run_cmd(
        [
            ffmpeg, "-y", "-i", str(raw_wav),
            "-af", "loudnorm=I=-14:TP=-1.5:LRA=11",
            "-c:a", "aac", "-b:a", "192k", "-ar", str(TARGET_SR),
            str(master_m4a),
        ],
        capture=True,
    )
    return master_m4a


def find_clips(shots_dir: Path) -> dict[str, Path]:
    """Identify the 4 raw gameplay captures in dist/screenshots/ by duration."""
    targets = {
        "grimoire": 5.20,
        "compendium": 7.53,
        "honing": 15.10,
        "combat": 24.57,
    }
    candidates = [
        p for p in sorted(shots_dir.glob("*.mp4"))
        if not p.name.startswith("trailer")
    ]
    durs: dict[Path, float] = {}
    for p in candidates:
        cap = cv2.VideoCapture(str(p))
        fps = cap.get(cv2.CAP_PROP_FPS) or 30.0
        n = cap.get(cv2.CAP_PROP_FRAME_COUNT)
        cap.release()
        durs[p] = n / fps

    matched: dict[str, Path] = {}
    used: set[Path] = set()
    for key, tdur in targets.items():
        best = min((p for p in candidates if p not in used), key=lambda p: abs(durs[p] - tdur), default=None)
        if best is None or abs(durs[best] - tdur) > 2.0:
            raise FileNotFoundError(f"Could not match clip '{key}' (~{tdur}s) in {shots_dir}; got {durs}")
        matched[key] = best
        used.add(best)
    return matched


def pretrim_clip(ffmpeg: str, src: Path, dst: Path, start_sec: float, frame_count: int) -> list[np.ndarray]:
    """Frame-accurately trim raw capture via ffmpeg (-an) and load exact frame_count 1080p BGR frames."""
    dur = (frame_count + 4) / FPS
    run_cmd(
        [
            ffmpeg, "-y",
            "-ss", f"{start_sec:.4f}",
            "-i", str(src),
            "-t", f"{dur:.4f}",
            "-an",
            "-vf", f"fps={FPS},scale={W}:{H}:flags=lanczos,setsar=1",
            "-c:v", "libx264", "-preset", "ultrafast", "-crf", "10", "-pix_fmt", "yuv420p",
            str(dst),
        ],
        capture=True,
    )
    cap = cv2.VideoCapture(str(dst))
    frames: list[np.ndarray] = []
    while len(frames) < frame_count:
        ok, fr = cap.read()
        if not ok:
            break
        frames.append(fr)
    cap.release()
    if not frames:
        raise RuntimeError(f"No frames read from trimmed clip {dst}")
    while len(frames) < frame_count:
        frames.append(frames[-1].copy())
    return frames


def load_rgba(path: Path) -> np.ndarray:
    img = cv2.imread(str(path), cv2.IMREAD_UNCHANGED)
    if img is None:
        raise FileNotFoundError(f"Missing image: {path}")
    if img.shape[2] == 3:
        alpha = np.full((img.shape[0], img.shape[1], 1), 255, dtype=np.uint8)
        img = np.concatenate([img, alpha], axis=2)
    return img


def load_bgr(path: Path) -> np.ndarray:
    img = cv2.imread(str(path), cv2.IMREAD_COLOR)
    if img is None:
        raise FileNotFoundError(f"Missing image: {path}")
    return img


def subpixel_ken_burns(img_bgr: np.ndarray, scale: float, cx: float = 0.5, cy: float = 0.5) -> np.ndarray:
    """Jitter-free sub-pixel pan/zoom from arbitrary-res source (e.g. 2560x1440) into 1920x1080."""
    ih, iw = img_bgr.shape[:2]
    base_scale = max(W / iw, H / ih)
    s = base_scale * scale
    # Source coordinate (cx*iw, cy*ih) maps near center, clamped so crop never leaves image bounds
    half_src_w = (W / 2.0) / s
    half_src_h = (H / 2.0) / s
    src_cx = max(half_src_w, min(iw - half_src_w, cx * iw))
    src_cy = max(half_src_h, min(ih - half_src_h, cy * ih))
    tx = (W / 2.0) - s * src_cx
    ty = (H / 2.0) - s * src_cy
    M = np.array([[s, 0.0, tx], [0.0, s, ty]], dtype=np.float32)
    interp = cv2.INTER_CUBIC if s > 1.0 else cv2.INTER_AREA
    return cv2.warpAffine(img_bgr, M, (W, H), flags=interp, borderMode=cv2.BORDER_REPLICATE)


def composite_rgba(bg_bgr: np.ndarray, fg_bgra: np.ndarray, x: int, y: int, alpha: float = 1.0, scale: float = 1.0) -> np.ndarray:
    """Alpha-composite fg_bgra onto bg_bgr at top-left (x, y) with optional uniform scale & opacity."""
    if alpha <= 0.005:
        return bg_bgr
    fg = fg_bgra
    if abs(scale - 1.0) > 1e-3:
        nw = max(1, int(round(fg.shape[1] * scale)))
        nh = max(1, int(round(fg.shape[0] * scale)))
        fg = cv2.resize(fg, (nw, nh), interpolation=cv2.INTER_CUBIC if scale > 1.0 else cv2.INTER_AREA)
        x += (fg_bgra.shape[1] - nw) // 2
        y += (fg_bgra.shape[0] - nh) // 2

    fh, fw = fg.shape[:2]
    x0 = max(0, x)
    y0 = max(0, y)
    x1 = min(W, x + fw)
    y1 = min(H, y + fh)
    if x1 <= x0 or y1 <= y0:
        return bg_bgr

    fx0 = x0 - x
    fy0 = y0 - y
    fx1 = fx0 + (x1 - x0)
    fy1 = fy0 + (y1 - y0)

    patch_fg = fg[fy0:fy1, fx0:fx1]
    a = (patch_fg[:, :, 3:4].astype(np.float32) / 255.0) * float(alpha)
    roi = bg_bgr[y0:y1, x0:x1].astype(np.float32)
    blended = roi * (1.0 - a) + patch_fg[:, :, :3].astype(np.float32) * a
    bg_bgr[y0:y1, x0:x1] = np.clip(blended, 0, 255).astype(np.uint8)
    return bg_bgr


def ease_out_cubic(x: float) -> float:
    t = max(0.0, min(1.0, x))
    return 1.0 - (1.0 - t) ** 3


def ease_out_back(x: float) -> float:
    t = max(0.0, min(1.0, x))
    c1 = 1.70158
    c3 = c1 + 1.0
    return 1.0 + c3 * ((t - 1.0) ** 3) + c1 * ((t - 1.0) ** 2)


def draw_sticker_with_spring(
    frame: np.ndarray,
    sticker_bgra: np.ndarray,
    local_f: int,
    enter_f: int,
    exit_f: int | None = None,
    x: int = 44,
    y: int = H - 160,
) -> np.ndarray:
    if local_f < enter_f:
        return frame
    age = local_f - enter_f
    p = ease_out_back(age / 7.0)
    alpha = min(1.0, (age + 1) / 4.0)
    dy = int(round((1.0 - p) * 26))
    scale = 0.90 + 0.10 * p

    if exit_f is not None and local_f >= exit_f:
        ep = max(0.0, min(1.0, (local_f - exit_f) / 6.0))
        alpha *= 1.0 - ep
        dy += int(round(ep * 14))
    return composite_rgba(frame, sticker_bgra, x, y + dy, alpha=alpha, scale=scale)


def prepare_rounded_card_mask(w: int, h: int, radius: int = 16, border_px: int = 3) -> tuple[np.ndarray, np.ndarray]:
    """Create crisp antialiased rounded-rect alpha mask and #3a332d frame border."""
    ss = 4
    mask = np.zeros((h * ss, w * ss), dtype=np.uint8)
    r = radius * ss
    cv2.rectangle(mask, (r, 0), (w * ss - r, h * ss), 255, -1)
    cv2.rectangle(mask, (0, r), (w * ss, h * ss - r), 255, -1)
    for cx, cy in [(r, r), (w * ss - r, r), (r, h * ss - r), (w * ss - r, h * ss - r)]:
        cv2.circle(mask, (cx, cy), r, 255, -1)
    alpha_mask = cv2.resize(mask, (w, h), interpolation=cv2.INTER_AREA)

    # Border ring
    inner = np.zeros_like(mask)
    b = border_px * ss
    ri = max(1, r - b)
    cv2.rectangle(inner, (b + ri, b), (w * ss - b - ri, h * ss - b), 255, -1)
    cv2.rectangle(inner, (b, b + ri), (w * ss - b, h * ss - b - ri), 255, -1)
    for cx, cy in [(b + ri, b + ri), (w * ss - b - ri, b + ri), (b + ri, h * ss - b - ri), (w * ss - b - ri, h * ss - b - ri)]:
        cv2.circle(inner, (cx, cy), ri, 255, -1)
    ring_alpha = cv2.resize(cv2.subtract(mask, inner), (w, h), interpolation=cv2.INTER_AREA)
    return alpha_mask, ring_alpha


def load_finish_loops(renders_dir: Path) -> dict[str, list[np.ndarray]]:
    tiers = ["common", "uncommon", "rare", "ancient"]
    alpha_mask, ring_alpha = prepare_rounded_card_mask(360, 540, radius=16, border_px=3)
    loops: dict[str, list[np.ndarray]] = {}
    # #3a332d in BGR = (0x2d, 0x33, 0x3a)
    ring_bgr = np.array([0x2D, 0x33, 0x3A], dtype=np.uint8)
    for tier in tiers:
        frames: list[np.ndarray] = []
        for idx in range(36):
            p = renders_dir / f"finish-{tier}-{idx:02d}.png"
            card = load_rgba(p)
            # Apply rounded mask and draw crisp #3a332d border ring
            ra = ring_alpha.astype(np.float32)[:, :, None] / 255.0
            card[:, :, :3] = np.clip(card[:, :, :3].astype(np.float32) * (1.0 - ra) + ring_bgr * ra, 0, 255).astype(np.uint8)
            card[:, :, 3] = np.minimum(card[:, :, 3], alpha_mask)
            frames.append(card)
        loops[tier] = frames
    return loops


def make_qa_contact_sheet(frames: list[np.ndarray], out_path: Path) -> None:
    """Build a labeled 5x4 (20-frame) 1080p QA sheet covering every scene."""
    sample_indices = [
        0, 51, 66, 95,           # Scene 01 (before wipe, start wipe, mid wipe, full art + sticker)
        130, 154, 180, 200,      # Scene 02 + Scene 03 (Beats 1, 3, 4)
        235, 348, 385, 440,      # Scene 04, 05 (lethal hit), 06, 07
        495, 540, 572, 584,      # Scene 08, 09, 10 (Off, On)
        608, 645, 760, 845,      # Scene 10 (Finishes), 11, 13 (Comet), 14 (End Card)
    ]
    tw, th = 480, 270
    cols, rows = 4, 5
    canvas = np.zeros((rows * th, cols * tw, 3), dtype=np.uint8)
    for k, fidx in enumerate(sample_indices):
        r, c = divmod(k, cols)
        tile = cv2.resize(frames[fidx], (tw, th), interpolation=cv2.INTER_AREA)
        sec = fidx / FPS
        cv2.putText(tile, f"F{fidx:03d} ({sec:4.1f}s)", (10, 26), cv2.FONT_HERSHEY_SIMPLEX, 0.65, (23, 18, 15), 4)
        cv2.putText(tile, f"F{fidx:03d} ({sec:4.1f}s)", (10, 26), cv2.FONT_HERSHEY_SIMPLEX, 0.65, (63, 255, 220), 2)
        canvas[r * th : (r + 1) * th, c * tw : (c + 1) * tw] = tile
    cv2.imwrite(str(out_path), canvas, [cv2.IMWRITE_JPEG_QUALITY, 92])


def build_trailer(args: argparse.Namespace) -> None:
    repo_root = Path(__file__).resolve().parent.parent
    shots_dir = args.shots_dir.resolve()
    renders_dir = repo_root / "site" / "_build" / "out" / "renders"
    gfx_script = repo_root / "tools" / "trailer_gfx.mjs"
    ffmpeg = get_ffmpeg()
    sts2_dir = discover_sts2_dir(args.sts2_dir)

    clips = find_clips(shots_dir)
    gfx_dir = shots_dir / "_trailer_gfx"
    if not args.skip_gfx or not (gfx_dir / "end_frames" / "end_128.png").exists():
        print("Rendering brand graphics & 129-frame animated End Card via headless Chrome...")
        run_cmd(["node", str(gfx_script), "--out-dir", str(gfx_dir)])

    with tempfile.TemporaryDirectory(prefix="fas_trailer_") as tmp:
        tmp_dir = Path(tmp)

        print("Decoding Slay the Spire 2 OST & SFX (read-only) and mastering audio...")
        master_m4a = extract_and_mix_audio(ffmpeg, sts2_dir, tmp_dir, args.ost, args.ost_start)

        print("Pre-trimming raw 1440p gameplay clips (-an, zero raw background audio)...")
        trim_s02 = pretrim_clip(ffmpeg, clips["grimoire"],   tmp_dir / "t02.mp4", 1.40, 51)
        trim_s04 = pretrim_clip(ffmpeg, clips["combat"],     tmp_dir / "t04.mp4", 3.35, 103)
        trim_s05 = pretrim_clip(ffmpeg, clips["combat"],     tmp_dir / "t05.mp4", 18.50, 51)
        trim_s06 = pretrim_clip(ffmpeg, clips["compendium"], tmp_dir / "t06.mp4", 0.60, 51)
        trim_s08 = pretrim_clip(ffmpeg, clips["compendium"], tmp_dir / "t08.mp4", 4.75, 51)
        trim_s11 = pretrim_clip(ffmpeg, clips["honing"],     tmp_dir / "t11.mp4", 4.55, 52)
        trim_s12_raw = pretrim_clip(ffmpeg, clips["combat"], tmp_dir / "t12.mp4", 14.60, 51)
        trim_s13 = pretrim_clip(ffmpeg, clips["honing"],     tmp_dir / "t13.mp4", 11.60, 51)

        # Apply subtle 1.08x center punch-in on Scene 12 (Neow's Fury close-up)
        trim_s12 = [subpixel_ken_burns(fr, 1.08, 0.50, 0.50) for fr in trim_s12_raw]

        print("Loading still captures, Chrome stickers & Godot shader loops...")
        img_04b = load_bgr(shots_dir / "04b-hand-hover-rare-pack-off.jpg")
        img_04  = load_bgr(shots_dir / "04-hand-hover-rare.jpg")
        img_06  = load_bgr(shots_dir / "06-library-grid.jpg")
        img_09  = load_bgr(shots_dir / "09-shop.jpg")
        img_03  = load_bgr(shots_dir / "03-hand-pack-off.jpg")
        img_02  = load_bgr(shots_dir / "02-hand-pack-on.jpg")
        img_01  = load_bgr(shots_dir / "01-settings-card-packs.jpg")
        img_01d = load_bgr(shots_dir / "01d-settings-finishes.jpg")

        knob        = load_rgba(gfx_dir / "knob.png")
        cap_hook    = load_rgba(gfx_dir / "cap_hook.png")
        cap_depth   = load_rgba(gfx_dir / "cap_depth.png")
        cap_fool    = load_rgba(gfx_dir / "cap_fool.png")
        cap_scale   = load_rgba(gfx_dir / "cap_scale.png")
        cap_visual  = load_rgba(gfx_dir / "cap_visual.png")
        cap_toggle  = load_rgba(gfx_dir / "cap_toggle.png")
        pill_off    = load_rgba(gfx_dir / "pill_pack_off.png")
        pill_on     = load_rgba(gfx_dir / "pill_pack_on.png")
        finishes_bg = load_bgr(gfx_dir / "finishes_bg.png")
        fin_metas   = [load_rgba(gfx_dir / f"finishes_meta_{i}.png") for i in range(4)]
        fin_loops   = load_finish_loops(renders_dir)
        end_frames  = [load_bgr(gfx_dir / "end_frames" / f"end_{i:03d}.png") for i in range(129)]

        all_frames: list[np.ndarray] = []

        # Scene 01 (F 0..102, 103 frames): Reaper Form split wipe
        for lf in range(103):
            t = lf / 102.0
            scale = 1.00 + 0.045 * t
            f_off = subpixel_ken_burns(img_04b, scale, 0.53, 0.58)
            f_on  = subpixel_ken_burns(img_04,  scale, 0.53, 0.58)
            if lf < 51:
                frame = f_off
            elif lf <= 80:
                p = ease_out_cubic((lf - 51) / 29.0)
                split_x = int(round(-40 + (W + 130) * p))
                frame = f_off.copy()
                vis_x = max(0, min(W, split_x))
                if vis_x > 0:
                    frame[:, :vis_x] = f_on[:, :vis_x]
                if 0 <= split_x < W:
                    # Crisp site-style divider: 1px ink outline + 4px warm paper + 1px ink outline
                    x_a = max(0, split_x - 3)
                    x_b = min(W, split_x + 4)
                    frame[:, x_a:x_b] = (23, 18, 15)
                    x_ia = max(0, split_x - 2)
                    x_ib = min(W, split_x + 3)
                    frame[:, x_ia:x_ib] = (240, 250, 255)
                frame = composite_rgba(frame, knob, split_x - 80, 785 - 80)
            else:
                frame = f_on
            frame = draw_sticker_with_spring(frame, cap_hook, lf, enter_f=56, x=40, y=H - 134)
            all_frames.append(frame)

        # Scene 02 (F 103..153, 51 frames): Forbidden Grimoire 3D depth parallax
        for lf in range(51):
            frame = subpixel_ken_burns(trim_s02[lf], 1.04, 0.50, 0.50)
            frame = draw_sticker_with_spring(frame, cap_depth, lf, enter_f=3, x=40, y=H - 134)
            all_frames.append(frame)

        # Scene 03 (F 154..205, 52 frames): 4-beat Rarity Ladder escalation
        slot_x = [120, 560, 1000, 1440]
        slot_y = 245
        tiers = ["common", "uncommon", "rare", "ancient"]
        beat_enter = [0, 13, 26, 39]
        for lf in range(52):
            frame = finishes_bg.copy()
            for idx, tier in enumerate(tiers):
                ef = beat_enter[idx]
                if lf < ef:
                    continue
                age = lf - ef
                p = ease_out_back(age / 7.0)
                alpha = min(1.0, (age + 1) / 3.0)
                card_scale = 0.84 + 0.16 * p
                card_dy = int(round((1.0 - p) * 28))
                shader_img = fin_loops[tier][lf % 36]
                frame = composite_rgba(frame, shader_img, slot_x[idx], slot_y + card_dy, alpha=alpha, scale=card_scale)
                meta_alpha = min(1.0, max(0.0, (age - 1) / 4.0))
                meta_dy = int(round((1.0 - ease_out_cubic(age / 7.0)) * 18))
                frame = composite_rgba(frame, fin_metas[idx], slot_x[idx] - 24, 800 + meta_dy, alpha=meta_alpha)
            all_frames.append(frame)

        # Scene 04 (F 206..308, 103 frames): The Drop - Fool combat & Discard Pick
        for lf in range(103):
            frame = trim_s04[lf].copy()
            frame = draw_sticker_with_spring(frame, cap_fool, lf, enter_f=4, exit_f=78, x=40, y=H - 134)
            all_frames.append(frame)

        # Scene 05 (F 309..359, 51 frames): Rapid lethal Strike combo
        for lf in range(51):
            all_frames.append(trim_s05[lf])

        # Scene 06 (F 360..410, 51 frames): Ironclad Compendium scroll
        for lf in range(51):
            all_frames.append(trim_s06[lf])

        # Scene 07 (F 411..462, 52 frames): Regent grid smooth diagonal pull-out
        for lf in range(52):
            t = lf / 51.0
            sc = 1.15 - 0.14 * ease_out_cubic(t)
            cx = 0.48 + 0.03 * t
            cy = 0.46 + 0.06 * t
            frame = subpixel_ken_burns(img_06, sc, cx, cy)
            frame = draw_sticker_with_spring(frame, cap_scale, lf, enter_f=3, x=40, y=H - 134)
            all_frames.append(frame)

        # Scene 08 (F 463..513, 51 frames): Ancient grid -> Brightest Flame
        for lf in range(51):
            all_frames.append(trim_s08[lf])

        # Scene 09 (F 514..565, 52 frames): Merchant shop smooth push-in
        for lf in range(52):
            t = lf / 51.0
            sc = 1.02 + 0.10 * ease_out_cubic(t)
            cx = 0.50 - 0.04 * t
            cy = 0.50 - 0.03 * t
            frame = subpixel_ken_burns(img_09, sc, cx, cy)
            frame = draw_sticker_with_spring(frame, cap_visual, lf, enter_f=3, x=40, y=H - 134)
            all_frames.append(frame)

        # Scene 10 (F 566..616, 51 frames): 4-beat Live Toggles & BaseLib settings
        for lf in range(51):
            if lf < 13:
                frame = subpixel_ken_burns(img_03, 1.01, 0.50, 0.55)
                frame = composite_rgba(frame, pill_off, W - 380, 74)
            elif lf < 25:
                frame = subpixel_ken_burns(img_02, 1.01, 0.50, 0.55)
                frame = composite_rgba(frame, pill_on, W - 380, 74)
            elif lf < 38:
                t = (lf - 25) / 12.0
                frame = subpixel_ken_burns(img_01, 1.03 + 0.05 * t, 0.53, 0.48)
            else:
                t = (lf - 38) / 12.0
                frame = subpixel_ken_burns(img_01d, 1.03 + 0.05 * t, 0.53, 0.48)
            frame = draw_sticker_with_spring(frame, cap_toggle, lf, enter_f=0, x=40, y=H - 134)
            all_frames.append(frame)

        # Scene 11 (F 617..668, 52 frames): Glowing Rare Honing reward
        for lf in range(52):
            all_frames.append(trim_s11[lf])

        # Scene 12 (F 669..719, 51 frames): Neow's Fury inspect punch-in
        for lf in range(51):
            all_frames.append(trim_s12[lf])

        # Scene 13 (F 720..770, 51 frames): Selecting Rare Honing green-gold comet
        for lf in range(51):
            all_frames.append(trim_s13[lf])

        # Scene 14 (F 771..899, 129 frames): Signature animated End Card
        all_frames.extend(end_frames)

        assert len(all_frames) == TOTAL_FRAMES, f"Expected {TOTAL_FRAMES} frames, got {len(all_frames)}"

        print("Encoding 1080p30 master trailer with mastered OST + SFX...")
        video_only = tmp_dir / "video_only.mp4"
        proc = subprocess.Popen(
            [
                ffmpeg, "-y",
                "-f", "rawvideo", "-vcodec", "rawvideo", "-pix_fmt", "bgr24",
                "-s", f"{W}x{H}", "-r", str(FPS), "-i", "-",
                "-c:v", "libx264", "-preset", "slow", "-crf", "16", "-pix_fmt", "yuv420p",
                "-movflags", "+faststart",
                str(video_only),
            ],
            stdin=subprocess.PIPE,
            stderr=subprocess.DEVNULL,
        )
        assert proc.stdin is not None
        try:
            for fr in all_frames:
                proc.stdin.write(fr.tobytes())
        finally:
            proc.stdin.close()
        if proc.wait() != 0:
            raise RuntimeError("FFmpeg failed encoding raw frames.")

        out_1080 = args.out.resolve()
        out_1080.parent.mkdir(parents=True, exist_ok=True)
        run_cmd(
            [
                ffmpeg, "-y",
                "-i", str(video_only),
                "-i", str(master_m4a),
                "-map", "0:v:0", "-map", "1:a:0",
                "-c:v", "copy", "-c:a", "copy",
                "-shortest", "-movflags", "+faststart",
                str(out_1080),
            ],
            capture=True,
        )

        # Lighter 720p web cut
        out_720 = args.web_out.resolve()
        out_720.parent.mkdir(parents=True, exist_ok=True)
        run_cmd(
            [
                ffmpeg, "-y", "-i", str(out_1080),
                "-vf", "scale=1280:720:flags=lanczos",
                "-c:v", "libx264", "-preset", "slow", "-crf", "21", "-pix_fmt", "yuv420p",
                "-c:a", "aac", "-b:a", "128k", "-movflags", "+faststart",
                str(out_720),
            ],
            capture=True,
        )

        # QA Contact Sheet & Milestone Frames
        qa_sheet = out_1080.with_name("trailer-30s-qa-sheet.jpg")
        make_qa_contact_sheet(all_frames, qa_sheet)

        if args.qa_dir is not None:
            args.qa_dir.mkdir(parents=True, exist_ok=True)
            milestones = {
                "qa_01_wipe.png": 59,
                "qa_03_finishes.png": 199,
                "qa_10_toggle.png": 584,
                "qa_13_comet.png": 766,
                "qa_14_endcard.png": 845,
            }
            for fname, fidx in milestones.items():
                cv2.imwrite(str(args.qa_dir / fname), all_frames[fidx])

        # Export beats/cut-sheet JSON
        beats_json = out_1080.with_name("trailer-30s-beats.json")
        beats = [round(k * BEAT_SEC, 4) for k in range(int(TOTAL_SEC / BEAT_SEC) + 1)]
        bars = [round(k * BAR_SEC, 4) for k in range(int(TOTAL_SEC / BAR_SEC) + 1)]
        beats_json.write_text(
            json.dumps(
                {
                    "fps": FPS,
                    "total_frames": TOTAL_FRAMES,
                    "duration_sec": TOTAL_SEC,
                    "bpm": BPM,
                    "ost_track": OST_TRACK,
                    "ost_bank": OST_BANK,
                    "ost_start_sec": round(OST_START_SEC if args.ost_start is None else args.ost_start, 4),
                    "beats_sec": beats,
                    "bars_sec": bars,
                    "scenes": [
                        {
                            **s,
                            "time_start": round(s["start"] / FPS, 3),
                            "time_end": round((s["start"] + s["count"]) / FPS, 3),
                        }
                        for s in SCENES
                    ],
                    "sfx_cues": SFX_CUES,
                },
                indent=2,
            ),
            encoding="utf-8",
        )

    print(f"Done!\n  1080p:    {out_1080}\n  720p web: {out_720}\n  QA sheet: {qa_sheet}\n  Beats:    {beats_json}")


def main() -> None:
    parser = argparse.ArgumentParser(description="Build 30s beat-synced Full Art Spire trailer.")
    parser.add_argument("--shots-dir", type=Path, default=Path("dist/screenshots"))
    parser.add_argument("--out", type=Path, default=Path("dist/screenshots/trailer-30s-1080p.mp4"))
    parser.add_argument("--web-out", type=Path, default=Path("dist/screenshots/trailer-30s-720p-web.mp4"))
    parser.add_argument("--sts2-dir", type=Path, default=None)
    parser.add_argument("--ost", type=Path, default=None, help="Optional external audio track override.")
    parser.add_argument("--ost-start", type=float, default=None, help="Start offset in seconds inside audio track.")
    parser.add_argument("--skip-gfx", action="store_true", help="Reuse existing Chrome overlays & end-card frames.")
    parser.add_argument("--qa-dir", type=Path, default=None, help="Optional folder for 5 full-res milestone PNGs.")
    build_trailer(parser.parse_args())


if __name__ == "__main__":
    main()
