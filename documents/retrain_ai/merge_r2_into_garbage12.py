"""
EcoLink R2 Dataset Merge Script (Lightning AI / Local)
- Mục đích: Gộp ảnh đã thẩm định từ gói export R2 (format ImageFolder: train/val/test/<class>/)
  vào bộ dataset gốc 12 lớp `data/garbage_classification/` để chạy retrain Stage-2 Classification
  (`train_stage2_yolo26s_cls.py`) hoặc Stage-1 Detection (`train_stage1_yolo26n_detect.py`).
- Tính năng:
  1. Tự tìm thư mục nguồn (`data/r2_import`, `data/ecolink-dataset-*`, hoặc truyền qua `--src`).
  2. Tự map lớp `glass` (10 lớp R2) -> `white-glass` (12 lớp Studio, đổi được qua `--glass-target`).
  3. Kiểm tra SHA-256 chống copy trùng ảnh nếu chạy lại nhiều lần.
"""

import argparse
import hashlib
import shutil
from collections import defaultdict
from pathlib import Path

IMAGE_EXTS = {".jpg", ".jpeg", ".png", ".webp"}

CLASSES_12 = {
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
}


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(65536), b""):
            h.update(chunk)
    return h.hexdigest()


def find_imagefolder_root(work_dir: Path, custom_src: str | None) -> Path:
    if custom_src:
        p = Path(custom_src)
        if not p.is_absolute():
            p = work_dir / p
        if not p.is_dir():
            raise FileNotFoundError(f"Không tìm thấy thư mục nguồn: {p}")
        return unwrap_nested_split_root(p)

    candidates = [
        work_dir / "data" / "r2_import",
        work_dir / "r2_import",
    ]
    if (work_dir / "data").is_dir():
        candidates.extend(sorted((work_dir / "data").glob("ecolink-dataset-*-imagefolder")))
    candidates.extend(sorted(work_dir.glob("ecolink-dataset-*-imagefolder")))
    for cand in candidates:
        if cand.is_dir():
            resolved = unwrap_nested_split_root(cand)
            if any((resolved / sp).is_dir() for sp in ("train", "val", "test")):
                return resolved

    raise FileNotFoundError(
        "Không tìm thấy thư mục dataset R2 (ImageFolder). "
        "Hãy giải nén vào `data/r2_import` hoặc truyền đường dẫn qua `--src <thư_mục>`."
    )


def unwrap_nested_split_root(root: Path) -> Path:
    """Nếu giải nén tạo thêm 1 lớp thư mục con chứa train/val/test thì tự đi vào trong 1 cấp."""
    if any((root / sp).is_dir() for sp in ("train", "val", "test")):
        return root
    subdirs = [d for d in root.iterdir() if d.is_dir()]
    for d in subdirs:
        if any((d / sp).is_dir() for sp in ("train", "val", "test")):
            return d
    return root


def find_dst_root(work_dir: Path, custom_dst: str | None) -> Path:
    if custom_dst:
        p = Path(custom_dst)
        if not p.is_absolute():
            p = work_dir / p
    else:
        p = work_dir / "data" / "garbage_classification"

    if not p.is_dir():
        raise FileNotFoundError(f"Không tìm thấy thư mục đích 12 lớp: {p}")
    return p


def collect_existing_hashes(dst_root: Path) -> set[str]:
    hashes: set[str] = set()
    for cls_name in CLASSES_12:
        cls_dir = dst_root / cls_name
        if not cls_dir.is_dir():
            continue
        for img_path in cls_dir.iterdir():
            if img_path.is_file() and img_path.suffix.lower() in IMAGE_EXTS:
                hashes.add(sha256_file(img_path))
    return hashes


def unique_target_path(target_dir: Path, src_path: Path) -> Path:
    stem = src_path.stem if src_path.stem.startswith("r2_") else f"r2_{src_path.stem}"
    ext = src_path.suffix.lower()
    candidate = target_dir / f"{stem}{ext}"
    idx = 1
    while candidate.exists():
        candidate = target_dir / f"{stem}_{idx}{ext}"
        idx += 1
    return candidate


def main() -> None:
    parser = argparse.ArgumentParser(description="Gộp ảnh từ gói export R2 vào data/garbage_classification/")
    parser.add_argument("--src", type=str, default=None, help="Thư mục ImageFolder tải từ R2 (mặc định: data/r2_import)")
    parser.add_argument("--dst", type=str, default=None, help="Thư mục dataset 12 lớp (mặc định: data/garbage_classification)")
    parser.add_argument(
        "--glass-target",
        type=str,
        default="white-glass",
        choices=["white-glass", "green-glass", "brown-glass"],
        help="Lớp đích cho nhãn `glass` từ R2 (mặc định: white-glass)",
    )
    parser.add_argument("--dry-run", action="store_true", help="Chỉ thống kê thử, không copy file")
    args = parser.parse_args()

    work_dir = Path.cwd()
    src_root = find_imagefolder_root(work_dir, args.src)
    dst_root = find_dst_root(work_dir, args.dst)

    class_map = {
        "glass": args.glass_target,
    }

    print(f"[+] Nguồn R2 (ImageFolder) : {src_root}")
    print(f"[+] Đích 12 lớp            : {dst_root}")
    print(f"[+] Map `glass` ->         : {args.glass_target}")
    if args.dry_run:
        print("[!] Chế độ DRY-RUN: chỉ kiểm tra, không ghi file.")

    print("[*] Đang quét SHA-256 ảnh hiện có để chống trùng lặp...")
    existing_hashes = collect_existing_hashes(dst_root)
    print(f"[+] Đã index {len(existing_hashes)} ảnh gốc.")

    copied_by_cls: dict[str, int] = defaultdict(int)
    skipped_dup = 0
    skipped_unknown_cls: set[str] = set()

    for split in ("train", "val", "test"):
        split_dir = src_root / split
        if not split_dir.is_dir():
            continue
        for cls_dir in sorted(split_dir.iterdir()):
            if not cls_dir.is_dir():
                continue
            target_cls = class_map.get(cls_dir.name, cls_dir.name)
            if target_cls not in CLASSES_12:
                skipped_unknown_cls.add(cls_dir.name)
                continue
            target_dir = dst_root / target_cls
            target_dir.mkdir(parents=True, exist_ok=True)

            for img_path in sorted(cls_dir.iterdir()):
                if not img_path.is_file() or img_path.suffix.lower() not in IMAGE_EXTS:
                    continue
                img_hash = sha256_file(img_path)
                if img_hash in existing_hashes:
                    skipped_dup += 1
                    continue
                existing_hashes.add(img_hash)
                out_path = unique_target_path(target_dir, img_path)
                if not args.dry_run:
                    shutil.copy2(img_path, out_path)
                copied_by_cls[target_cls] += 1

    total_copied = sum(copied_by_cls.values())
    print("\n================ KẾT QUẢ GỘP DATASET ================")
    if copied_by_cls:
        for cls_name, count in sorted(copied_by_cls.items()):
            print(f"  + {cls_name:<15}: +{count} ảnh")
    else:
        print("  (Không có ảnh mới nào cần copy)")
    print(f"  * Tổng ảnh mới đã gộp : {total_copied}")
    print(f"  * Bỏ qua do trùng SHA : {skipped_dup}")
    if skipped_unknown_cls:
        print(f"  * Lớp chưa map        : {sorted(skipped_unknown_cls)}")
    print("=====================================================")
    if not args.dry_run and total_copied > 0:
        print("[->] Tiếp theo bạn có thể chạy: python train_stage2_yolo26s_cls.py")


if __name__ == "__main__":
    main()
