"""
EcoLink Local Retrain — Bước 2: Huấn luyện Stage-2 Image Classifier (YOLO26s-cls)
Thay thế & chuẩn hóa từ `data/garbage_classification/train.py` và
`documents/retrain_ai/train_stage2_yolo26s_cls.py`, tối ưu cho GPU RTX 3050 4GB VRAM.

Điểm cải tiến so với `data/garbage_classification/train.py`:
1. Không hardcode đường dẫn máy cá nhân (`G:\\...`); tự tìm `data/garbage_classification/`.
2. Chia dữ liệu `group` (mặc định): khử trùng SHA-256 + gom nhóm dHash 64-bit,
   chia 70% Train / 20% Val / 10% Test mù (chống rò rỉ dữ liệu, đồng bộ Stage-1).
   Vẫn hỗ trợ `--split-mode quick` (dùng `split_classify_dataset` của Ultralytics như bản gốc).
3. Cân bằng lớp (`--max-per-class 1050`) nhưng **luôn ưu tiên giữ 100% ảnh mới (`r2_*`)**.
4. Tối ưu VRAM cho RTX 3050 4GB (`batch=16`, `nbs=64`, `amp=True`, `workers=2`, `cache=False`,
   `PYTORCH_CUDA_ALLOC_CONF=max_split_size_mb:128`).
5. Đánh giá streaming trên tập Test mù: Top-1 Accuracy 12 lớp & 6 nhóm EcoLink,
   xuất báo cáo JSON `outputs/stage2_eval_report.json`.

Ví dụ:
  # Chỉ kiểm tra & chia dữ liệu (chạy được trên CPU, chưa train)
  python scripts/retrain_local/02_train_stage2_cls.py --prepare-only

  # Train chuẩn RTX 3050 4GB VRAM (mặc định)
  python scripts/retrain_local/02_train_stage2_cls.py --vram 4gb --epochs 40 --imgsz 256

  # Train nhanh kiểu `train.py` gốc (80/20, imgsz=224, vẫn tối ưu batch theo VRAM)
  python scripts/retrain_local/02_train_stage2_cls.py --split-mode quick --imgsz 224 --epochs 30
"""

from __future__ import annotations

import argparse
import gc
import hashlib
import json
import os
import random
import shutil
from collections import defaultdict
from datetime import datetime
from pathlib import Path

os.environ.setdefault("WANDB_DISABLED", "true")
os.environ.setdefault("PYTORCH_CUDA_ALLOC_CONF", "max_split_size_mb:128")

from PIL import Image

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

MAP_12_TO_6 = {
    "plastic": "plastic",
    "paper": "paper",
    "cardboard": "cardboard",
    "metal": "metal",
    "brown-glass": "glass",
    "green-glass": "glass",
    "white-glass": "glass",
    "battery": "trash",
    "biological": "trash",
    "clothes": "trash",
    "shoes": "trash",
    "trash": "trash",
}

VRAM_PROFILES = {
    "4gb": {"batch": 16, "nbs": 64, "workers": 2, "cache": False},
    "8gb": {"batch": 32, "nbs": 64, "workers": 4, "cache": False},
    "16gb": {"batch": 64, "nbs": 64, "workers": 4, "cache": True},
}


def compute_dhash(img: Image.Image, hash_size: int = 8) -> int:
    gray = img.convert("L").resize((hash_size + 1, hash_size), Image.Resampling.BILINEAR)
    raw = gray.tobytes()
    bits = 0
    for row in range(hash_size):
        offset = row * (hash_size + 1)
        for col in range(hash_size):
            bits = (bits << 1) | (1 if raw[offset + col] > raw[offset + col + 1] else 0)
    return bits


def find_dataset_root(work_dir: Path, custom_src: str | None) -> Path:
    candidates = []
    if custom_src:
        p = Path(custom_src)
        candidates.append(p if p.is_absolute() else work_dir / p)
    else:
        candidates.extend([
            work_dir / "data" / "garbage_classification",
            work_dir.parent / "data" / "garbage_classification",
        ])

    for cand in candidates:
        if cand.is_dir() and all((cand / c).is_dir() for c in CLASSES_12):
            return cand
    raise FileNotFoundError(
        "Không tìm thấy thư mục dataset 12 lớp `data/garbage_classification/`. "
        "Hãy truyền đường dẫn qua `--data <thư_mục>`."
    )


