"""
EcoLink Local Retrain — Bước 1: Tách, Lọc & Chuẩn hóa Tài nguyên Ảnh vào data/garbage_classification/

Tính năng chính:
1. Tự động nhận diện nhiều cấu trúc nguồn tải về:
   - File nén `.zip` (tự giải nén tạm và dọn sau khi chạy).
   - Thư mục ImageFolder có split (`train/<class>/`, `val/<class>/`, `test/<class>/` — chuẩn export R2 EcoLink).
   - Thư mục phân lớp trực tiếp (`<class>/*.jpg` — chuẩn Kaggle/Roboflow Classification).
   - Thư mục YOLO Detection (`data.yaml` + `images/` + `labels/` — tự lấy lớp chính của ảnh hoặc crop đối tượng khi bật `--yolo-crop`).
2. Chuẩn hóa & Map nhãn linh hoạt về đúng 12 lớp EcoLink (`CLASSES_12`).
3. Bộ lọc chất lượng 5 tầng (Data Hygiene Gate):
   - Tầng 1: Định dạng & kiểm tra ảnh hỏng (corrupt/truncated) + tự xoay đúng hướng EXIF.
   - Tầng 2: Lọc ảnh quá nhỏ (`--min-size`, mặc định 96px) hoặc tỷ lệ dị thường (`--max-aspect`, mặc định 4.5).
   - Tầng 3: Lọc ảnh quá mờ bằng Laplacian Variance (`--min-blur-score`, mặc định 18.0; đặt 0 để tắt).
   - Tầng 4: Chống trùng tuyệt đối bằng `SHA-256` so với toàn bộ `data/garbage_classification/`.
   - Tầng 5: Chống gần trùng lặp bằng `dHash 64-bit` (Hamming distance <= `--dhash-threshold`, mặc định 4).
4. Quản lý an toàn:
   - Ảnh đạt chuẩn được lưu dạng RGB `.jpg` sạch với tiền tố `r2_` (để script train ưu tiên giữ 100%).
   - Ảnh bị loại được tách vào `data/_quarantine/<run_id>/<reason>/` kèm `ingest_report.json`.
   - Hỗ trợ `--dry-run` để xem trước và `--rollback <ingest_report.json>` để hoàn tác sạch sẽ.

Ví dụ sử dụng:
  # Chạy thử (không ghi file) từ gói .zip hoặc thư mục R2
  python scripts/retrain_local/01_ingest_and_filter.py --src data/r2_export.zip --dry-run

  # Chạy thật, đưa ảnh đạt chuẩn vào data/garbage_classification/
  python scripts/retrain_local/01_ingest_and_filter.py --src data/r2_import

  # Hoàn tác một đợt ingest nếu cần
  python scripts/retrain_local/01_ingest_and_filter.py --rollback data/_quarantine/<run_id>/ingest_report.json
"""

from __future__ import annotations

import argparse
import hashlib
import json
import shutil
import tempfile
import zipfile
from collections import defaultdict
from datetime import datetime
from pathlib import Path
from typing import Iterable

import cv2
import numpy as np
from PIL import Image, ImageOps

IMAGE_EXTS = {".jpg", ".jpeg", ".png", ".webp", ".bmp"}

CLASSES_12 = (
    "battery",
    "biological",
    "brown-glass",
    "cardboard",
    "clothes",
    "green-glass",
    "metal",
    "paper",
    "plastic",
    "shoes",
    "trash",
    "white-glass",
)
CLASSES_12_SET = set(CLASSES_12)

DEFAULT_ALIAS_MAP: dict[str, str] = {
    # Nhóm hữu cơ
    "organic": "biological",
    "food": "biological",
    "food-waste": "biological",
    "biodegradable": "biological",
    "compost": "biological",
    # Nhóm pin / rác điện tử
    "batteries": "battery",
    "e-waste": "battery",
    "ewaste": "battery",
    # Nhóm kim loại
    "can": "metal",
    "cans": "metal",
    "aluminum": "metal",
    "aluminium": "metal",
    "steel": "metal",
    "tin": "metal",
    "iron": "metal",
    # Nhóm giấy & carton
    "carton": "cardboard",
    "box": "cardboard",
    "boxes": "cardboard",
    "papers": "paper",
    "newspaper": "paper",
    "book": "paper",
    "magazine": "paper",
    # Nhóm nhựa
    "plastics": "plastic",
    "pet": "plastic",
    "hdpe": "plastic",
    "bottle": "plastic",
    "plastic-bottle": "plastic",
    # Nhóm vải & giày dép
    "clothing": "clothes",
    "textile": "clothes",
    "textiles": "clothes",
    "fabric": "clothes",
    "shoe": "shoes",
    "footwear": "shoes",
    # Nhóm rác thường
    "general": "trash",
    "other": "trash",
    "residual": "trash",
    "non-recyclable": "trash",
    "non_recyclable": "trash",
    "waste": "trash",
    "garbage": "trash",
}


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(65536), b""):
            h.update(chunk)
    return h.hexdigest()


