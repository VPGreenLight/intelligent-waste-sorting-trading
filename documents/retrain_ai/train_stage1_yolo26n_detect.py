"""
EcoLink Stage-1 Object Detector Training Script (Lightning AI / Local GPU)
- Mục đích: Huấn luyện mô hình phát hiện vật thể & vẽ Bounding Box YOLO26n (640x640, NMS-Free) cho 12 lớp rác.
- Đầu vào : data/garbage_classification/<12 lớp rác>
- Đầu ra  : outputs/yolo26n_waste_detect.pt
"""

import hashlib
import os
import random
import shutil
from collections import defaultdict
from pathlib import Path

import numpy as np
import torch
import yaml
from PIL import Image, ImageDraw
from ultralytics import settings
from ultralytics.models.yolo import YOLO  # type: ignore[attr-defined]

# Tắt cảnh báo phụ của W&B và RayTune
os.environ["WANDB_DISABLED"] = "true"
settings.update({"wandb": False, "raytune": False})

SEED = 42
random.seed(SEED)
np.random.seed(SEED)

# 1. Kiểm tra GPU
print(f"[*] PyTorch: {torch.__version__} | CUDA available: {torch.cuda.is_available()}")
if not torch.cuda.is_available():
    raise RuntimeError("Chưa bật GPU! Trên Lightning AI Studio, hãy bấm nút CPU góc trên phải -> chuyển sang GPU L4 hoặc T4.")
print(f"[+] Đang sử dụng GPU: {torch.cuda.get_device_name(0)}")

CLASSES_12 = [
    "battery", "biological", "brown-glass", "cardboard",
    "clothes", "green-glass", "metal", "paper",
    "plastic", "shoes", "trash", "white-glass",
]

# 2. Tìm thư mục dataset 12 lớp và trọng số Teacher (nếu có) trên Studio
WORK_DIR = Path.cwd()
src_candidates = [
    WORK_DIR / "data" / "garbage_classification",
    WORK_DIR.parent / "data" / "garbage_classification",
]
src_root = next(
    (p for p in src_candidates if p.is_dir() and all((p / c).is_dir() for c in ("plastic", "white-glass", "battery", "clothes"))),
    None,
)
if src_root is None:
    raise FileNotFoundError(
        "Không tìm thấy thư mục 'data/garbage_classification' chứa đủ 12 lớp! "
        "Hãy kiểm tra lại vị trí giải nén hoặc chạy script từ thư mục gốc Studio."
    )
print(f"[+] Dataset gốc 12 lớp : {src_root}")

teacher_candidates = [
    WORK_DIR / "outputs" / "yolo26n_waste_detect.pt",
    WORK_DIR / "models" / "yolo26n_waste_detect.pt",
    WORK_DIR / "models" / "yolov8n_waste_detect.pt",
    WORK_DIR / "src" / "Ecolink.AiService" / "models" / "yolo26n_waste_detect.pt",
    WORK_DIR / "src" / "Ecolink.AiService" / "models" / "yolov8n_waste_detect.pt",
]
teacher_pt = next((p for p in teacher_candidates if p.is_file()), None)

if teacher_pt is not None:
    print(f"[+] Teacher Detector   : {teacher_pt}")
    teacher = YOLO(str(teacher_pt))
else:
    print("[!] Không thấy trọng số Teacher sẵn có, dùng fallback yolo26l.pt...")
    teacher = YOLO("yolo26l.pt")

# 3. Khử trùng lặp SHA-256 + dHash (chống rò rỉ dữ liệu) & Chia chuẩn 70% Train / 20% Val / 10% Test
def compute_dhash(img: Image.Image, hash_size: int = 8) -> str:
    gray = img.convert("L").resize((hash_size + 1, hash_size), Image.Resampling.BILINEAR)
    arr = np.asarray(gray, dtype=np.int16)
    diff = arr[:, 1:] > arr[:, :-1]
    return "".join("1" if b else "0" for b in diff.flatten())


def fg_bbox_from_corners(img: Image.Image):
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


MAX_PER_CLASS = 850  # Giữ cân bằng lớp < 1 : 2.5 theo quy chuẩn Đồ án
seen_sha = set()
splits_plan = {"train": [], "val": [], "test": []}

