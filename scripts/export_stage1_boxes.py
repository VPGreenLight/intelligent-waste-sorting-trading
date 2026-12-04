import argparse
import csv
import json
import os
import re
import sys
import tempfile
import time
from pathlib import Path
from typing import Any, Dict, List, Optional, Tuple


def _configure_utf8_stdio() -> None:
    for stream in (sys.stdout, sys.stderr):
        if stream and hasattr(stream, "reconfigure"):
            try:
                stream.reconfigure(encoding="utf-8")
            except Exception:
                pass


def _ensure_writable_yolo_config_dir() -> None:
    configured = os.environ.get("YOLO_CONFIG_DIR")
    if configured:
        Path(configured).mkdir(parents=True, exist_ok=True)
        return

    appdata = os.environ.get("APPDATA")
    if appdata:
        default_settings = Path(appdata) / "Ultralytics" / "settings.json"
        try:
            if default_settings.exists():
                with open(default_settings, "r", encoding="utf-8"):
                    pass
                return
        except OSError:
            pass

    fallback = Path(tempfile.gettempdir()) / "ecolink_ultralytics"
    fallback.mkdir(parents=True, exist_ok=True)
    os.environ["YOLO_CONFIG_DIR"] = str(fallback)


_configure_utf8_stdio()
_ensure_writable_yolo_config_dir()

ROOT_DIR = Path(__file__).resolve().parent.parent
if str(ROOT_DIR) not in sys.path:
    sys.path.insert(0, str(ROOT_DIR))

from PIL import Image, ImageDraw, ImageFont, ImageOps  # noqa: E402
import torch  # noqa: E402
from ultralytics import YOLO  # noqa: E402

from model_manager import (  # noqa: E402
    COCO_CONTAINER_HINTS,
    DETECT_CLASS_MAPPING,
    ModelManager,
    _box_area,
    _box_iou_and_iomin,
    compute_center_weighted_score,
)


IMAGE_EXTENSIONS = {".jpg", ".jpeg", ".png", ".webp", ".bmp"}

SOLID_PALETTE = [
    (16, 185, 129),   # Emerald
    (37, 99, 235),    # Blue
    (245, 158, 11),   # Amber
    (139, 92, 246),   # Violet
    (239, 68, 68),    # Red
    (236, 72, 153),   # Pink
]
COCO_CYAN = (6, 182, 212)


def resolve_stage1_model_path(cli_model: Optional[str]) -> Path:
    default_candidates = [
        ROOT_DIR / "src" / "Ecolink.AiService" / "models" / "yolo26s_waste_detect.pt",
        ROOT_DIR / "src" / "Ecolink.AiService" / "models" / "yolo26n_waste_detect.pt",
        ROOT_DIR / "runs" / "detect" / "waste_yolo26_detect" / "weights" / "best.pt",
        ROOT_DIR / "src" / "Ecolink.AiService" / "models" / "yolov8n_waste_detect.pt",
    ]

    if cli_model:
        p = Path(cli_model)
        for cand in (p, ROOT_DIR / p):
            if cand.exists() and cand.is_file():
                return cand.resolve()

        if p.name.lower() == "yolo26s_waste_detect.pt":
            fallback = ROOT_DIR / "src" / "Ecolink.AiService" / "models" / "yolo26n_waste_detect.pt"
            if fallback.exists() and fallback.is_file():
                print(
                    "[!] Không tìm thấy 'yolo26s_waste_detect.pt'; "
                    "tự động dùng checkpoint Stage-1 thực tế 'src/Ecolink.AiService/models/yolo26n_waste_detect.pt'"
                )
                return fallback.resolve()
        else:
            raise FileNotFoundError(f"Không tìm thấy checkpoint Stage-1: {cli_model}")

    for cand in default_candidates:
        if cand.exists() and cand.is_file():
            return cand.resolve()

    searched = "\n  - ".join(str(c) for c in default_candidates)
    raise FileNotFoundError(f"Không tìm thấy mô hình Stage-1 Detect. Đã kiểm tra:\n  - {searched}")


def resolve_coco_model_path() -> Optional[Path]:
    candidates = [
        ROOT_DIR / "src" / "Ecolink.AiService" / "models" / "yolo26n.pt",
        ROOT_DIR / "yolo26n.pt",
    ]
    for cand in candidates:
        if cand.exists() and cand.is_file():
            return cand.resolve()
    return None


def resolve_source_path(cli_source: Optional[str]) -> Path:
    if cli_source:
        p = Path(cli_source)
        if p.exists():
            return p.resolve()
        rel = ROOT_DIR / cli_source
        if rel.exists():
            return rel.resolve()
        raise FileNotFoundError(f"Không tìm thấy nguồn ảnh: {cli_source}")

    default_data_test = ROOT_DIR / "data test"
    if default_data_test.exists():
        return default_data_test.resolve()
    default_val = ROOT_DIR / "data" / "trashnet_split" / "val"
    if default_val.exists():
        return default_val.resolve()
    raise FileNotFoundError("Không tìm thấy thư mục ảnh mặc định ('data test' hoặc 'data/trashnet_split/val').")