def compute_dhash(img: Image.Image, hash_size: int = 8) -> int:
    gray = img.convert("L").resize((hash_size + 1, hash_size), Image.Resampling.BILINEAR)
    arr = np.asarray(gray, dtype=np.int16)
    diff = arr[:, 1:] > arr[:, :-1]
    bits = 0
    for val in diff.flatten():
        bits = (bits << 1) | int(val)
    return bits


def hamming_distance(a: int, b: int) -> int:
    return (a ^ b).bit_count()


def compute_blur_score(img_rgb: Image.Image) -> float:
    """Tính phương sai Laplacian trên ảnh grayscale chuẩn hóa 256px (càng thấp càng mờ)."""
    resized = img_rgb.resize((256, 256), Image.Resampling.BILINEAR)
    gray = cv2.cvtColor(np.asarray(resized), cv2.COLOR_RGB2GRAY)
    return float(cv2.Laplacian(gray, cv2.CV_64F).var())


def normalize_label(raw_label: str, alias_map: dict[str, str]) -> str | None:
    cleaned = raw_label.strip().lower().replace("_", "-").replace(" ", "-")
    if cleaned in CLASSES_12_SET:
        return cleaned
    mapped = alias_map.get(cleaned)
    if mapped in CLASSES_12_SET:
        return mapped
    return None


def parse_extra_map(raw: str | None) -> dict[str, str]:
    result: dict[str, str] = {}
    if not raw:
        return result
    for pair in raw.split(","):
        pair = pair.strip()
        if not pair or ":" not in pair:
            continue
        k, v = pair.split(":", 1)
        result[k.strip().lower().replace("_", "-")] = v.strip().lower()
    return result


def unwrap_single_subdir(root: Path) -> Path:
    """Đi sâu vào thư mục con nếu giải nén tạo ra 1 thư mục bọc duy nhất."""
    cur = root
    for _ in range(3):
        entries = [p for p in cur.iterdir() if not p.name.startswith(".") and p.name != "__MACOSX"]
        if len(entries) == 1 and entries[0].is_dir():
            # Dừng lại nếu thư mục duy nhất đó chính là 1 lớp hợp lệ hoặc split
            name_low = entries[0].name.lower()
            if name_low in CLASSES_12_SET or name_low in {"train", "val", "valid", "test", "images"}:
                break
            cur = entries[0]
        else:
            break
    return cur


def detect_source_format(src_root: Path) -> str:
    if any((src_root / sp).is_dir() for sp in ("train", "val", "valid", "test")):
        return "imagefolder_splits"
    if (src_root / "images").is_dir() and (src_root / "labels").is_dir():
        return "yolo_detect"
    subdirs = [d for d in src_root.iterdir() if d.is_dir()]
    if subdirs:
        return "class_folders"
    return "unknown"


def load_yolo_names(src_root: Path) -> dict[int, str]:
    for name in ("data.yaml", "dataset.yaml", "classes.txt"):
        p = src_root / name
        if not p.is_file():
            continue
        if p.suffix == ".txt":
            lines = [ln.strip() for ln in p.read_text(encoding="utf-8").splitlines() if ln.strip()]
            return {i: ln for i, ln in enumerate(lines)}
        import yaml  # local import

        cfg = yaml.safe_load(p.read_text(encoding="utf-8")) or {}
        names = cfg.get("names")
        if isinstance(names, list):
            return {i: str(n) for i, n in enumerate(names)}
        if isinstance(names, dict):
            return {int(k): str(v) for k, v in names.items()}
    return {}