print("[*] Đang quét ảnh, lọc trùng SHA-256/dHash và chia tập 70/20/10...")
for cls_id, cls_name in enumerate(CLASSES_12):
    groups = defaultdict(list)
    files = sorted((src_root / cls_name).glob("*.*"))
    random.shuffle(files)
    valid_count = 0
    for f in files:
        if valid_count >= MAX_PER_CLASS:
            break
        try:
            raw = f.read_bytes()
            sha = hashlib.sha256(raw).hexdigest()
            if sha in seen_sha:
                continue
            with Image.open(f) as im:
                im_rgb = im.convert("RGB")
                dh = compute_dhash(im_rgb)
            seen_sha.add(sha)
            groups[dh].append(f)
            valid_count += 1
        except Exception:
            continue

    group_keys = list(groups.keys())
    random.shuffle(group_keys)
    n_total = sum(len(groups[k]) for k in group_keys)
    n_train_target = int(n_total * 0.70)
    n_val_target = int(n_total * 0.90)
    acc = 0
    for k in group_keys:
        bucket = "train" if acc < n_train_target else ("val" if acc < n_val_target else "test")
        for fp in groups[k]:
            splits_plan[bucket].append((fp, cls_id, cls_name))
        acc += len(groups[k])

for sp in ("train", "val", "test"):
    print(f"  - {sp.upper():5s}: {len(splits_plan[sp])} ảnh thực tế")

# 4. Sinh nhãn Bounding Box bằng Teacher GPU (640px) + Hiệu chỉnh theo Nhãn Gốc 100%
det_root = WORK_DIR / "tmp_datasets" / "waste_det_12c"
if det_root.exists():
    shutil.rmtree(det_root)
for sp in ("train", "val", "test"):
    (det_root / "images" / sp).mkdir(parents=True, exist_ok=True)
    (det_root / "labels" / sp).mkdir(parents=True, exist_ok=True)

print("[*] Đang chạy Teacher GPU (imgsz=640) để trích xuất Bounding Box chuẩn...")
BATCH_INF = 32
for sp in ("train", "val", "test"):
    items = splits_plan[sp]
    for start in range(0, len(items), BATCH_INF):
        chunk = items[start : start + BATCH_INF]
        paths = [str(x[0]) for x in chunk]
        preds = list(teacher.predict(paths, imgsz=640, conf=0.12, device=0, verbose=False))
        for idx, (src_p, gt_id, cls_name) in enumerate(chunk):
            stem = f"{cls_name}_{start + idx:05d}"
            dst_img = det_root / "images" / sp / f"{stem}{src_p.suffix.lower()}"
            dst_lbl = det_root / "labels" / sp / f"{stem}.txt"
            shutil.copy2(src_p, dst_img)

            r = preds[idx]
            chosen_boxes = []
            boxes = getattr(r, "boxes", None)
            if boxes is not None and len(boxes) > 0:
                xywhn_list = boxes.xywhn.cpu().tolist()
                conf_list = boxes.conf.cpu().tolist()
                pcls_list = [int(c) for c in boxes.cls.cpu().tolist()]
                scored = []
                for (cx, cy, bw, bh), cf, pc in zip(xywhn_list, conf_list, pcls_list):
                    area = bw * bh
                    if 0.015 <= area <= 0.97:
                        bonus = 1.25 if (teacher_pt is not None and pc == gt_id) else 1.0
                        scored.append((cf * bonus, cf, pc, (cx, cy, bw, bh)))
                scored.sort(key=lambda x: x[0], reverse=True)
                if scored:
                    chosen_boxes.append(scored[0][3])
                    # Giữ thêm các vật thể cùng lớp không chồng lấn trong ảnh đa vật thể
                    for _, cf, pc, cand_b in scored[1:]:
                        if cf >= 0.45 and (teacher_pt is None or pc == gt_id):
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