def collect_images(
    source_path: Path,
    per_class: int = 0,
    recursive: bool = False,
    limit: int = 0,
) -> List[Path]:
    if source_path.is_file():
        if source_path.suffix.lower() not in IMAGE_EXTENSIONS:
            raise ValueError(f"Tệp '{source_path}' không phải định dạng ảnh hỗ trợ ({sorted(IMAGE_EXTENSIONS)}).")
        return [source_path]

    collected: List[Path] = []
    if per_class > 0:
        subdirs = sorted(d for d in source_path.iterdir() if d.is_dir())
        if subdirs:
            for sub in subdirs:
                sub_imgs = sorted(
                    p for p in sub.iterdir() if p.is_file() and p.suffix.lower() in IMAGE_EXTENSIONS
                )
                collected.extend(sub_imgs[:per_class])
        else:
            collected = sorted(
                p for p in source_path.iterdir() if p.is_file() and p.suffix.lower() in IMAGE_EXTENSIONS
            )[:per_class]
    elif recursive:
        collected = sorted(
            p for p in source_path.rglob("*") if p.is_file() and p.suffix.lower() in IMAGE_EXTENSIONS
        )
    else:
        top_imgs = sorted(
            p for p in source_path.iterdir() if p.is_file() and p.suffix.lower() in IMAGE_EXTENSIONS
        )
        if top_imgs:
            collected = top_imgs
        else:
            collected = sorted(
                p for p in source_path.rglob("*") if p.is_file() and p.suffix.lower() in IMAGE_EXTENSIONS
            )

    if limit > 0:
        collected = collected[:limit]
    return collected


def _load_font(candidates: List[str], size: int) -> ImageFont.ImageFont:
    fonts_dir = Path(os.environ.get("WINDIR", r"C:\Windows")) / "Fonts"
    for name in candidates:
        font_path = fonts_dir / name
        if font_path.exists():
            try:
                return ImageFont.truetype(str(font_path), size=size)
            except Exception:
                pass
    try:
        return ImageFont.load_default(size=size)
    except TypeError:
        return ImageFont.load_default()


def _get_fonts() -> Dict[str, ImageFont.ImageFont]:
    return {
        "title": _load_font(["segoeuib.ttf", "arialbd.ttf"], 21),
        "sub_bold": _load_font(["segoeuib.ttf", "arialbd.ttf"], 15),
        "tag": _load_font(["segoeuib.ttf", "arialbd.ttf"], 14),
        "body": _load_font(["segoeui.ttf", "arial.ttf"], 14),
        "mono": _load_font(["consola.ttf", "segoeui.ttf", "arial.ttf"], 14),
        "mono_bold": _load_font(["consolab.ttf", "consola.ttf", "segoeuib.ttf"], 14),
    }


def _draw_dashed_line(
    draw: ImageDraw.ImageDraw,
    p1: Tuple[float, float],
    p2: Tuple[float, float],
    fill: Tuple[int, int, int],
    width: int = 3,
    dash: int = 12,
    gap: int = 7,
) -> None:
    x1, y1 = p1
    x2, y2 = p2
    dx = x2 - x1
    dy = y2 - y1
    length = (dx * dx + dy * dy) ** 0.5
    if length <= 0:
        return
    ux, uy = dx / length, dy / length
    pos = 0.0
    while pos < length:
        end = min(length, pos + dash)
        draw.line(
            [(x1 + ux * pos, y1 + uy * pos), (x1 + ux * end, y1 + uy * end)],
            fill=fill,
            width=width,
        )
        pos += dash + gap


def _draw_dashed_rect(
    draw: ImageDraw.ImageDraw,
    rect: Tuple[float, float, float, float],
    fill: Tuple[int, int, int],
    width: int = 3,
    dash: int = 12,
    gap: int = 7,
) -> None:
    x1, y1, x2, y2 = rect
    _draw_dashed_line(draw, (x1, y1), (x2, y1), fill, width, dash, gap)
    _draw_dashed_line(draw, (x2, y1), (x2, y2), fill, width, dash, gap)
    _draw_dashed_line(draw, (x2, y2), (x1, y2), fill, width, dash, gap)
    _draw_dashed_line(draw, (x1, y2), (x1, y1), fill, width, dash, gap)


def _draw_corner_brackets(
    draw: ImageDraw.ImageDraw,
    rect: Tuple[float, float, float, float],
    fill: Tuple[int, int, int],
    thickness: int = 5,
) -> None:
    x1, y1, x2, y2 = rect
    arm = max(10.0, min(28.0, (x2 - x1) * 0.22, (y2 - y1) * 0.22))
    # Top-left
    draw.line([(x1, y1 + arm), (x1, y1), (x1 + arm, y1)], fill=fill, width=thickness)
    # Top-right
    draw.line([(x2 - arm, y1), (x2, y1), (x2, y1 + arm)], fill=fill, width=thickness)
    # Bottom-left
    draw.line([(x1, y2 - arm), (x1, y2), (x1 + arm, y2)], fill=fill, width=thickness)
    # Bottom-right
    draw.line([(x2 - arm, y2), (x2, y2), (x2, y2 - arm)], fill=fill, width=thickness)


def _sanitize_crop_token(token: str) -> str:
    return re.sub(r"[^a-zA-Z0-9_-]+", "_", token.strip()).strip("_") or "obj"