def iter_source_items(
    src_root: Path,
    fmt: str,
) -> Iterable[tuple[Path, str, tuple[float, float, float, float] | None]]:
    """
    Trả về tuple (image_path, raw_class_name, optional_yolo_bbox_xywhn).
    """
    if fmt == "imagefolder_splits":
        for sp in ("train", "val", "valid", "test"):
            sp_dir = src_root / sp
            if not sp_dir.is_dir():
                continue
            for cls_dir in sorted(sp_dir.iterdir()):
                if not cls_dir.is_dir():
                    continue
                for img_p in sorted(cls_dir.rglob("*")):
                    if img_p.is_file() and img_p.suffix.lower() in IMAGE_EXTS:
                        yield (img_p, cls_dir.name, None)
    elif fmt == "class_folders":
        for cls_dir in sorted(src_root.iterdir()):
            if not cls_dir.is_dir() or cls_dir.name.startswith("_"):
                continue
            for img_p in sorted(cls_dir.rglob("*")):
                if img_p.is_file() and img_p.suffix.lower() in IMAGE_EXTS:
                    yield (img_p, cls_dir.name, None)
    elif fmt == "yolo_detect":
        names_map = load_yolo_names(src_root)
        images_dir = src_root / "images"
        labels_dir = src_root / "labels"
        for img_p in sorted(images_dir.rglob("*")):
            if not img_p.is_file() or img_p.suffix.lower() not in IMAGE_EXTS:
                continue
            rel = img_p.relative_to(images_dir)
            lbl_p = (labels_dir / rel).with_suffix(".txt")
            if not lbl_p.is_file():
                continue
            lines = [ln.strip() for ln in lbl_p.read_text(encoding="utf-8").splitlines() if ln.strip()]
            if not lines:
                continue
            # Chọn bbox có diện tích lớn nhất làm nhãn đại diện
            best = None
            best_area = -1.0
            for ln in lines:
                parts = ln.split()
                if len(parts) < 5:
                    continue
                try:
                    cid = int(float(parts[0]))
                    cx, cy, bw, bh = map(float, parts[1:5])
                except ValueError:
                    continue
                area = bw * bh
                if area > best_area:
                    best_area = area
                    best = (cid, (cx, cy, bw, bh))
            if best is None:
                continue
            cid, bbox = best
            raw_cls = names_map.get(cid, str(cid))
            yield (img_p, raw_cls, bbox)


def index_existing_dataset(dst_root: Path) -> tuple[set[str], list[int]]:
    """Index SHA-256 và dHash của toàn bộ ảnh đang có trong data/garbage_classification/."""
    sha_set: set[str] = set()
    dhash_list: list[int] = []
    for cls_name in CLASSES_12:
        cls_dir = dst_root / cls_name
        if not cls_dir.is_dir():
            continue
        for img_p in cls_dir.iterdir():
            if not img_p.is_file() or img_p.suffix.lower() not in IMAGE_EXTS:
                continue
            try:
                sha_set.add(sha256_file(img_p))
                with Image.open(img_p) as im:
                    dhash_list.append(compute_dhash(im))
            except Exception:
                continue
    return sha_set, dhash_list


def is_near_duplicate(dh: int, existing_dhashes: list[int], threshold: int) -> bool:
    if threshold < 0:
        return False
    for prev in existing_dhashes:
        if hamming_distance(dh, prev) <= threshold:
            return True
    return False


def unique_output_path(target_dir: Path, prefix: str, run_tag: str, src_stem: str) -> Path:
    safe_stem = "".join(ch if ch.isalnum() or ch in ("-", "_") else "_" for ch in src_stem)[:64]
    base = f"{prefix}{run_tag}_{safe_stem}" if not safe_stem.startswith(prefix) else safe_stem
    cand = target_dir / f"{base}.jpg"
    idx = 1
    while cand.exists():
        cand = target_dir / f"{base}_{idx}.jpg"
        idx += 1
    return cand


def quarantine_file(
    quarantine_root: Path,
    reason: str,
    src_path: Path,
    copy_files: bool,
    dry_run: bool,
) -> None:
    if dry_run or not copy_files:
        return
    q_dir = quarantine_root / reason
    q_dir.mkdir(parents=True, exist_ok=True)
    dst = q_dir / src_path.name
    idx = 1
    while dst.exists():
        dst = q_dir / f"{src_path.stem}_{idx}{src_path.suffix}"
        idx += 1
    try:
        shutil.copy2(src_path, dst)
    except Exception:
        pass


