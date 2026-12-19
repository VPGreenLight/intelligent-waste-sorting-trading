"""
EcoLink Local Retrain Orchestrator (RTX 3050 4GB VRAM)
Điều phối trọn vẹn 4 bước:
  1. (Tùy chọn) `01_ingest_and_filter.py` nếu có `--src <zip_hoặc_thư_mục>`
  2. `02_train_stage2_cls.py` (khi `--stage cls` hoặc `all`)
  3. `03_train_stage1_det.py` (khi `--stage det` hoặc `all`)
  4. (Tùy chọn) `--deploy`: Sao lưu model cũ vào `src/Ecolink.AiService/models/archive/<timestamp>/`
     và chép model mới vào `src/Ecolink.AiService/models/` khi đạt ngưỡng chất lượng.

Ví dụ:
  # Chạy trọn gói từ file ZIP tải về (chỉ retrain Stage-2 Classifier cho RTX 3050 4GB)
  python scripts/retrain_local/run_retrain.py --src data/r2_export.zip --stage cls --vram 4gb --deploy

  # Chỉ kiểm tra & chia dữ liệu (không cần GPU)
  python scripts/retrain_local/run_retrain.py --stage all --prepare-only
"""

from __future__ import annotations

import argparse
import json
import shutil
import subprocess
import sys
from datetime import datetime
from pathlib import Path

STAGE2_MIN_6C_ACC = 93.0
STAGE1_MIN_MAP50 = 88.0


def run_step(cmd: list[str], title: str) -> None:
    print(f"\n==================== {title} ====================")
    print("CMD:", " ".join(cmd))
    subprocess.run(cmd, check=True)


def deploy_if_passed(work_dir: Path, stage: str, force: bool) -> None:
    models_dir = work_dir / "src" / "Ecolink.AiService" / "models"
    archive_dir = models_dir / "archive" / datetime.now().strftime("%Y%m%d_%H%M%S")
    outputs_dir = work_dir / "outputs"

    targets: list[tuple[str, str, str, float]] = []
    if stage in ("cls", "all"):
        targets.append(("yolo26s_waste_cls.pt", "stage2_eval_report.json", "top1_acc_6_pct", STAGE2_MIN_6C_ACC))
    if stage in ("det", "all"):
        targets.append(("yolo26n_waste_detect.pt", "stage1_eval_report.json", "map50_pct", STAGE1_MIN_MAP50))

    for model_name, report_name, metric_key, threshold in targets:
        new_pt = outputs_dir / model_name
        report_p = outputs_dir / report_name
        if not new_pt.is_file() or not report_p.is_file():
            print(f"[!] Bỏ qua deploy {model_name}: chưa thấy file model hoặc báo cáo.")
            continue

        report = json.loads(report_p.read_text(encoding="utf-8"))
        score = float(report.get("eval", {}).get(metric_key, 0.0))
        passed = score >= threshold
        if not passed and not force:
            print(f"[!] KHÔNG deploy {model_name}: {metric_key}={score:.2f}% < ngưỡng {threshold:.1f}% (dùng --force-deploy để ghi đè).")
            continue

        cur_pt = models_dir / model_name
        if cur_pt.is_file():
            archive_dir.mkdir(parents=True, exist_ok=True)
            shutil.copy2(cur_pt, archive_dir / model_name)
            print(f"[+] Đã sao lưu model cũ -> {archive_dir / model_name}")

        shutil.copy2(new_pt, cur_pt)
        print(f"[+] ĐÃ DEPLOY {model_name} ({metric_key}={score:.2f}%) -> {cur_pt}")


def main() -> None:
    parser = argparse.ArgumentParser(description="Điều phối retrain EcoLink AI cục bộ (RTX 3050 4GB VRAM).")
    parser.add_argument("--src", type=str, default=None, help="Nguồn ảnh mới (.zip hoặc thư mục) để chạy bước lọc trước.")
    parser.add_argument("--stage", choices=["cls", "det", "all"], default="cls", help="Giai đoạn cần retrain (mặc định: cls).")
    parser.add_argument("--vram", choices=["4gb", "8gb", "16gb"], default="8gb", help="Cấu hình VRAM (mặc định: 8gb - RTX 4070 Laptop).")
    parser.add_argument("--split-mode", choices=["group", "quick"], default="group", help="Chế độ chia dữ liệu cho Stage-2.")
    parser.add_argument("--imgsz-cls", type=int, default=256, help="Kích thước ảnh Stage-2 (mặc định: 256).")
    parser.add_argument("--epochs-cls", type=int, default=40, help="Epochs Stage-2 (mặc định: 40).")
    parser.add_argument("--epochs-det", type=int, default=35, help="Epochs Stage-1 (mặc định: 35).")
    parser.add_argument("--resume-from-prod", action="store_true", help="Stage-2 fine-tune tiếp từ model production hiện tại.")
    parser.add_argument("--prepare-only", action="store_true", help="Chỉ kiểm tra lọc/chia dữ liệu, không chạy GPU train.")
    parser.add_argument("--dry-run", action="store_true", help="Áp dụng dry-run cho bước ingest.")
    parser.add_argument("--deploy", action="store_true", help="Tự backup & deploy model đạt ngưỡng vào Ecolink.AiService/models/.")
    parser.add_argument("--force-deploy", action="store_true", help="Deploy kể cả khi chưa đạt ngưỡng mục tiêu.")
    args = parser.parse_args()

    work_dir = Path.cwd()
    script_dir = Path(__file__).resolve().parent
    py = sys.executable

    if args.src:
        ingest_cmd = [py, str(script_dir / "01_ingest_and_filter.py"), "--src", args.src]
        if args.dry_run or args.prepare_only:
            ingest_cmd.append("--dry-run")
        run_step(ingest_cmd, "BƯỚC 1: TÁCH & LỌC DỮ LIỆU")

    if args.stage in ("cls", "all"):
        cls_cmd = [
            py,
            str(script_dir / "02_train_stage2_cls.py"),
            "--vram",
            args.vram,
            "--split-mode",
            args.split_mode,
            "--imgsz",
            str(args.imgsz_cls),
            "--epochs",
            str(args.epochs_cls),
        ]
        if args.resume_from_prod:
            cls_cmd.append("--resume-from-prod")
        if args.prepare_only:
            cls_cmd.append("--prepare-only")
        run_step(cls_cmd, "BƯỚC 2: TRAIN STAGE-2 CLASSIFIER (YOLO26s-cls)")

    if args.stage in ("det", "all"):
        det_cmd = [
            py,
            str(script_dir / "03_train_stage1_det.py"),
            "--vram",
            args.vram,
            "--epochs",
            str(args.epochs_det),
        ]
        if args.prepare_only:
            det_cmd.append("--prepare-only")
        run_step(det_cmd, "BƯỚC 3: TRAIN STAGE-1 DETECTOR (YOLO26n)")

    if args.deploy and not args.prepare_only and not args.dry_run:
        deploy_if_passed(work_dir, args.stage, args.force_deploy)

    print("\n[+] Hoàn tất quy trình điều phối retrain EcoLink.")


if __name__ == "__main__":
    main()