def _extract_raw_waste_boxes(
    detector: YOLO,
    pil_image: Image.Image,
    imgsz: int,
    conf: float,
) -> Tuple[List[Dict[str, Any]], Any, float]:
    img_w, img_h = pil_image.size
    img_area = float(max(1, img_w * img_h))

    t0 = time.perf_counter()
    res = detector(pil_image, imgsz=imgsz, conf=conf, verbose=False)[0]
    latency_ms = round((time.perf_counter() - t0) * 1000.0, 2)

    items: List[Dict[str, Any]] = []
    for b in res.boxes:
        raw_cls = str(detector.names[int(b.cls[0])]).strip()
        score = float(b.conf[0])
        xyxy = [round(float(v), 1) for v in b.xyxy[0].tolist()]
        canon_cls, _ = DETECT_CLASS_MAPPING.get(raw_cls, (raw_cls.lower(), raw_cls))
        area_ratio = round(_box_area(xyxy) / img_area, 4)
        items.append({
            "source": "waste_detect",
            "raw_class": raw_cls,
            "canonical_class": canon_cls,
            "confidence": round(score, 4),
            "bbox": xyxy,
            "area_ratio": area_ratio,
        })

    items.sort(key=lambda x: x["confidence"], reverse=True)
    boxes: List[Dict[str, Any]] = []
    for idx, item in enumerate(items, start=1):
        boxes.append({"id": idx, **item})
    return boxes, res, latency_ms


def _extract_stage1_pipeline_boxes(
    detector: YOLO,
    coco_detector: Optional[YOLO],
    manager: ModelManager,
    pil_image: Image.Image,
    imgsz: int,
    conf: float,
) -> Tuple[List[Dict[str, Any]], Any, float]:
    """Tái hiện Stage-1 của EcoLink (Waste Detect + COCO Container Hints + Dedupe + Center-Weighted) không gọi Stage-2."""
    img_w, img_h = pil_image.size
    img_area = float(max(1, img_w * img_h))

    max_det_side = 960
    if max(img_w, img_h) > max_det_side:
        det_scale = max_det_side / float(max(img_w, img_h))
        det_w = max(1, int(round(img_w * det_scale)))
        det_h = max(1, int(round(img_h * det_scale)))
        det_input = pil_image.resize((det_w, det_h), Image.BILINEAR)
        inv_scale = 1.0 / det_scale
    else:
        det_input = pil_image
        inv_scale = 1.0

    t0 = time.perf_counter()
    det_res = detector(det_input, imgsz=imgsz, conf=conf, verbose=False)[0]

    person_boxes: List[List[float]] = []
    coco_containers: List[Dict[str, Any]] = []
    need_coco = (
        len(det_res.boxes) == 0
        or any(
            float(b.conf[0]) < 0.75
            or (_box_area([float(v) * inv_scale for v in b.xyxy[0].tolist()]) / img_area) > 0.25
            for b in det_res.boxes
        )
    )
    if coco_detector is not None and need_coco:
        coco_res = coco_detector(det_input, imgsz=320, conf=0.25, verbose=False)[0]
        for cb in coco_res.boxes:
            cname = coco_detector.names[int(cb.cls[0])]
            cconf = float(cb.conf[0])
            cxyxy = [round(float(v) * inv_scale, 1) for v in cb.xyxy[0].tolist()]
            carea_ratio = _box_area(cxyxy) / img_area
            if cname == "person" and cconf >= 0.40 and carea_ratio >= 0.08:
                person_boxes.append(cxyxy)
            elif (
                cname in COCO_CONTAINER_HINTS
                and cconf >= (0.45 if cname == "book" else 0.30)
                and 0.008 <= carea_ratio <= 0.85
            ):
                coco_containers.append({
                    "coco_class": cname,
                    "confidence": cconf,
                    "bbox": cxyxy,
                    "matched": False,
                })

    raw_candidates: List[Dict[str, Any]] = []
    for box in det_res.boxes:
        raw_cls = detector.names[int(box.cls[0])]
        bconf = float(box.conf[0])
        xyxy = [round(float(v) * inv_scale, 1) for v in box.xyxy[0].tolist()]
        area_ratio = _box_area(xyxy) / img_area
        height_ratio = (xyxy[3] - xyxy[1]) / float(max(1, img_h))

        if area_ratio < 0.006:
            continue
        if raw_cls == "person":
            if bconf >= 0.40 and area_ratio >= 0.08:
                person_boxes.append(xyxy)
            continue
        if person_boxes and bconf < 0.62:
            overlaps_person = any(_box_iou_and_iomin(xyxy, pb)[0] >= 0.30 for pb in person_boxes)
            is_wall_span = area_ratio > 0.28 and height_ratio > 0.85
            if area_ratio > 0.55 or overlaps_person or is_wall_span:
                continue

        canon_cls, _ = DETECT_CLASS_MAPPING.get(raw_cls, ("trash", raw_cls.capitalize()))
        coco_boost = 0.0
        upgraded = None
        for cc in coco_containers:
            iou, io_min = _box_iou_and_iomin(xyxy, cc["bbox"])
            if iou >= 0.42 or io_min >= 0.65:
                default_lbl, allowed = COCO_CONTAINER_HINTS[cc["coco_class"]]
                if canon_cls in allowed:
                    cc["matched"] = True
                    coco_boost = max(coco_boost, cc["confidence"])
                elif cc["confidence"] >= bconf + 0.15 and bconf < 0.70:
                    cc["matched"] = True
                    upgraded = {
                        "source": "coco_hint",
                        "raw_class": cc["coco_class"],
                        "label": default_lbl,
                        "det_confidence": cc["confidence"],
                        "confidence": cc["confidence"],
                        "bbox": cc["bbox"],
                    }
                    break
        if upgraded is not None:
            raw_candidates.append(upgraded)
            continue

        if coco_boost > 0.0:
            bconf = 1.0 - (1.0 - bconf) * (1.0 - 0.45 * coco_boost)

        raw_candidates.append({
            "source": "waste_detect",
            "raw_class": raw_cls,
            "label": canon_cls,
            "det_confidence": bconf,
            "confidence": bconf,
            "bbox": xyxy,
        })

    for cc in coco_containers:
        if cc["matched"]:
            continue
        if any(_box_iou_and_iomin(cc["bbox"], rc["bbox"])[0] >= 0.30 for rc in raw_candidates):
            continue
        default_lbl, _ = COCO_CONTAINER_HINTS[cc["coco_class"]]
        raw_candidates.append({
            "source": "coco_hint",
            "raw_class": cc["coco_class"],
            "label": default_lbl,
            "det_confidence": cc["confidence"],
            "confidence": cc["confidence"],
            "bbox": cc["bbox"],
        })

    if raw_candidates:
        raw_candidates = manager._merge_vertically_split_boxes(raw_candidates, img_h)
        raw_candidates = manager._deduplicate_candidates(raw_candidates)
        for item in raw_candidates:
            area_ratio = _box_area(item["bbox"]) / img_area
            is_handheld = bool(
                person_boxes
                and area_ratio < 0.25
                and any(_box_iou_and_iomin(item["bbox"], pb)[1] >= 0.40 for pb in person_boxes)
            )
            item["center_score"] = compute_center_weighted_score(
                item["confidence"],
                item["bbox"],
                img_w,
                img_h,
                handheld_boost=1.35 if is_handheld else 1.0,
            )
        raw_candidates.sort(key=lambda x: x["center_score"], reverse=True)

    latency_ms = round((time.perf_counter() - t0) * 1000.0, 2)

    boxes: List[Dict[str, Any]] = []
    for idx, item in enumerate(raw_candidates, start=1):
        boxes.append({
            "id": idx,
            "source": item.get("source", "waste_detect"),
            "raw_class": item["raw_class"],
            "canonical_class": item["label"],
            "confidence": round(float(item["confidence"]), 4),
            "bbox": item["bbox"],
            "area_ratio": round(_box_area(item["bbox"]) / img_area, 4),
        })
    return boxes, det_res, latency_ms