def prepare_group_split(
    src_root: Path,
    split_root: Path,
    max_per_class: int,
    priority_prefix: str,
    seed: int,
) -> dict[str, dict[str, int]]:
    """
    Khử trùng SHA-256, gom nhóm dHash 64-bit, giữ 100% ảnh mới (priority_prefix)
    trong hạn mức max_per_class rồi chia 70% train / 20% val / 10% test mù.
    """
    rng = random.Random(seed)
    if split_root.exists():
        shutil.rmtree(split_root)

    seen_sha256: set[str] = set()
    split_counts: dict[str, dict[str, int]] = {
        "train": defaultdict(int),
        "val": defaultdict(int),
        "test": defaultdict(int),
    }

    for cls in CLASSES_12:
        cls_dir = src_root / cls
        dhash_groups: dict[int, list[Path]] = defaultdict(list)

        for img_path in sorted(cls_dir.iterdir()):
            if not img_path.is_file() or img_path.suffix.lower() not in IMAGE_EXTS:
                continue
            try:
                sha = hashlib.sha256(img_path.read_bytes()).hexdigest()
                if sha in seen_sha256:
                    continue
                with Image.open(img_path) as im:
                    dh = compute_dhash(im)
            except Exception:
                continue
            seen_sha256.add(sha)
            dhash_groups[dh].append(img_path)

        # Ưu tiên nhóm có chứa ảnh mới (`r2_*`) lên đầu để không bao giờ bị cắt bỏ
        priority_groups: list[list[Path]] = []
        base_groups: list[list[Path]] = []
        for g in dhash_groups.values():
            if any(p.name.startswith(priority_prefix) for p in g):
                priority_groups.append(g)
            else:
                base_groups.append(g)

        rng.shuffle(priority_groups)
        rng.shuffle(base_groups)
        ordered_groups = priority_groups + base_groups

        kept_groups: list[list[Path]] = []
        count_cls = 0
        for g in ordered_groups:
            has_priority = any(p.name.startswith(priority_prefix) for p in g)
            if count_cls >= max_per_class and not has_priority:
                break
            kept_groups.append(g)
            count_cls += len(g)

        rng.shuffle(kept_groups)
        n_groups = len(kept_groups)
        n_train = int(n_groups * 0.70)
        n_val = int(n_groups * 0.20)

        for idx, g in enumerate(kept_groups):
            split_name = "train" if idx < n_train else ("val" if idx < n_train + n_val else "test")
            out_dir = split_root / split_name / cls
            out_dir.mkdir(parents=True, exist_ok=True)
            for p in g:
                shutil.copy2(p, out_dir / p.name)
                split_counts[split_name][cls] += 1

    return {sp: dict(sorted(cnts.items())) for sp, cnts in split_counts.items()}


def resolve_base_weights(work_dir: Path, custom_weights: str | None, resume_from_prod: bool) -> str:
    if custom_weights:
        return custom_weights
    if resume_from_prod:
        for cand in (
            work_dir / "src" / "Ecolink.AiService" / "models" / "yolo26s_waste_cls.pt",
            work_dir / "outputs" / "yolo26s_waste_cls.pt",
        ):
            if cand.is_file():
                return str(cand)
    return "yolo26s-cls.pt"


def evaluate_test_split(model_path: Path, test_dir: Path, imgsz: int, batch: int, device: str | int) -> dict:
    from ultralytics.models.yolo import YOLO  # type: ignore[attr-defined]

    best_model = YOLO(str(model_path))
    c12 = 0
    c6 = 0
    total = 0
    per_class: dict[str, dict[str, int]] = {}

    for true_12 in CLASSES_12:
        cls_dir = test_dir / true_12
        if not cls_dir.is_dir():
            continue
        test_files = [str(p) for p in sorted(cls_dir.iterdir()) if p.is_file() and p.suffix.lower() in IMAGE_EXTS]
        if not test_files:
            continue

        cls_ok12 = 0
        cls_ok6 = 0
        cls_total = 0
        for start in range(0, len(test_files), batch):
            chunk = test_files[start : start + batch]
            preds = best_model.predict(chunk, imgsz=imgsz, device=device, stream=True, verbose=False)
            for r in preds:
                probs = getattr(r, "probs", None)
                names = getattr(r, "names", None)
                if probs is None or names is None:
                    continue
                pred_12 = str(names[int(probs.top1)]).lower().strip()
                cls_total += 1
                total += 1
                if pred_12 == true_12:
                    c12 += 1
                    cls_ok12 += 1
                if MAP_12_TO_6.get(pred_12) == MAP_12_TO_6.get(true_12):
                    c6 += 1
                    cls_ok6 += 1
        per_class[true_12] = {"total": cls_total, "correct_12": cls_ok12, "correct_6": cls_ok6}

    return {
        "total_test_images": total,
        "top1_acc_12_pct": round((c12 / total * 100.0) if total else 0.0, 2),
        "top1_acc_6_pct": round((c6 / total * 100.0) if total else 0.0, 2),
        "per_class": per_class,
    }


