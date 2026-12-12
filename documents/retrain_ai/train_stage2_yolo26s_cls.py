"""
EcoLink Stage-2 Image Classifier Training Script (Lightning AI / Local GPU)
- Mục đích: Huấn luyện mô hình phân loại chi tiết 12 lớp rác YOLO26s-cls (256x256) từ vùng ảnh đã cắt.
- Đầu vào : data/garbage_classification/<12 lớp rác>
- Đầu ra  : outputs/yolo26s_waste_cls.pt
"""

import hashlib
import os
import random
import shutil
from collections import defaultdict
from pathlib import Path

import torch
from PIL import Image
from ultralytics import settings
from ultralytics.models.yolo import YOLO  # type: ignore[attr-defined]

# Tắt cảnh báo phụ của W&B và RayTune
os.environ["WANDB_DISABLED"] = "true"
settings.update({"wandb": False, "raytune": False})

# 1. Kiểm tra GPU
print(f"[*] PyTorch: {torch.__version__} | CUDA available: {torch.cuda.is_available()}")
if torch.cuda.is_available():
    print(f"[+] Đang sử dụng GPU: {torch.cuda.get_device_name(0)}")
else:
    raise RuntimeError("Chưa bật GPU! Trên Lightning AI Studio, hãy bấm nút CPU góc trên phải -> chuyển sang GPU L4 hoặc T4.")

# 2. Tìm thư mục chứa đủ 12 lớp trên Studio
CLASSES_12 = [
    "battery", "biological", "brown-glass", "cardboard",
    "clothes", "green-glass", "metal", "paper",
    "plastic", "shoes", "trash", "white-glass",
]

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
print(f"[+] Tìm thấy dataset gốc tại: {src_root}")

# 3. Khử trùng tuyệt đối (SHA-256), gom nhóm ảnh gần giống (dHash 8x8) & cân bằng lớp (tránh lệch clothes/shoes)
def compute_dhash(img: Image.Image, hash_size: int = 8) -> int:
    gray = img.convert("L").resize((hash_size + 1, hash_size), Image.Resampling.BILINEAR)
    raw = gray.tobytes()
    bits = 0
    for row in range(hash_size):
        offset = row * (hash_size + 1)
        for col in range(hash_size):
            bits = (bits << 1) | (1 if raw[offset + col] > raw[offset + col + 1] else 0)
    return bits


MAX_PER_CLASS = 1050  # Cắt gọn clothes (5325) & shoes (1977) về chuẩn cân bằng < 1:2.0
rng = random.Random(42)

split_root = WORK_DIR / "tmp_datasets" / "garbage12_split"
if split_root.exists():
    shutil.rmtree(split_root)

seen_sha256 = set()
split_counts = defaultdict(lambda: defaultdict(int))

for cls in CLASSES_12:
    cls_dir = src_root / cls
    dhash_groups = defaultdict(list)

    for img_path in sorted(cls_dir.iterdir()):
        if img_path.suffix.lower() not in {".jpg", ".jpeg", ".png", ".webp"}:
            continue
        raw_bytes = img_path.read_bytes()
        sha = hashlib.sha256(raw_bytes).hexdigest()
        if sha in seen_sha256:
            continue
        try:
            with Image.open(img_path) as im:
                dh = compute_dhash(im)
        except Exception:
            continue
        seen_sha256.add(sha)
        dhash_groups[dh].append(img_path)

    groups = list(dhash_groups.values())
    rng.shuffle(groups)

    # Giữ tối đa MAX_PER_CLASS ảnh mỗi lớp nhưng không xé lẻ các ảnh cùng nhóm dHash
    kept_groups = []
    count_cls = 0
    for g in groups:
        if count_cls >= MAX_PER_CLASS:
            break
        kept_groups.append(g)
        count_cls += len(g)

    # Chia theo nhóm (Group Split): 75% train - 15% val - 10% test mù
    n_groups = len(kept_groups)
    n_train = int(n_groups * 0.75)
    n_val = int(n_groups * 0.15)

    for idx, g in enumerate(kept_groups):
        split_name = "train" if idx < n_train else ("val" if idx < n_train + n_val else "test")
        out_dir = split_root / split_name / cls
        out_dir.mkdir(parents=True, exist_ok=True)
        for p in g:
            shutil.copy2(p, out_dir / p.name)
            split_counts[split_name][cls] += 1

print("\n[+] Thống kê bộ dữ liệu 12 lớp sau khi khử trùng & cân bằng:")
for s in ("train", "val", "test"):
    total_s = sum(split_counts[s].values())
    print(f"  - {s.upper():<5}: {total_s} ảnh | {dict(split_counts[s])}")

# 4. Huấn luyện YOLO26s-cls (256x256) trên GPU
runs_dir = WORK_DIR / "runs" / "classify"
model = YOLO("yolo26s-cls.pt")
results = model.train(
    data=str(split_root.resolve()),
    epochs=40,
    patience=12,
    imgsz=256,
    batch=64,
    device=0,
    workers=4,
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
)

# 5. Xuất file trọng số chuẩn ra outputs/ để tải về
save_dir = Path(getattr(results, "save_dir", runs_dir / "waste_yolo26s_12c"))
best_pt = save_dir / "weights" / "best.pt"
out_dir = WORK_DIR / "outputs"
out_dir.mkdir(parents=True, exist_ok=True)
out_pt = out_dir / "yolo26s_waste_cls.pt"
shutil.copy2(best_pt, out_pt)
print(f"\n[+] Đã xuất file trọng số Stage-2 thành công: {out_pt} ({out_pt.stat().st_size / (1024*1024):.2f} MB)")

# 6. Đánh giá độc lập trên tập TEST mù (10% chưa từng dùng trong train/val)
best_model = YOLO(str(out_pt))
MAP_6 = {
    "plastic": "plastic", "paper": "paper", "cardboard": "cardboard", "metal": "metal",
    "brown-glass": "glass", "green-glass": "glass", "white-glass": "glass",
    "battery": "trash", "biological": "trash", "clothes": "trash", "shoes": "trash", "trash": "trash",
}

c12, c6, total = 0, 0, 0
for true_12 in CLASSES_12:
    test_files = list((split_root / "test" / true_12).glob("*.*"))
    if not test_files:
        continue
    preds = best_model.predict([str(p) for p in test_files], imgsz=256, verbose=False)
    for r in preds:
        probs = getattr(r, "probs", None)
        names = getattr(r, "names", None)
        if probs is None or names is None:
            continue
        pred_12 = names[int(probs.top1)].lower().strip()
        total += 1
        if pred_12 == true_12:
            c12 += 1
        if MAP_6[pred_12] == MAP_6[true_12]:
            c6 += 1

print(f"\n================ KẾT QUẢ TRÊN TẬP TEST ĐỘC LẬP ({total} ẢNH) ================")
print(f"  * Top-1 Accuracy (12 lớp chi tiết)      : {c12 / total * 100:.2f}%")
print(f"  * Top-1 Accuracy (Gộp 6 nhóm EcoLink)   : {c6 / total * 100:.2f}%")
print("==========================================================================")