def _extract_compare_coco_boxes(
    detector: YOLO,
    coco_detector: Optional[YOLO],
    pil_image: Image.Image,
    imgsz: int,
    conf: float,
) -> Tuple[List[Dict[str, Any]], Any, float]:
    img_w, img_h = pil_image.size
    img_area = float(max(1, img_w * img_h))

    t0 = time.perf_counter()
    det_res = detector(pil_image, imgsz=imgsz, conf=conf, verbose=False)[0]
    coco_res = coco_detector(pil_image, imgsz=imgsz, conf=conf, verbose=False)[0] if coco_detector else None
    latency_ms = round((time.perf_counter() - t0) * 1000.0, 2)

    waste_items: List[Dict[str, Any]] = []
    for b in det_res.boxes:
        raw_cls = str(detector.names[int(b.cls[0])]).strip()
        score = float(b.conf[0])
        xyxy = [round(float(v), 1) for v in b.xyxy[0].tolist()]
        canon_cls, _ = DETECT_CLASS_MAPPING.get(raw_cls, (raw_cls.lower(), raw_cls))
        waste_items.append({
            "source": "waste_detect",
            "raw_class": raw_cls,
            "canonical_class": canon_cls,
            "confidence": round(score, 4),
            "bbox": xyxy,
            "area_ratio": round(_box_area(xyxy) / img_area, 4),
        })
    waste_items.sort(key=lambda x: x["confidence"], reverse=True)

    coco_items: List[Dict[str, Any]] = []
    if coco_res is not None and coco_detector is not None:
        for cb in coco_res.boxes:
            raw_cls = str(coco_detector.names[int(cb.cls[0])]).strip()
            score = float(cb.conf[0])
            xyxy = [round(float(v), 1) for v in cb.xyxy[0].tolist()]
            coco_items.append({
                "source": "coco_yolo26n",
                "raw_class": raw_cls,
                "canonical_class": f"coco:{raw_cls}",
                "confidence": round(score, 4),
                "bbox": xyxy,
                "area_ratio": round(_box_area(xyxy) / img_area, 4),
            })
        coco_items.sort(key=lambda x: x["confidence"], reverse=True)

    combined = waste_items + coco_items
    boxes: List[Dict[str, Any]] = []
    for idx, item in enumerate(combined, start=1):
        boxes.append({"id": idx, **item})
    return boxes, det_res, latency_ms