# 5. Bổ sung mẫu Giấy vở kẻ ngang phẳng (class 7 = paper) & Phông nền âm tính OOD (chỉ cho train/val, giữ nguyên test mù 100% ảnh thật)
print("[*] Bổ sung mẫu tăng cường Giấy vở kẻ ngang & Ảnh nền âm tính (chống bắt nhầm OOD)...")
PAPER_ID = CLASSES_12.index("paper")
for sp, n_paper, n_neg in [("train", 120, 150), ("val", 25, 30)]:
    for i in range(n_paper):
        W, H = 640, 640
        wood = (random.randint(175, 215), random.randint(155, 195), random.randint(125, 165))
        canvas = Image.new("RGB", (W, H), wood)
        draw = ImageDraw.Draw(canvas)
        for y in range(0, H, random.randint(6, 14)):
            delta = random.randint(-8, 8)
            draw.line([(0, y), (W, y)], fill=tuple(max(0, min(255, c + delta)) for c in wood), width=2)
        px1, py1 = random.randint(55, 140), random.randint(45, 110)
        px2, py2 = random.randint(500, 585), random.randint(520, 595)
        paper_col = (random.randint(232, 250), random.randint(232, 250), random.randint(236, 254))
        draw.rectangle([px1, py1, px2, py2], fill=paper_col)
        line_col = (random.randint(185, 210), random.randint(190, 215), random.randint(205, 228))
        step = random.randint(14, 22)
        for ly in range(py1 + 28, py2 - 20, step):
            draw.line([(px1 + 24, ly), (px2 - 24, ly)], fill=line_col, width=1)
        if random.random() < 0.5:
            for lx in range(px1 + 24, px2 - 20, step):
                draw.line([(lx, py1 + 28), (lx, py2 - 20)], fill=line_col, width=1)
        img_p = det_root / "images" / sp / f"aug_ruled_paper_{i:04d}.jpg"
        lbl_p = det_root / "labels" / sp / f"aug_ruled_paper_{i:04d}.txt"
        canvas.save(img_p, quality=90)
        cx, cy = ((px1 + px2) * 0.5) / W, ((py1 + py2) * 0.5) / H
        bw, bh = (px2 - px1) / W, (py2 - py1) / H
        lbl_p.write_text(f"{PAPER_ID} {cx:.5f} {cy:.5f} {bw:.5f} {bh:.5f}\n", encoding="utf-8")

    for i in range(n_neg):
        W, H = 640, 640
        base = np.random.randint(40, 220, size=(1, 1, 3), dtype=np.int16)
        grad = np.linspace(-25, 25, H, dtype=np.int16)[:, None, None]
        noise = np.random.randint(-12, 13, size=(H, W, 3), dtype=np.int16)
        arr = np.clip(base + grad + noise, 0, 255).astype(np.uint8)
        canvas = Image.fromarray(arr)
        img_p = det_root / "images" / sp / f"neg_bg_{i:04d}.jpg"
        lbl_p = det_root / "labels" / sp / f"neg_bg_{i:04d}.txt"
        canvas.save(img_p, quality=88)
        lbl_p.write_text("", encoding="utf-8")  # Nhãn rỗng dạy detector không bắt nhầm phông nền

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
print(f"[+] Đã tạo cấu hình chuẩn YOLO Detection tại: {yaml_path}")

# 6. Fine-tune YOLO26n End-to-End NMS-Free (640x640)
runs_dir = WORK_DIR / "runs" / "detect"
det_model = YOLO("yolo26n.pt")
results = det_model.train(
    data=str(yaml_path),
    epochs=35,
    patience=10,
    imgsz=640,
    batch=32,
    device=0,
    workers=4,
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
)

save_dir = Path(getattr(results, "save_dir", runs_dir / "waste_yolo26n_12c"))
best_pt = save_dir / "weights" / "best.pt"
out_dir = WORK_DIR / "outputs"
out_dir.mkdir(parents=True, exist_ok=True)
out_pt = out_dir / "yolo26n_waste_detect.pt"
shutil.copy2(best_pt, out_pt)
print(f"\n[+] Đã xuất trọng số Stage-1 chuẩn tại: {out_pt} ({out_pt.stat().st_size / (1024*1024):.2f} MB)")

# 7. Đánh giá độc lập trên tập TEST mù 10%
best_eval = YOLO(str(out_pt))
test_metrics = best_eval.val(data=str(yaml_path), split="test", imgsz=640, batch=32, device=0)
box_metrics = getattr(test_metrics, "box", None)
print("\n================ KẾT QUẢ NGHIỆM THU STAGE-1 TRÊN TẬP TEST ĐỘC LẬP ================")
if box_metrics is not None:
    print(f" * mAP@0.5      : {box_metrics.map50 * 100:.2f}%  (Mục tiêu >= 88.0%)")
    print(f" * mAP@0.5:0.95 : {box_metrics.map * 100:.2f}%")
    print(f" * Precision    : {box_metrics.mp * 100:.2f}%  (Mục tiêu >= 85.0%)")
    print(f" * Recall       : {box_metrics.mr * 100:.2f}%  (Mục tiêu >= 82.0%)")
else:
    print(" [!] Không đọc được box metrics từ kết quả val().")
print("==================================================================================")
