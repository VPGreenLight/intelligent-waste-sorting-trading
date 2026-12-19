"""
EcoLink Local Retrain — Bước 3: Huấn luyện Stage-1 Object Detector (YOLO26n, 640x640, NMS-Free)
Tối ưu từ `documents/retrain_ai/train_stage1_yolo26n_detect.py` cho GPU RTX 3050 4GB VRAM.

Cải tiến chính cho RTX 3050 4GB:
1. Tự tìm Teacher nhẹ local (`yolo26n_waste_detect.pt` -> `yolov8n_waste_detect.pt` -> `yolo26n.pt`),
   không tự tải `yolo26l.pt` gây OOM trên 4GB VRAM.
2. Chạy Teacher sinh pseudo-box theo batch nhỏ (`batch=8`, `half=True`),
   sau đó giải phóng sạch VRAM (`del teacher; gc.collect(); torch.cuda.empty_cache()`) trước khi train.
3. Huấn luyện với `batch=8`, `nbs=64` (Gradient Accumulation), `amp=True`, `workers=2`, `cache=False`.
4. Khử trùng SHA-256 + dHash và luôn ưu tiên giữ 100% ảnh mới (`r2_*`) trong hạn mức `max-per-class`.
5. Xuất `outputs/yolo26n_waste_detect.pt` và báo cáo `outputs/stage1_eval_report.json`.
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

import numpy as np
import yaml
from PIL import Image, ImageDraw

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

VRAM_PROFILES = {
    "4gb": {"batch": 8, "teacher_batch": 8, "nbs": 64, "workers": 2, "cache": False},
    "8gb": {"batch": 16, "teacher_batch": 16, "nbs": 64, "workers": 4, "cache": False},
    "16gb": {"batch": 32, "teacher_batch": 32, "nbs": 64, "workers": 4, "cache": True},
}


def compute_dhash(img: Image.Image, hash_size: int = 8) -> str:
    gray = img.convert("L").resize((hash_size + 1, hash_size), Image.Resampling.BILINEAR)
    arr = np.asarray(gray, dtype=np.int16)
    diff = arr[:, 1:] > arr[:, :-1]
    return "".join("1" if b else "0" for b in diff.flatten())


def fg_bbox_from_corners(img: Image.Image) -> tuple[float, float, float, float]:
    """Tách khung bao vật thể theo độ lệch màu so với 4 góc nền khi Teacher bỏ sót vật thể phẳng."""
    arr = np.asarray(img.resize((160, 160), Image.Resampling.BILINEAR), dtype=np.int16)
    corners = np.stack([arr[0, 0], arr[0, -1], arr[-1, 0], arr[-1, -1]], axis=0)
    bg = np.median(corners, axis=0)
    mask = np.max(np.abs(arr - bg), axis=-1) > 22
    ys, xs = np.where(mask)
    if len(xs) < 40:
        return (0.5, 0.5, 0.86, 0.86)
    x1, x2 = xs.min() / 160.0, (xs.max() + 1) / 160.0
    y1, y2 = ys.min() / 160.0, (ys.max() + 1) / 160.0
    bw, bh = max(0.12, min(0.96, x2 - x1)), max(0.12, min(0.96, y2 - y1))
    if bw * bh < 0.03 or bw * bh > 0.95:
        return (0.5, 0.5, 0.86, 0.86)
    cx = min(1.0 - bw * 0.5, max(bw * 0.5, (x1 + x2) * 0.5))
    cy = min(1.0 - bh * 0.5, max(bh * 0.5, (y1 + y2) * 0.5))
    return (round(cx, 5), round(cy, 5), round(bw, 5), round(bh, 5))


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


def find_teacher_weights(work_dir: Path, custom_teacher: str | None) -> Path | None:
    if custom_teacher:
        p = Path(custom_teacher)
        return p if p.is_file() else None
    candidates = [
        work_dir / "src" / "Ecolink.AiService" / "models" / "yolo26n_waste_detect.pt",
        work_dir / "outputs" / "yolo26n_waste_detect.pt",
        work_dir / "src" / "Ecolink.AiService" / "models" / "yolov8n_waste_detect.pt",
        work_dir / "src" / "Ecolink.AiService" / "models" / "yolo26n.pt",
    ]
    return next((p for p in candidates if p.is_file()), None)


def build_split_plan(
    src_root: Path,
    max_per_class: int,
    priority_prefix: str,
    seed: int,
) -> dict[str, list[tuple[Path, int, str]]]:
    rng = random.Random(seed)
    seen_sha: set[str] = set()
    splits_plan: dict[str, list[tuple[Path, int, str]]] = {"train": [], "val": [], "test": []}

    for cls_id, cls_name in enumerate(CLASSES_12):
        groups: dict[str, list[Path]] = defaultdict(list)
        files = [f for f in sorted((src_root / cls_name).iterdir()) if f.is_file() and f.suffix.lower() in IMAGE_EXTS]

        priority_files = [f for f in files if f.name.startswith(priority_prefix)]
        base_files = [f for f in files if not f.name.startswith(priority_prefix)]
        rng.shuffle(priority_files)
        rng.shuffle(base_files)

        valid_count = 0
        for f in priority_files + base_files:
            is_priority = f.name.startswith(priority_prefix)
            if valid_count >= max_per_class and not is_priority:
                break
            try:
                sha = hashlib.sha256(f.read_bytes()).hexdigest()
                if sha in seen_sha:
                    continue
                with Image.open(f) as im:
                    dh = compute_dhash(im.convert("RGB"))
                seen_sha.add(sha)
                groups[dh].append(f)
                valid_count += 1
            except Exception:
                continue

        group_keys = list(groups.keys())
        rng.shuffle(group_keys)
        n_total = sum(len(groups[k]) for k in group_keys)
        n_train_target = int(n_total * 0.70)
        n_val_target = int(n_total * 0.90)
        acc = 0
        for k in group_keys:
            bucket = "train" if acc < n_train_target else ("val" if acc < n_val_target else "test")
            for fp in groups[k]:
                splits_plan[bucket].append((fp, cls_id, cls_name))
            acc += len(groups[k])

    return splits_plan


def add_synthetic_paper_and_ood_negatives(det_root: Path, seed: int) -> None:
    rng = random.Random(seed + 100)
    np_rng = np.random.default_rng(seed + 100)
    paper_id = CLASSES_12.index("paper")
    for sp, n_paper, n_neg in (("train", 120, 150), ("val", 25, 30)):
        for i in range(n_paper):
            W, H = 640, 640
            wood = (rng.randint(175, 215), rng.randint(155, 195), rng.randint(125, 165))
            canvas = Image.new("RGB", (W, H), wood)
            draw = ImageDraw.Draw(canvas)
            for y in range(0, H, rng.randint(6, 14)):
                delta = rng.randint(-8, 8)
                draw.line([(0, y), (W, y)], fill=tuple(max(0, min(255, c + delta)) for c in wood), width=2)
            px1, py1 = rng.randint(55, 140), rng.randint(45, 110)
            px2, py2 = rng.randint(500, 585), rng.randint(520, 595)
            paper_col = (rng.randint(232, 250), rng.randint(232, 250), rng.randint(236, 254))
            draw.rectangle([px1, py1, px2, py2], fill=paper_col)
            line_col = (rng.randint(185, 210), rng.randint(190, 215), rng.randint(205, 228))
            step = rng.randint(14, 22)
            for ly in range(py1 + 28, py2 - 20, step):
                draw.line([(px1 + 24, ly), (px2 - 24, ly)], fill=line_col, width=1)
            if rng.random() < 0.5:
                for lx in range(px1 + 24, px2 - 20, step):
                    draw.line([(lx, py1 + 28), (lx, py2 - 20)], fill=line_col, width=1)
            (det_root / "images" / sp / f"aug_ruled_paper_{i:04d}.jpg").write_bytes(b"")
            canvas.save(det_root / "images" / sp / f"aug_ruled_paper_{i:04d}.jpg", quality=90)
            cx, cy = ((px1 + px2) * 0.5) / W, ((py1 + py2) * 0.5) / H
            bw, bh = (px2 - px1) / W, (py2 - py1) / H
            (det_root / "labels" / sp / f"aug_ruled_paper_{i:04d}.txt").write_text(
                f"{paper_id} {cx:.5f} {cy:.5f} {bw:.5f} {bh:.5f}\n", encoding="utf-8"
            )

        for i in range(n_neg):
            W, H = 640, 640
            base = np_rng.integers(40, 220, size=(1, 1, 3), dtype=np.int16)
            grad = np.linspace(-25, 25, H, dtype=np.int16)[:, None, None]
            noise = np_rng.integers(-12, 13, size=(H, W, 3), dtype=np.int16)
            arr = np.clip(base + grad + noise, 0, 255).astype(np.uint8)
            Image.fromarray(arr).save(det_root / "images" / sp / f"neg_bg_{i:04d}.jpg", quality=88)
            (det_root / "labels" / sp / f"neg_bg_{i:04d}.txt").write_text("", encoding="utf-8")


def main() -> None:
    parser = argparse.ArgumentParser(description="Huấn luyện Stage-1 YOLO26n Detector tối ưu cho RTX 3050 4GB VRAM.")
    parser.add_argument("--data", type=str, default=None, help="Thư mục dataset 12 lớp (mặc định: data/garbage_classification).")
    parser.add_argument("--vram", choices=["4gb", "8gb", "16gb"], default="8gb", help="Cấu hình VRAM (mặc định: 8gb - RTX 4070 Laptop).")
    parser.add_argument("--epochs", type=int, default=35, help="Số epoch tối đa (mặc định: 35).")
    parser.add_argument("--patience", type=int, default=10, help="Early stopping patience (mặc định: 10).")
    parser.add_argument("--imgsz", type=int, default=640, help="Kích thước ảnh train/eval (mặc định: 640).")
    parser.add_argument("--max-per-class", type=int, default=850, help="Số ảnh tối đa mỗi lớp (mặc định: 850).")
    parser.add_argument("--priority-prefix", type=str, default="r2_", help="Tiền tố ảnh mới luôn được ưu tiên giữ 100%%.")
    parser.add_argument("--teacher", type=str, default=None, help="Đường dẫn trọng số Teacher tùy chỉnh.")
    parser.add_argument("--weights", type=str, default=None, help="Trọng số khởi tạo train (mặc định: yolo26n.pt hoặc local).")
    parser.add_argument("--batch", type=int, default=None, help="Ghi đè batch size thủ công.")
    parser.add_argument("--workers", type=int, default=None, help="Ghi đè DataLoader workers thủ công.")
    parser.add_argument("--seed", type=int, default=42, help="Random seed.")
    parser.add_argument("--prepare-only", action="store_true", help="Chỉ lập kế hoạch split & in thống kê, không gọi GPU.")
    parser.add_argument("--allow-cpu", action="store_true", help="Cho phép chạy thử bằng CPU nếu chưa cài PyTorch CUDA.")
    args = parser.parse_args()

    work_dir = Path.cwd()
    src_root = find_dataset_root(work_dir, args.data)
    profile = VRAM_PROFILES[args.vram]
    batch = args.batch or profile["batch"]
    teacher_batch = profile["teacher_batch"]
    workers = args.workers if args.workers is not None else profile["workers"]
    nbs = profile["nbs"]
    cache = profile["cache"]

    print(f"[+] Dataset nguồn : {src_root}")
    print(f"[+] Cấu hình VRAM : {args.vram} (batch={batch}, teacher_batch={teacher_batch}, nbs={nbs}, workers={workers}, imgsz={args.imgsz})")

    splits_plan = build_split_plan(src_root, args.max_per_class, args.priority_prefix, args.seed)
    for sp in ("train", "val", "test"):
        print(f"  - {sp.upper():<5}: {len(splits_plan[sp])} ảnh thực tế")

    if args.prepare_only:
        print("\n[+] Đã hoàn tất chế độ --prepare-only (không gọi Teacher/train GPU).")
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

    teacher_pt = find_teacher_weights(work_dir, args.teacher)
    if teacher_pt is None:
        raise FileNotFoundError(
            "Không tìm thấy trọng số Teacher nhẹ local (yolo26n_waste_detect.pt / yolov8n_waste_detect.pt / yolo26n.pt). "
            "Truyền qua `--teacher <path>` để tránh tự tải model lớn gây OOM trên 4GB VRAM."
        )
    print(f"[+] Teacher model : {teacher_pt}")
    teacher = YOLO(str(teacher_pt))

    det_root = work_dir / "tmp_datasets" / "waste_det_12c"
    if det_root.exists():
        shutil.rmtree(det_root)
    for sp in ("train", "val", "test"):
        (det_root / "images" / sp).mkdir(parents=True, exist_ok=True)
        (det_root / "labels" / sp).mkdir(parents=True, exist_ok=True)

    print(f"[*] Đang chạy Teacher (batch={teacher_batch}, imgsz={args.imgsz}) để sinh bounding box...")
    for sp in ("train", "val", "test"):
        items = splits_plan[sp]
        for start in range(0, len(items), teacher_batch):
            chunk = items[start : start + teacher_batch]
            paths = [str(x[0]) for x in chunk]
            preds = list(teacher.predict(paths, imgsz=args.imgsz, conf=0.12, device=device, half=cuda_ok, verbose=False))
            for idx, (src_p, gt_id, cls_name) in enumerate(chunk):
                stem = f"{cls_name}_{start + idx:05d}"
                dst_img = det_root / "images" / sp / f"{stem}{src_p.suffix.lower()}"
                dst_lbl = det_root / "labels" / sp / f"{stem}.txt"
                shutil.copy2(src_p, dst_img)

                r = preds[idx]
                chosen_boxes: list[tuple[float, float, float, float]] = []
                boxes = getattr(r, "boxes", None)
                if boxes is not None and len(boxes) > 0:
                    xywhn_list = boxes.xywhn.cpu().tolist()
                    conf_list = boxes.conf.cpu().tolist()
                    pcls_list = [int(c) for c in boxes.cls.cpu().tolist()]
                    scored = []
                    for (cx, cy, bw, bh), cf, pc in zip(xywhn_list, conf_list, pcls_list):
                        area = bw * bh
                        if 0.015 <= area <= 0.97:
                            bonus = 1.25 if pc == gt_id else 1.0
                            scored.append((cf * bonus, cf, pc, (cx, cy, bw, bh)))
                    scored.sort(key=lambda x: x[0], reverse=True)
                    if scored:
                        chosen_boxes.append(scored[0][3])
                        for _, cf, pc, cand_b in scored[1:]:
                            if cf >= 0.45 and pc == gt_id:
                                cx1, cy1, w1, h1 = chosen_boxes[0]
                                cx2, cy2, w2, h2 = cand_b
                                if abs(cx1 - cx2) > (w1 + w2) * 0.35 or abs(cy1 - cy2) > (h1 + h2) * 0.35:
                                    chosen_boxes.append(cand_b)
                            if len(chosen_boxes) >= 6:
                                break

                if not chosen_boxes:
                    with Image.open(src_p) as im_fb:
                        chosen_boxes.append(fg_bbox_from_corners(im_fb.convert("RGB")))

                lines = [f"{gt_id} {cx:.5f} {cy:.5f} {bw:.5f} {bh:.5f}" for (cx, cy, bw, bh) in chosen_boxes]
                dst_lbl.write_text("\n".join(lines) + "\n", encoding="utf-8")

    # Giải phóng sạch VRAM sau bước Teacher trước khi train
    del teacher
    gc.collect()
    if cuda_ok:
        torch.cuda.empty_cache()

    print("[*] Bổ sung mẫu Giấy vở kẻ ngang & Ảnh nền âm tính OOD (chỉ cho train/val)...")
    add_synthetic_paper_and_ood_negatives(det_root, args.seed)

    yaml_path = det_root / "data.yaml"
    yaml_data = {
        "path": str(det_root.resolve()),
        "train": "images/train",
        "val": "images/val",
        "test": "images/test",
        "nc": len(CLASSES_12),
        "names": {i: name for i, name in enumerate(CLASSES_12)},
    }
    yaml_path.write_text(yaml.safe_dump(yaml_data, sort_keys=False, allow_unicode=True), encoding="utf-8")

    base_weights = args.weights or (
        str(work_dir / "src" / "Ecolink.AiService" / "models" / "yolo26n.pt")
        if (work_dir / "src" / "Ecolink.AiService" / "models" / "yolo26n.pt").is_file()
        else "yolo26n.pt"
    )
    print(f"[+] Bắt đầu train YOLO26n từ: {base_weights}")

    runs_dir = work_dir / "runs" / "detect"
    det_model = YOLO(base_weights)
    results = det_model.train(
        data=str(yaml_path),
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
        lr0=0.001,
        lrf=0.01,
        cos_lr=True,
        mosaic=1.0,
        close_mosaic=8,
        mixup=0.1,
        hsv_s=0.4,
        hsv_v=0.4,
        degrees=15.0,
        scale=0.5,
        project=str(runs_dir),
        name="waste_yolo26n_12c",
        exist_ok=True,
        seed=args.seed,
    )

    save_dir = Path(getattr(results, "save_dir", runs_dir / "waste_yolo26n_12c"))
    best_pt = save_dir / "weights" / "best.pt"
    out_dir = work_dir / "outputs"
    out_dir.mkdir(parents=True, exist_ok=True)
    out_pt = out_dir / "yolo26n_waste_detect.pt"
    shutil.copy2(best_pt, out_pt)

    del det_model
    gc.collect()
    if cuda_ok:
        torch.cuda.empty_cache()

    best_eval = YOLO(str(out_pt))
    test_metrics = best_eval.val(data=str(yaml_path), split="test", imgsz=args.imgsz, batch=batch, device=device)
    box_metrics = getattr(test_metrics, "box", None)
    map50 = round(float(box_metrics.map50 * 100.0), 2) if box_metrics is not None else 0.0
    map50_95 = round(float(box_metrics.map * 100.0), 2) if box_metrics is not None else 0.0
    precision = round(float(box_metrics.mp * 100.0), 2) if box_metrics is not None else 0.0
    recall = round(float(box_metrics.mr * 100.0), 2) if box_metrics is not None else 0.0

    report = {
        "stage": "stage1_det",
        "timestamp": datetime.now().isoformat(timespec="seconds"),
        "vram_profile": args.vram,
        "output_model": str(out_pt.resolve()),
        "params": {"epochs": args.epochs, "imgsz": args.imgsz, "batch": batch, "nbs": nbs, "workers": workers},
        "eval": {
            "map50_pct": map50,
            "map50_95_pct": map50_95,
            "precision_pct": precision,
            "recall_pct": recall,
        },
    }
    report_path = out_dir / "stage1_eval_report.json"
    report_path.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")

    print("\n================ KẾT QUẢ NGHIỆM THU STAGE-1 (TEST ĐỘC LẬP) ================")
    print(f"  * mAP@0.5      : {map50:.2f}%  (Mục tiêu >= 88.0%)")
    print(f"  * mAP@0.5:0.95 : {map50_95:.2f}%")
    print(f"  * Precision    : {precision:.2f}%  (Mục tiêu >= 85.0%)")
    print(f"  * Recall       : {recall:.2f}%  (Mục tiêu >= 82.0%)")
    print(f"  * Báo cáo JSON : {report_path}")
    print("============================================================================")


if __name__ == "__main__":
    main()