def _render_boxed_image(
    pil_image: Image.Image,
    record: Dict[str, Any],
) -> Image.Image:
    fonts = _get_fonts()
    orig_w, orig_h = pil_image.size
    long_side = max(orig_w, orig_h, 1)
    if long_side < 960:
        scale = 960.0 / float(long_side)
    elif long_side > 1600:
        scale = 1600.0 / float(long_side)
    else:
        scale = 1.0

    img_disp_w = max(1, int(round(orig_w * scale)))
    img_disp_h = max(1, int(round(orig_h * scale)))
    resized = pil_image.resize((img_disp_w, img_disp_h), Image.Resampling.LANCZOS)

    canvas_w = max(920, img_disp_w)
    img_ox = (canvas_w - img_disp_w) // 2

    header_h = 72
    boxes = record["boxes"]
    display_rows = boxes[:6]
    extra_note = len(boxes) > 6
    row_count = max(1, len(display_rows)) + (1 if extra_note else 0)
    footer_h = 46 + row_count * 24 + 14

    total_h = header_h + img_disp_h + footer_h
    canvas = Image.new("RGB", (canvas_w, total_h), (241, 245, 249))
    draw = ImageDraw.Draw(canvas)

    # Header bar
    draw.rectangle((0, 0, canvas_w, header_h), fill=(15, 23, 42))
    header_title = f"STAGE-1 BOX BORDER EXPORT  •  {record['model_file']}  ({record['mode']})"
    draw.text((20, 12), header_title, font=fonts["title"], fill=(255, 255, 255))
    header_meta = (
        f"Ảnh: {record['filename']} ({orig_w}×{orig_h})   |   "
        f"Conf >= {record['conf_threshold']:.2f}   |   "
        f"Latency: {record['inference_time_ms']:.2f} ms   |   "
        f"Boxes: {record['box_count']}"
    )
    draw.text((20, 42), header_meta, font=fonts["mono"], fill=(148, 163, 184))

    # Paste image
    img_oy = header_h
    if img_ox > 0:
        draw.rectangle((0, img_oy, canvas_w, img_oy + img_disp_h), fill=(226, 232, 240))
    canvas.paste(resized, (img_ox, img_oy))

    # Draw box borders or zero-box warning banner
    if not boxes:
        banner_text = "KHÔNG PHÁT HIỆN KHUNG VẬT THỂ (0 BOXES)"
        bb = draw.textbbox((0, 0), banner_text, font=fonts["sub_bold"])
        bw = bb[2] - bb[0] + 24
        bx1 = img_ox + 16
        by1 = img_oy + 16
        draw.rounded_rectangle((bx1, by1, bx1 + bw, by1 + 34), radius=8, fill=(220, 38, 38))
        draw.text((bx1 + 12, by1 + 7), banner_text, font=fonts["sub_bold"], fill=(255, 255, 255))
    else:
        waste_color_idx = 0
        occupied_tags: List[Tuple[int, int, int, int]] = []
        for b in boxes:
            x1, y1, x2, y2 = b["bbox"]
            dx1 = max(img_ox, min(img_ox + img_disp_w - 1, img_ox + x1 * scale))
            dy1 = max(img_oy, min(img_oy + img_disp_h - 1, img_oy + y1 * scale))
            dx2 = max(dx1 + 2, min(img_ox + img_disp_w - 1, img_ox + x2 * scale))
            dy2 = max(dy1 + 2, min(img_oy + img_disp_h - 1, img_oy + y2 * scale))

            is_coco = b["source"].startswith("coco")
            if is_coco:
                color = COCO_CYAN
                _draw_dashed_rect(draw, (dx1, dy1, dx2, dy2), fill=color, width=3)
                prefix = "[COCO] "
            else:
                color = SOLID_PALETTE[waste_color_idx % len(SOLID_PALETTE)]
                waste_color_idx += 1
                draw.rectangle((dx1, dy1, dx2, dy2), outline=color, width=3)
                _draw_corner_brackets(draw, (dx1, dy1, dx2, dy2), fill=color, thickness=5)
                prefix = ""

            ix1, iy1, ix2, iy2 = [int(round(v)) for v in b["bbox"]]
            tag = f"#{b['id']} {prefix}{b['raw_class']} {b['confidence'] * 100:.1f}% [{ix1},{iy1},{ix2},{iy2}]"
            tb = draw.textbbox((0, 0), tag, font=fonts["tag"])
            tw = (tb[2] - tb[0]) + 14
            th = (tb[3] - tb[1]) + 8

            tx1 = int(max(img_ox + 2, min(img_ox + img_disp_w - tw - 2, dx1)))
            ty1 = int(dy1 - th - 3)
            if ty1 < img_oy + 2:
                ty1 = int(min(img_oy + img_disp_h - th - 2, dy1 + 4))

            # Tránh đè label của các box cạnh nhau nếu trùng tọa độ
            for ox1, oy1, ox2, oy2 in occupied_tags:
                if not (tx1 + tw <= ox1 or tx1 >= ox2 or ty1 + th <= oy1 or ty1 >= oy2):
                    shifted_y = oy2 + 3
                    if shifted_y + th <= img_oy + img_disp_h - 2:
                        ty1 = shifted_y

            occupied_tags.append((tx1, ty1, tx1 + tw, ty1 + th))
            draw.rounded_rectangle((tx1, ty1, tx1 + tw, ty1 + th), radius=5, fill=color)
            draw.text((tx1 + 7, ty1 + 3), tag, font=fonts["tag"], fill=(255, 255, 255))

    # Footer bar with box coordinates table
    fy0 = header_h + img_disp_h
    draw.rectangle((0, fy0, canvas_w, total_h), fill=(15, 23, 42))
    draw.text(
        (20, fy0 + 12),
        f"Tọa độ Box Border phát hiện được ({record['box_count']} boxes):",
        font=fonts["sub_bold"],
        fill=(255, 255, 255),
    )

    ry = fy0 + 42
    if not boxes:
        draw.text(
            (20, ry),
            "• Không có box nào đạt ngưỡng tin cậy từ mô hình Stage-1 (vật thể nằm ngoài các lớp đã huấn luyện).",
            font=fonts["body"],
            fill=(248, 113, 113),
        )
    else:
        for b in display_rows:
            ix1, iy1, ix2, iy2 = [int(round(v)) for v in b["bbox"]]
            src_tag = "[COCO] " if b["source"].startswith("coco") else ""
            row_txt = (
                f"#{b['id']:<2} {src_tag}{b['raw_class']} -> {b['canonical_class']}  |  "
                f"conf={b['confidence'] * 100:5.1f}%  |  "
                f"bbox=[{ix1}, {iy1}, {ix2}, {iy2}]  |  "
                f"area={b['area_ratio'] * 100:4.1f}%"
            )
            row_color = (103, 232, 249) if b["source"].startswith("coco") else (226, 232, 240)
            draw.text((20, ry), row_txt, font=fonts["mono"], fill=row_color)
            ry += 24
        if extra_note:
            draw.text(
                (20, ry),
                f"... và {len(boxes) - 6} box khác (xem chi tiết trong stage1_boxes.json).",
                font=fonts["body"],
                fill=(148, 163, 184),
            )

    return canvas