def main() -> None:
    parser = argparse.ArgumentParser(description="Huấn luyện Stage-2 YOLO26s-cls tối ưu cho RTX 3050 4GB VRAM.")
    parser.add_argument("--data", type=str, default=None, help="Thư mục dataset 12 lớp (mặc định: data/garbage_classification).")
    parser.add_argument("--vram", choices=["4gb", "8gb", "16gb"], default="8gb", help="Cấu hình VRAM (mặc định: 8gb - RTX 4070 Laptop).")
    parser.add_argument("--split-mode", choices=["group", "quick"], default="group", help="group: 70/20/10 chống trùng; quick: 80/20 kiểu train.py gốc.")
    parser.add_argument("--epochs", type=int, default=40, help="Số epoch tối đa (mặc định: 40).")
    parser.add_argument("--patience", type=int, default=12, help="Early stopping patience (mặc định: 12).")
    parser.add_argument("--imgsz", type=int, default=256, help="Kích thước ảnh train/eval (mặc định: 256; train.py gốc dùng 224).")
    parser.add_argument("--max-per-class", type=int, default=1050, help="Số ảnh tối đa mỗi lớp khi chia group (mặc định: 1050).")
    parser.add_argument("--priority-prefix", type=str, default="r2_", help="Tiền tố ảnh mới luôn được ưu tiên giữ 100%%.")
    parser.add_argument("--weights", type=str, default=None, help="Đường dẫn file .pt khởi tạo tùy chỉnh.")
    parser.add_argument("--resume-from-prod", action="store_true", help="Fine-tune tiếp từ src/Ecolink.AiService/models/yolo26s_waste_cls.pt.")
    parser.add_argument("--batch", type=int, default=None, help="Ghi đè batch size thủ công.")
    parser.add_argument("--workers", type=int, default=None, help="Ghi đè DataLoader workers thủ công.")
    parser.add_argument("--seed", type=int, default=42, help="Random seed.")
    parser.add_argument("--prepare-only", action="store_true", help="Chỉ lọc/chia dataset và in thống kê, không chạy train.")
    parser.add_argument("--allow-cpu", action="store_true", help="Cho phép chạy thử bằng CPU nếu chưa cài PyTorch CUDA.")
    args = parser.parse_args()

    work_dir = Path.cwd()
    src_root = find_dataset_root(work_dir, args.data)
    profile = VRAM_PROFILES[args.vram]
    batch = args.batch or profile["batch"]
    workers = args.workers if args.workers is not None else profile["workers"]
    nbs = profile["nbs"]
    cache = profile["cache"]

    print(f"[+] Dataset nguồn : {src_root}")
    print(f"[+] Cấu hình VRAM : {args.vram} (batch={batch}, nbs={nbs}, workers={workers}, imgsz={args.imgsz}, split={args.split_mode})")

    split_root = work_dir / "tmp_datasets" / "garbage12_split"
    if args.split_mode == "group":
        print("[*] Đang khử trùng SHA-256 + dHash và chia tập 70/20/10 (ưu tiên ảnh r2_*)...")
        split_counts = prepare_group_split(src_root, split_root, args.max_per_class, args.priority_prefix, args.seed)
        for sp in ("train", "val", "test"):
            total_sp = sum(split_counts[sp].values())
            print(f"  - {sp.upper():<5}: {total_sp} ảnh | {split_counts[sp]}")
        data_for_train = str(split_root.resolve())
        eval_test_dir = split_root / "test"
    else:
        from ultralytics.data.split import split_classify_dataset

        print("[!] Chế độ QUICK (giống data/garbage_classification/train.py): chia 80/20, không lọc trùng/không cân bằng lớp.")
        data_for_train = str(split_classify_dataset(str(src_root), train_ratio=0.8))
        eval_test_dir = Path(data_for_train) / "val"
        split_counts = {"mode": "quick_80_20", "path": data_for_train}

    if args.prepare_only:
        print("\n[+] Đã hoàn tất chế độ --prepare-only (không gọi train GPU).")
        return

    import torch
    from ultralytics import settings
    from ultralytics.models.yolo import YOLO  # type: ignore[attr-defined]

    settings.update({"wandb": False, "raytune": False})

    cuda_ok = torch.cuda.is_available()
    print(f"[*] PyTorch: {torch.__version__} | CUDA available: {cuda_ok}")
    if not cuda_ok and not args.allow_cpu:
        raise RuntimeError(
            "PyTorch hiện tại chưa bật CUDA (đang là bản CPU). "
            "Cài bản CUDA cho RTX 3050 trước khi train:\n"
            "  pip install torch torchvision --index-url https://download.pytorch.org/whl/cu121\n"
            "Hoặc truyền `--allow-cpu` nếu chỉ muốn kiểm thử."
        )
    device: str | int = 0 if cuda_ok else "cpu"
    if cuda_ok:
        print(f"[+] GPU đang dùng : {torch.cuda.get_device_name(0)}")

    base_weights = resolve_base_weights(work_dir, args.weights, args.resume_from_prod)
    print(f"[+] Trọng số gốc  : {base_weights}")

    runs_dir = work_dir / "runs" / "classify"
    model = YOLO(base_weights)
    results = model.train(
        data=data_for_train,
        epochs=args.epochs,
        patience=args.patience,
        imgsz=args.imgsz,
        batch=batch,
        nbs=nbs,
        amp=cuda_ok,
        cache=cache,
        device=device,
        workers=workers,
        optimizer="AdamW",
        lr0=0.0005,
        lrf=0.01,
        cos_lr=True,
        dropout=0.1,
        erasing=0.1,
        hsv_s=0.3,
        hsv_v=0.3,
        degrees=15.0,
        project=str(runs_dir),
        name="waste_yolo26s_12c",
        exist_ok=True,
        seed=args.seed,
    )

    save_dir = Path(getattr(results, "save_dir", runs_dir / "waste_yolo26s_12c"))
    best_pt = save_dir / "weights" / "best.pt"
    out_dir = work_dir / "outputs"
    out_dir.mkdir(parents=True, exist_ok=True)
    out_pt = out_dir / "yolo26s_waste_cls.pt"
    shutil.copy2(best_pt, out_pt)
    print(f"\n[+] Đã xuất model Stage-2: {out_pt} ({out_pt.stat().st_size / (1024 * 1024):.2f} MB)")

    del model
    gc.collect()
    if cuda_ok:
        torch.cuda.empty_cache()

    eval_metrics = evaluate_test_split(out_pt, eval_test_dir, args.imgsz, batch, device)
    report = {
        "stage": "stage2_cls",
        "timestamp": datetime.now().isoformat(timespec="seconds"),
        "vram_profile": args.vram,
        "split_mode": args.split_mode,
        "base_weights": base_weights,
        "output_model": str(out_pt.resolve()),
        "params": {
            "epochs": args.epochs,
            "imgsz": args.imgsz,
            "batch": batch,
            "nbs": nbs,
            "workers": workers,
        },
        "split_counts": split_counts,
        "eval": eval_metrics,
    }
    report_path = out_dir / "stage2_eval_report.json"
    report_path.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")

    print(f"\n================ KẾT QUẢ NGHIỆM THU STAGE-2 ({eval_metrics['total_test_images']} ẢNH) ================")
    print(f"  * Top-1 Accuracy (12 lớp chi tiết)    : {eval_metrics['top1_acc_12_pct']:.2f}%")
    print(f"  * Top-1 Accuracy (Gộp 6 nhóm EcoLink) : {eval_metrics['top1_acc_6_pct']:.2f}%  (Mục tiêu >= 93.0%)")
    print(f"  * Báo cáo JSON                        : {report_path}")
    print("====================================================================================")


if __name__ == "__main__":
    main()