def rollback_from_manifest(manifest_path: Path) -> None:
    if not manifest_path.is_file():
        raise FileNotFoundError(f"Không tìm thấy file manifest: {manifest_path}")
    data = json.loads(manifest_path.read_text(encoding="utf-8"))
    added_files: list[str] = data.get("added_files", [])
    removed = 0
    missing = 0
    for f_str in added_files:
        p = Path(f_str)
        if p.is_file():
            p.unlink()
            removed += 1
        else:
            missing += 1
    print("================ HOÀN TÁC (ROLLBACK) ================")
    print(f"  * Manifest        : {manifest_path}")
    print(f"  * Đã xóa          : {removed} ảnh")
    print(f"  * Không còn tồn tại: {missing} ảnh")
    print("=====================================================")


def main() -> None:
    parser = argparse.ArgumentParser(
        description="Tách, lọc chất lượng và đưa ảnh tài nguyên mới vào data/garbage_classification/."
    )
    parser.add_argument("--src", type=str, default=None, help="Đường dẫn file .zip hoặc thư mục nguồn tải về.")
    parser.add_argument(
        "--dst",
        type=str,
        default="data/garbage_classification",
        help="Thư mục đích 12 lớp (mặc định: data/garbage_classification).",
    )
    parser.add_argument(
        "--glass-target",
        type=str,
        default="white-glass",
        choices=["white-glass", "green-glass", "brown-glass"],
        help="Lớp đích khi nguồn chỉ có nhãn chung `glass` (mặc định: white-glass).",
    )
    parser.add_argument(
        "--extra-map",
        type=str,
        default=None,
        help="Bổ sung bảng map nhãn dạng `old1:new1,old2:new2`.",
    )
    parser.add_argument("--prefix", type=str, default="r2_", help="Tiền tố file đầu ra (mặc định: r2_).")
    parser.add_argument("--min-size", type=int, default=96, help="Cạnh nhỏ nhất tối thiểu tính bằng px (mặc định: 96).")
    parser.add_argument("--max-aspect", type=float, default=4.5, help="Tỷ lệ khung hình tối đa w/h hoặc h/w (mặc định: 4.5).")
    parser.add_argument(
        "--min-blur-score",
        type=float,
        default=18.0,
        help="Ngưỡng độ nét Laplacian Variance tối thiểu (0 để tắt lọc mờ, mặc định: 18.0).",
    )
    parser.add_argument(
        "--dhash-threshold",
        type=int,
        default=4,
        help="Ngưỡng khoảng cách Hamming cho dHash chống ảnh gần trùng (-1 để tắt, mặc định: 4).",
    )
    parser.add_argument(
        "--yolo-crop",
        action="store_true",
        help="Nếu nguồn là YOLO detect, tự động cắt (crop) vùng bbox lớn nhất trước khi lưu.",
    )
    parser.add_argument("--no-quarantine-copy", action="store_true", help="Không copy ảnh bị loại sang data/_quarantine/.")
    parser.add_argument("--dry-run", action="store_true", help="Chạy thử & in báo cáo, không ghi file vào đích.")
    parser.add_argument("--rollback", type=str, default=None, help="Hoàn tác toàn bộ ảnh đã thêm theo file ingest_report.json.")
    args = parser.parse_args()

    work_dir = Path.cwd()

    if args.rollback:
        rb_path = Path(args.rollback)
        if not rb_path.is_absolute():
            rb_path = work_dir / rb_path
        rollback_from_manifest(rb_path)
        return

    if not args.src:
        parser.error("Cần truyền --src <thư_mục_hoặc_file_zip> (hoặc dùng --rollback <report.json>).")

    src_arg = Path(args.src)
    if not src_arg.is_absolute():
        src_arg = work_dir / src_arg
    if not src_arg.exists():
        raise FileNotFoundError(f"Không tìm thấy nguồn tải về: {src_arg}")

    dst_root = Path(args.dst)
    if not dst_root.is_absolute():
        dst_root = work_dir / dst_root
    if not dst_root.is_dir():
        raise FileNotFoundError(f"Không tìm thấy thư mục đích 12 lớp: {dst_root}")

    alias_map = dict(DEFAULT_ALIAS_MAP)
    alias_map["glass"] = args.glass_target
    alias_map.update(parse_extra_map(args.extra_map))

    run_id = datetime.now().strftime("%Y%m%d_%H%M%S")
    run_tag = datetime.now().strftime("%Y%m%d")
    quarantine_root = dst_root.parent / "_quarantine" / run_id

    temp_extract_dir: Path | None = None
    try:
        if src_arg.is_file() and src_arg.suffix.lower() == ".zip":
            temp_extract_dir = Path(tempfile.mkdtemp(prefix="ecolink_ingest_"))
            print(f"[*] Đang giải nén file ZIP tạm: {src_arg} -> {temp_extract_dir}")
            with zipfile.ZipFile(src_arg, "r") as zf:
                zf.extractall(temp_extract_dir)
            src_root = unwrap_single_subdir(temp_extract_dir)
        elif src_arg.is_dir():
            src_root = unwrap_single_subdir(src_arg)
        else:
            raise ValueError(f"Nguồn không hợp lệ (chỉ hỗ trợ thư mục hoặc file .zip): {src_arg}")

        fmt = detect_source_format(src_root)
        if fmt == "unknown":
            raise RuntimeError(
                f"Không nhận diện được cấu trúc dữ liệu trong {src_root}. "
                "Hỗ trợ: ImageFolder (train/val/test/<class>), thư mục <class>/, hoặc YOLO (images/ + labels/)."
            )

        print(f"[+] Nguồn dữ liệu     : {src_root} (format={fmt})")
        print(f"[+] Thư mục đích      : {dst_root}")
        print(f"[+] Chế độ            : {'DRY-RUN (chỉ mô phỏng)' if args.dry_run else 'LIVE (ghi file thật)'}")
        print(
            f"[+] Ngưỡng lọc        : min_size={args.min_size}px | max_aspect={args.max_aspect} "
            f"| min_blur={args.min_blur_score} | dhash_dist<={args.dhash_threshold}"
        )

        print("[*] Đang lập chỉ mục SHA-256 & dHash của bộ dataset gốc...")
        existing_sha, existing_dhashes = index_existing_dataset(dst_root)
        print(f"[+] Đã index {len(existing_sha)} ảnh gốc hiện có.")

        accepted_by_cls: dict[str, int] = defaultdict(int)
        rejected_by_reason: dict[str, int] = defaultdict(int)
        unknown_classes: set[str] = set()
        added_files: list[str] = []
        rejected_samples: list[dict[str, str]] = []

        total_scanned = 0
        for img_path, raw_cls, bbox in iter_source_items(src_root, fmt):
            total_scanned += 1
            target_cls = normalize_label(raw_cls, alias_map)
            if target_cls is None:
                unknown_classes.add(raw_cls)
                rejected_by_reason["unknown_class"] += 1
                rejected_samples.append({"file": str(img_path), "reason": f"unknown_class:{raw_cls}"})
                quarantine_file(quarantine_root, "unknown_class", img_path, not args.no_quarantine_copy, args.dry_run)
                continue

            # Tầng 4 (nhanh): Kiểm tra trùng SHA-256 file gốc trước
            try:
                raw_sha = sha256_file(img_path)
            except Exception:
                rejected_by_reason["unreadable"] += 1
                rejected_samples.append({"file": str(img_path), "reason": "unreadable"})
                continue

            if raw_sha in existing_sha:
                rejected_by_reason["duplicate_sha256"] += 1
                quarantine_file(quarantine_root, "duplicate_sha256", img_path, not args.no_quarantine_copy, args.dry_run)
                continue

            # Tầng 1: Mở ảnh & chuẩn hóa EXIF/RGB
            try:
                with Image.open(img_path) as im_raw:
                    im_raw.load()
                    im_rgb = ImageOps.exif_transpose(im_raw).convert("RGB")
            except Exception:
                rejected_by_reason["corrupt_image"] += 1
                rejected_samples.append({"file": str(img_path), "reason": "corrupt_image"})
                quarantine_file(quarantine_root, "corrupt_image", img_path, not args.no_quarantine_copy, args.dry_run)
                continue

            # Tùy chọn crop bbox cho nguồn YOLO
            if bbox is not None and args.yolo_crop:
                cx, cy, bw, bh = bbox
                w0, h0 = im_rgb.size
                x1 = max(0, int((cx - bw * 0.5) * w0))
                y1 = max(0, int((cy - bh * 0.5) * h0))
                x2 = min(w0, int((cx + bw * 0.5) * w0))
                y2 = min(h0, int((cy + bh * 0.5) * h0))
                if x2 - x1 >= args.min_size and y2 - y1 >= args.min_size:
                    im_rgb = im_rgb.crop((x1, y1, x2, y2))

            # Tầng 2: Kích thước & tỷ lệ khung hình
            w, h = im_rgb.size
            if min(w, h) < args.min_size:
                rejected_by_reason["too_small"] += 1
                rejected_samples.append({"file": str(img_path), "reason": f"too_small:{w}x{h}"})
                quarantine_file(quarantine_root, "too_small", img_path, not args.no_quarantine_copy, args.dry_run)
                continue

            aspect = max(w / h, h / w)
            if aspect > args.max_aspect:
                rejected_by_reason["bad_aspect_ratio"] += 1
                rejected_samples.append({"file": str(img_path), "reason": f"bad_aspect_ratio:{aspect:.2f}"})
                quarantine_file(quarantine_root, "bad_aspect_ratio", img_path, not args.no_quarantine_copy, args.dry_run)
                continue

            # Tầng 3: Kiểm tra độ mờ (Blur)
            if args.min_blur_score > 0:
                blur_score = compute_blur_score(im_rgb)
                if blur_score < args.min_blur_score:
                    rejected_by_reason["blurry"] += 1
                    rejected_samples.append({"file": str(img_path), "reason": f"blurry:{blur_score:.1f}"})
                    quarantine_file(quarantine_root, "blurry", img_path, not args.no_quarantine_copy, args.dry_run)
                    continue

            # Tầng 5: Kiểm tra gần trùng lặp bằng dHash
            dh = compute_dhash(im_rgb)
            if is_near_duplicate(dh, existing_dhashes, args.dhash_threshold):
                rejected_by_reason["near_duplicate_dhash"] += 1
                quarantine_file(
                    quarantine_root, "near_duplicate_dhash", img_path, not args.no_quarantine_copy, args.dry_run
                )
                continue

            # Đạt toàn bộ 5 tầng lọc -> lưu vào data/garbage_classification/<target_cls>/
            target_dir = dst_root / target_cls
            out_path = unique_output_path(target_dir, args.prefix, run_tag, img_path.stem)
            if not args.dry_run:
                target_dir.mkdir(parents=True, exist_ok=True)
                im_rgb.save(out_path, format="JPEG", quality=92, optimize=True)
                existing_sha.add(sha256_file(out_path))
                added_files.append(str(out_path.resolve()))
            existing_sha.add(raw_sha)
            existing_dhashes.append(dh)
            accepted_by_cls[target_cls] += 1

        total_accepted = sum(accepted_by_cls.values())
        total_rejected = sum(rejected_by_reason.values())

        report = {
            "run_id": run_id,
            "dry_run": args.dry_run,
            "source": str(src_arg.resolve()),
            "source_format": fmt,
            "destination": str(dst_root.resolve()),
            "filters": {
                "min_size": args.min_size,
                "max_aspect": args.max_aspect,
                "min_blur_score": args.min_blur_score,
                "dhash_threshold": args.dhash_threshold,
                "glass_target": args.glass_target,
            },
            "summary": {
                "total_scanned": total_scanned,
                "total_accepted": total_accepted,
                "total_rejected": total_rejected,
            },
            "accepted_by_class": dict(sorted(accepted_by_cls.items())),
            "rejected_by_reason": dict(sorted(rejected_by_reason.items())),
            "unknown_classes": sorted(unknown_classes),
            "added_files": added_files,
            "rejected_samples_preview": rejected_samples[:200],
        }

        if not args.dry_run:
            quarantine_root.mkdir(parents=True, exist_ok=True)
            report_path = quarantine_root / "ingest_report.json"
            report_path.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
        else:
            report_path = None

        print("\n================ KẾT QUẢ TÁCH & LỌC TÀI NGUYÊN ================")
        print(f"  * Tổng ảnh quét       : {total_scanned}")
        print(f"  * Ảnh đạt chuẩn (mới) : {total_accepted}")
        print(f"  * Ảnh bị loại         : {total_rejected}")
        if accepted_by_cls:
            print("  -- Chi tiết ảnh mới theo lớp --")
            for cls_name, cnt in sorted(accepted_by_cls.items()):
                print(f"     + {cls_name:<15}: +{cnt} ảnh")
        if rejected_by_reason:
            print("  -- Lý do loại --")
            for reason, cnt in sorted(rejected_by_reason.items()):
                print(f"     - {reason:<22}: {cnt} ảnh")
        if unknown_classes:
            print(f"  * Lớp chưa map        : {sorted(unknown_classes)}")
        if report_path:
            print(f"  * Báo cáo & Rollback  : {report_path}")
        print("===============================================================")
    finally:
        if temp_extract_dir and temp_extract_dir.exists():
            shutil.rmtree(temp_extract_dir, ignore_errors=True)


if __name__ == "__main__":
    main()