def _build_summary_grid(
    boxed_paths: List[Path],
    output_path: Path,
    model_file: str,
    mode: str,
    cols: int = 3,
) -> Optional[Path]:
    selected = [p for p in boxed_paths if p.exists()][:12]
    if len(selected) < 2:
        return None

    fonts = _get_fonts()
    cols = max(1, min(cols, len(selected)))
    rows = (len(selected) + cols - 1) // cols

    cell_w = 540
    thumbs: List[Image.Image] = []
    max_cell_h = 0
    for p in selected:
        with Image.open(p) as im:
            rgb = im.convert("RGB")
            ratio = cell_w / float(max(1, rgb.width))
            th = max(1, int(round(rgb.height * ratio)))
            if th > 760:
                scale_h = 760.0 / float(th)
                tw = max(1, int(round(cell_w * scale_h)))
                thumb = rgb.resize((tw, 760), Image.Resampling.LANCZOS)
                cell = Image.new("RGB", (cell_w, 760), (226, 232, 240))
                cell.paste(thumb, ((cell_w - tw) // 2, 0))
                thumbs.append(cell)
                max_cell_h = max(max_cell_h, 760)
            else:
                thumbs.append(rgb.resize((cell_w, th), Image.Resampling.LANCZOS))
                max_cell_h = max(max_cell_h, th)

    gap = 18
    banner_h = 72
    grid_w = gap + cols * (cell_w + gap)
    grid_h = banner_h + gap + rows * (max_cell_h + gap)

    grid = Image.new("RGB", (grid_w, grid_h), (241, 245, 249))
    draw = ImageDraw.Draw(grid)
    draw.rectangle((0, 0, grid_w, banner_h), fill=(15, 23, 42))
    draw.text(
        (24, 14),
        f"EcoLink Stage-1 Object Detection Grid  •  {model_file} (mode={mode})",
        font=fonts["title"],
        fill=(255, 255, 255),
    )
    draw.text(
        (24, 42),
        f"Hiển thị {len(selected)}/{len(boxed_paths)} ảnh xuất box border ở Giai đoạn 1",
        font=fonts["body"],
        fill=(148, 163, 184),
    )

    for idx, thumb in enumerate(thumbs):
        r = idx // cols
        c = idx % cols
        x = gap + c * (cell_w + gap)
        y = banner_h + gap + r * (max_cell_h + gap)
        if thumb.height < max_cell_h:
            draw.rectangle((x, y, x + cell_w, y + max_cell_h), fill=(226, 232, 240))
        grid.paste(thumb, (x, y))

    output_path.parent.mkdir(parents=True, exist_ok=True)
    grid.save(output_path, format="PNG")
    return output_path


def _make_unique_stem(img_path: Path, source_root: Path, used_stems: Dict[str, int]) -> str:
    base_stem = img_path.stem
    if source_root.is_dir():
        try:
            rel_parent = img_path.parent.relative_to(source_root)
            if str(rel_parent) != ".":
                prefix = "_".join(rel_parent.parts)
                base_stem = f"{prefix}_{img_path.stem}"
        except ValueError:
            pass

    count = used_stems.get(base_stem, 0)
    used_stems[base_stem] = count + 1
    return base_stem if count == 0 else f"{base_stem}_{count + 1}"


def export_stage1_boxes(
    source: Optional[str] = None,
    model_arg: Optional[str] = None,
    output_dir: str = "runs/stage1_detect_boxes",
    mode: str = "raw",
    style: str = "boxed",
    conf: float = 0.25,
    imgsz: int = 640,
    save_crops: bool = False,
    per_class: int = 0,
    recursive: bool = False,
    limit: int = 0,
    no_grid: bool = False,
    grid_cols: int = 3,
) -> Dict[str, Any]:
    model_path = resolve_stage1_model_path(model_arg)
    source_path = resolve_source_path(source)
    images = collect_images(source_path, per_class=per_class, recursive=recursive, limit=limit)
    if not images:
        raise RuntimeError(f"Không tìm thấy tệp ảnh hợp lệ nào trong '{source_path}'.")

    out_dir = Path(output_dir)
    if not out_dir.is_absolute():
        out_dir = ROOT_DIR / out_dir
    out_dir.mkdir(parents=True, exist_ok=True)

    crops_dir = out_dir / "crops"
    if save_crops:
        crops_dir.mkdir(parents=True, exist_ok=True)

    detector = YOLO(str(model_path))
    coco_detector: Optional[YOLO] = None
    manager: Optional[ModelManager] = None

    if mode in ("stage1-pipeline", "compare-coco"):
        coco_path = resolve_coco_model_path()
        if coco_path is not None:
            coco_detector = YOLO(str(coco_path))
        else:
            print("[!] Cảnh báo: Không tìm thấy 'yolo26n.pt' cho nhánh COCO phụ trợ.")

    if mode == "stage1-pipeline":
        manager = ModelManager(model_path.parent)
        manager._loaded_models["yolo26_detect"] = detector
        manager._loaded_weight_names["yolo26_detect"] = model_path.name
        if coco_detector is not None:
            manager._loaded_models["_coco_yolo26n"] = coco_detector

    # Warm-up trước khi đo thời gian thực
    with Image.open(images[0]) as warm_im:
        warm_rgb = ImageOps.exif_transpose(warm_im).convert("RGB")
        detector(warm_rgb, imgsz=imgsz, conf=conf, verbose=False)
        if coco_detector is not None:
            coco_detector(warm_rgb, imgsz=320 if mode == "stage1-pipeline" else imgsz, conf=conf, verbose=False)

    device_str = "cuda" if torch.cuda.is_available() else "cpu"
    records: List[Dict[str, Any]] = []
    grid_sources: List[Path] = []
    used_stems: Dict[str, int] = {}

    for img_path in images:
        with Image.open(img_path) as raw_im:
            pil_img = ImageOps.exif_transpose(raw_im).convert("RGB")

        img_w, img_h = pil_img.size
        stem = _make_unique_stem(img_path, source_path, used_stems)

        if mode == "raw":
            boxes, raw_det_res, latency_ms = _extract_raw_waste_boxes(detector, pil_img, imgsz=imgsz, conf=conf)
        elif mode == "stage1-pipeline":
            assert manager is not None
            boxes, raw_det_res, latency_ms = _extract_stage1_pipeline_boxes(
                detector, coco_detector, manager, pil_img, imgsz=imgsz, conf=conf
            )
        elif mode == "compare-coco":
            boxes, raw_det_res, latency_ms = _extract_compare_coco_boxes(
                detector, coco_detector, pil_img, imgsz=imgsz, conf=conf
            )
        else:
            raise ValueError(f"Chế độ '{mode}' không hợp lệ.")

        if save_crops and boxes:
            for b in boxes:
                ix1 = max(0, int(round(b["bbox"][0])))
                iy1 = max(0, int(round(b["bbox"][1])))
                ix2 = min(img_w, int(round(b["bbox"][2])))
                iy2 = min(img_h, int(round(b["bbox"][3])))
                if ix2 > ix1 and iy2 > iy1:
                    crop_im = pil_img.crop((ix1, iy1, ix2, iy2))
                    lbl_tok = _sanitize_crop_token(b["raw_class"])
                    crop_name = f"{stem}_box{b['id']}_{lbl_tok}.jpg"
                    crop_im.save(crops_dir / crop_name, format="JPEG", quality=92)

        primary = boxes[0] if boxes else None
        all_boxes_summary = "; ".join(
            f"#{b['id']} {'[COCO] ' if b['source'].startswith('coco') else ''}{b['raw_class']} "
            f"({b['confidence'] * 100:.1f}%) {[int(round(v)) for v in b['bbox']]}"
            for b in boxes
        )

        record: Dict[str, Any] = {
            "filename": img_path.name,
            "source_path": str(img_path),
            "image_width": img_w,
            "image_height": img_h,
            "mode": mode,
            "model_file": model_path.name,
            "device": device_str,
            "conf_threshold": conf,
            "box_count": len(boxes),
            "primary_raw_class": primary["raw_class"] if primary else "",
            "primary_canonical_class": primary["canonical_class"] if primary else "",
            "primary_confidence": primary["confidence"] if primary else 0.0,
            "primary_bbox": json.dumps([int(round(v)) for v in primary["bbox"]]) if primary else "[]",
            "all_boxes_summary": all_boxes_summary,
            "inference_time_ms": latency_ms,
            "boxes": boxes,
            "output_image": "",
            "raw_plot_image": "",
        }

        primary_out: Optional[Path] = None
        if style in ("boxed", "both"):
            boxed_img = _render_boxed_image(pil_img, record)
            boxed_path = out_dir / f"{stem}_stage1_box.png"
            boxed_img.save(boxed_path, format="PNG")
            record["output_image"] = str(boxed_path)
            primary_out = boxed_path

        if style in ("raw", "both"):
            raw_plot_path = out_dir / f"{stem}_ultralytics_raw.jpg"
            arr_bgr = raw_det_res.plot()
            Image.fromarray(arr_bgr[:, :, ::-1]).save(raw_plot_path, format="JPEG", quality=92)
            record["raw_plot_image"] = str(raw_plot_path)
            if primary_out is None:
                record["output_image"] = str(raw_plot_path)
                primary_out = raw_plot_path

        if primary_out is not None:
            grid_sources.append(primary_out)
        records.append(record)

    grid_path: Optional[Path] = None
    if not no_grid and len(grid_sources) >= 2:
        grid_path = _build_summary_grid(
            grid_sources,
            out_dir / "summary_grid.png",
            model_file=model_path.name,
            mode=mode,
            cols=grid_cols,
        )

    json_path = out_dir / "stage1_boxes.json"
    with open(json_path, "w", encoding="utf-8") as jf:
        json.dump(records, jf, ensure_ascii=False, indent=2)

    csv_path = out_dir / "stage1_boxes.csv"
    csv_fields = [
        "filename",
        "image_width",
        "image_height",
        "mode",
        "model_file",
        "conf_threshold",
        "box_count",
        "primary_raw_class",
        "primary_canonical_class",
        "primary_confidence",
        "primary_bbox",
        "all_boxes_summary",
        "inference_time_ms",
        "output_image",
    ]
    with open(csv_path, "w", encoding="utf-8-sig", newline="") as cf:
        writer = csv.DictWriter(cf, fieldnames=csv_fields)
        writer.writeheader()
        for r in records:
            writer.writerow({k: r.get(k, "") for k in csv_fields})

    return {
        "model_path": str(model_path),
        "source_path": str(source_path),
        "output_dir": str(out_dir),
        "crops_dir": str(crops_dir) if save_crops else None,
        "total_images": len(records),
        "summary_grid": str(grid_path) if grid_path else None,
        "json_path": str(json_path),
        "csv_path": str(csv_path),
        "records": records,
    }


def _print_summary(result: Dict[str, Any]) -> None:
    print("=" * 110)
    print(f"ECOLINK STAGE-1 BOX BORDER EXPORT  |  Model: {result['model_path']}")
    print(f"Source: {result['source_path']}  |  Images: {result['total_images']}")
    print(f"Output: {result['output_dir']}")
    print("=" * 110)
    print(f"{'File':<32} | {'Boxes':>5} | {'ms':>7} | {'Primary / Detected Boxes':<40} | Output")
    print("-" * 110)
    for r in result["records"]:
        fname = r["filename"]
        if len(fname) > 31:
            fname = fname[:28] + "..."
        summary = r["all_boxes_summary"] or "(0 boxes)"
        if len(summary) > 39:
            summary = summary[:36] + "..."
        out_name = Path(r["output_image"]).name if r["output_image"] else "-"
        print(
            f"{fname:<32} | {r['box_count']:>5} | {r['inference_time_ms']:7.2f} | {summary:<40} | {out_name}"
        )
    print("-" * 110)
    if result["summary_grid"]:
        print(f"[+] Summary Grid : {result['summary_grid']}")
    if result["crops_dir"]:
        print(f"[+] Cropped Boxes: {result['crops_dir']}")
    print(f"[+] JSON Report  : {result['json_path']}")
    print(f"[+] CSV Report   : {result['csv_path']}")


def build_arg_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        description="Xuất box border vật thể ở Giai đoạn 1 (YOLO26 Object Detection) kèm tọa độ và báo cáo JSON/CSV."
    )
    parser.add_argument(
        "source",
        nargs="?",
        default=None,
        help="Đường dẫn tệp ảnh hoặc thư mục ảnh (mặc định: 'data test' hoặc 'data/trashnet_split/val').",
    )
    parser.add_argument(
        "-m",
        "--model",
        default=None,
        help="Đường dẫn checkpoint Stage-1 Detect .pt (mặc định tự tìm yolo26s/yolo26n_waste_detect.pt).",
    )
    parser.add_argument(
        "-o",
        "--output-dir",
        default="runs/stage1_detect_boxes",
        help="Thư mục xuất ảnh box border (mặc định: runs/stage1_detect_boxes).",
    )
    parser.add_argument(
        "--mode",
        choices=["raw", "stage1-pipeline", "compare-coco"],
        default="raw",
        help="Chế độ Stage-1: raw (thuần waste_detect), stage1-pipeline (logic Stage-1 EcoLink), compare-coco (so sánh thêm 80 lớp COCO).",
    )
    parser.add_argument(
        "--style",
        choices=["boxed", "raw", "both"],
        default="boxed",
        help="Kiểu ảnh xuất ra: boxed (ảnh kèm box border + bảng tọa độ), raw (Ultralytics plot), both (cả hai).",
    )
    parser.add_argument(
        "--conf",
        type=float,
        default=0.25,
        help="Ngưỡng confidence tối thiểu để giữ box (mặc định: 0.25).",
    )
    parser.add_argument(
        "--imgsz",
        type=int,
        default=640,
        help="Kích thước đầu vào cho bộ dò Stage-1 (mặc định: 640).",
    )
    parser.add_argument(
        "--save-crops",
        action="store_true",
        help="Lưu thêm từng vùng ảnh cắt theo box border vào thư mục con crops/.",
    )
    parser.add_argument(
        "--per-class",
        type=int,
        default=0,
        help="Nếu source có nhiều thư mục con theo lớp, lấy tối đa N ảnh mỗi lớp (0 = tắt).",
    )
    parser.add_argument(
        "-r",
        "--recursive",
        action="store_true",
        help="Quét đệ quy các thư mục con.",
    )
    parser.add_argument(
        "--limit",
        type=int,
        default=0,
        help="Giới hạn tổng số ảnh quét (0 = không giới hạn).",
    )
    parser.add_argument(
        "--no-grid",
        action="store_true",
        help="Không tạo ảnh lưới tổng hợp summary_grid.png.",
    )
    parser.add_argument(
        "--grid-cols",
        type=int,
        default=3,
        help="Số cột của ảnh summary_grid.png (mặc định: 3).",
    )
    return parser


def main() -> None:
    parser = build_arg_parser()
    args = parser.parse_args()
    result = export_stage1_boxes(
        source=args.source,
        model_arg=args.model,
        output_dir=args.output_dir,
        mode=args.mode,
        style=args.style,
        conf=args.conf,
        imgsz=args.imgsz,
        save_crops=args.save_crops,
        per_class=args.per_class,
        recursive=args.recursive,
        limit=args.limit,
        no_grid=args.no_grid,
        grid_cols=args.grid_cols,
    )
    _print_summary(result)


if __name__ == "__main__":
    main()
