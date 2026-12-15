import os
import io
import time
import json
from pathlib import Path
from typing import List, Optional, Dict, Any, Union

from fastapi import FastAPI, UploadFile, File, Form, Query, HTTPException, status
from fastapi.responses import JSONResponse, FileResponse, RedirectResponse
from fastapi.middleware.cors import CORSMiddleware
from pydantic import BaseModel, Field
from PIL import Image

from model_manager import (
    CLASS_NAMES,
    DEFAULT_MODEL_ID,
    DEVICE,
    DISPLAY_NAMES,
    ModelManager,
)

START_TIME = time.time()
MAX_IMAGE_SIZE_BYTES = 10 * 1024 * 1024  # 10 MB

# Khởi tạo App AI Service với Metadata OpenAPI chi tiết
app = FastAPI(
    title="EcoLink Dedicated AI Vision Service",
    description="""
    Microservice Thị giác Máy tính Phân loại Rác thải Tái chế Hợp nhất YOLO26 (EcoLink AI Vision Service).

    Kiến trúc trọng tâm **Unified YOLO26 Two-Stage Engine**:
    - **YOLO26 Waste Object Detection (`yolo26_detect`)**: Định vị đa vật thể End-to-End NMS-Free & DFL-Free, kết hợp bộ dò COCO `yolo26n.pt` và ưu tiên tâm khung ngắm.
    - **YOLO26 Nano Classification (`yolo26n_cls`) & Small (`yolo26s_cls`)**: Phân loại tinh 10 danh mục rác chuẩn EcoLink (từ 12 lớp gốc) bằng True Batch Inference siêu tốc.
    - Hỗ trợ tương thích ngược alias (`yolov8_detect`, `yolov8n`) và hai mô hình benchmark Torchvision (`mobilenet_v3`, `efficientnet_b0`).

    Tích hợp cơ chế an toàn AI (Safe AI):
    - **Out-of-Distribution (OOD)**: Tự động phát hiện và cảnh báo ảnh có độ tin cậy < 60% hoặc không thuộc 10 danh mục rác.
    - **Knowledge Base Integration**: Tự động liên kết nhãn nhận diện với Quy tắc phân loại rác tĩnh (thùng rác, các bước xử lý).
    """,
    version="3.0.0",
    docs_url="/docs",
    redoc_url="/redoc"
)

# Cấu hình CORS
app.add_middleware(
    CORSMiddleware,
    allow_origins=["*"],
    allow_credentials=True,
    allow_methods=["*"],
    allow_headers=["*"],
)

# Định vị các thư mục tài nguyên
SERVICE_DIR = Path(__file__).resolve().parent
ROOT_DIR = SERVICE_DIR.parent.parent

# Tìm thư mục data và models
DATA_DIR = ROOT_DIR / "data" if (ROOT_DIR / "data").exists() else SERVICE_DIR / "data"
MODELS_DIR = SERVICE_DIR / "models" if (SERVICE_DIR / "models").exists() else ROOT_DIR / "models"
SAMPLES_DIR = DATA_DIR / "trashnet_split" / "val"

RULES_FILE = DATA_DIR / "rules.json"
FEEDBACK_FILE = DATA_DIR / "feedback.json"
STATS_FILE = DATA_DIR / "stats.json"

DATA_DIR.mkdir(parents=True, exist_ok=True)
MODELS_DIR.mkdir(parents=True, exist_ok=True)

# Khởi tạo ModelManager
model_manager = ModelManager(MODELS_DIR)
DEFAULT_THRESHOLD = 0.60

# --- Helper Functions cho Rules, Feedback và Stats ---

def load_rules_data() -> Dict[str, Any]:
    if RULES_FILE.exists():
        try:
            with open(RULES_FILE, "r", encoding="utf-8") as f:
                return json.load(f)
        except Exception:
            pass
    return {"rules": {}, "confidence_threshold": DEFAULT_THRESHOLD}

def save_rules_data(data: Dict[str, Any]) -> None:
    with open(RULES_FILE, "w", encoding="utf-8") as f:
        json.dump(data, f, ensure_ascii=False, indent=2)

def load_feedback_data() -> List[Dict[str, Any]]:
    if FEEDBACK_FILE.exists():
        try:
            with open(FEEDBACK_FILE, "r", encoding="utf-8") as f:
                return json.load(f)
        except Exception:
            pass
    return []

def save_feedback_data(items: List[Dict[str, Any]]) -> None:
    with open(FEEDBACK_FILE, "w", encoding="utf-8") as f:
        json.dump(items, f, ensure_ascii=False, indent=2)

def record_scan_stat(category: str, confidence: float, is_ood: bool, latency_ms: float, model_used: str):
    stats = {
        "total_scans": 0,
        "categories": {},
        "ood_count": 0,
        "avg_latency_ms": 0.0,
        "recent": []
    }
    if STATS_FILE.exists():
        try:
            with open(STATS_FILE, "r", encoding="utf-8") as f:
                stats = json.load(f)
        except Exception:
            pass

    stats["total_scans"] += 1
    if is_ood:
        stats["ood_count"] += 1
    else:
        stats["categories"][category] = stats["categories"].get(category, 0) + 1

    prev_avg = stats.get("avg_latency_ms", 0.0)
    total = stats["total_scans"]
    stats["avg_latency_ms"] = round(((prev_avg * (total - 1)) + latency_ms) / total, 2)

    stats["recent"].insert(0, {
        "category": category,
        "confidence": round(confidence * 100, 1),
        "is_ood": is_ood,
        "model": model_used,
        "latency_ms": latency_ms,
        "timestamp": time.strftime("%Y-%m-%d %H:%M:%S")
    })
    stats["recent"] = stats["recent"][:25]

    try:
        with open(STATS_FILE, "w", encoding="utf-8") as f:
            json.dump(stats, f, ensure_ascii=False, indent=2)
    except Exception:
        pass


# --- Pydantic Data Transfer Objects (Schemas) ---

class WastePrediction(BaseModel):
    label: str = Field(..., example="plastic", description="Mã nhãn rác phân loại")
    confidence: float = Field(..., example=0.945, description="Độ tin cậy từ 0.0 đến 1.0")
    display_name: str = Field(..., example="Nhựa tái chế (Plastic)", description="Tên hiển thị tiếng Việt")

class DetectedObjectItem(BaseModel):
    id: int = Field(1, example=1, description="Thứ tự ưu tiên từ #1 (theo Center-Weighted Score)")
    raw_class: str = Field(..., example="plastic", description="Nhãn gốc từ mô hình dò vật thể")
    label: str = Field(..., example="plastic", description="Mã danh mục rác chuẩn EcoLink")
    display_name: str = Field(..., example="Nhựa tái chế (Plastic)", description="Tên hiển thị tiếng Việt")
    confidence: float = Field(..., example=0.924, description="Độ tin cậy kết hợp 2 giai đoạn (0.0..1.0)")
    center_score: float = Field(0.0, example=0.812, description="Điểm ưu tiên trọng số tâm ảnh & diện tích")
    is_primary: bool = Field(False, example=True, description="Vật thể chính đang được ưu tiên hiển thị")
    source: Optional[str] = Field("two_stage_ensemble", description="Nguồn pipeline tạo khung")
    bbox: List[float] = Field(..., example=[120.5, 85.0, 450.2, 680.0], description="Tọa độ khung [x1, y1, x2, y2] trên ảnh gốc")

class AiScanResponse(BaseModel):
    success: bool = Field(True, description="Trạng thái thực thi yêu cầu")
    is_out_of_distribution: bool = Field(False, description="Cờ cảnh báo vật thể ngoại lai hoặc độ tin cậy thấp")
    confidence_threshold: float = Field(0.60, description="Ngưỡng tin cậy áp dụng")
    model_used: str = Field(..., example="yolo26_detect", description="Mã định danh mô hình đã sử dụng")
    model_name: str = Field(..., example="YOLO26 Waste Object Detection (End-to-End NMS-Free)", description="Tên mô hình")
    model_family: str = Field(..., example="YOLO26 End-to-End NMS-Free (Two-Stage)", description="Kiến trúc mạng")
    image_width: int = Field(0, example=1280, description="Chiều rộng pixel của ảnh gốc")
    image_height: int = Field(0, example=720, description="Chiều cao pixel của ảnh gốc")
    top_prediction: Optional[WastePrediction] = None
    predictions: List[WastePrediction] = Field(default=[], description="Top-3 kết quả có độ tin cậy cao nhất")
    all_probabilities: List[WastePrediction] = Field(default=[], description="Phân phối xác suất toàn bộ 6 lớp rác")
    detected_count: int = Field(0, example=2, description="Tổng số vật thể được đóng khung trong ảnh")
    category_summary: Dict[str, int] = Field(default={}, example={"plastic": 2}, description="Thống kê số lượng theo từng danh mục")
    detected_objects: List[DetectedObjectItem] = Field(default=[], description="Danh sách tọa độ Bounding Box và nhãn của từng vật thể")
    sorting_rule: Optional[Dict[str, Any]] = Field(None, description="Quy tắc phân loại và hướng dẫn xử lý tĩnh")
    pipeline: Optional[str] = Field("yolo26_unified_two_stage", description="Phương thức suy luận")
    cropped_bbox: Optional[List[float]] = Field(None, description="Tọa độ khung chữ nhật vật thể chính [x1, y1, x2, y2]")
    inference_time_ms: float = Field(..., example=18.4, description="Thời gian suy luận mô hình (mili-giây)")

class BatchScanItem(BaseModel):
    filename: str
    success: bool
    is_out_of_distribution: bool
    top_prediction: Optional[WastePrediction] = None
    inference_time_ms: float

class BatchScanResponse(BaseModel):
    success: bool
    total_files: int
    model_used: str
    total_inference_time_ms: float
    avg_inference_time_ms: float
    results: List[BatchScanItem]

class DetectedItem(BaseModel):
    id: int = Field(1, example=1, description="Thứ tự vật thể")
    raw_class: str = Field(..., example="plastic", description="Nhãn nhận diện từ mô hình Object Detection")
    category: str = Field(..., example="plastic", description="Nhóm phân loại rác EcoLink")
    display_name: str = Field(..., example="Nhựa tái chế (Plastic)", description="Tên tiếng Việt")
    confidence: float = Field(..., example=0.942, description="Độ tự tin phát hiện")
    center_score: float = Field(0.0, example=0.812, description="Điểm ưu tiên tâm ảnh")
    is_primary: bool = Field(False, example=True, description="Vật thể chính")
    bbox: List[float] = Field(..., example=[120.5, 450.2, 640.0, 2400.0], description="Tọa độ khung [x1, y1, x2, y2]")

class WasteDetectionResponse(BaseModel):
    success: bool = Field(True, description="Trạng thái thực thi")
    image_width: int = Field(0, example=1280)
    image_height: int = Field(0, example=720)
    total_items: int = Field(..., example=4, description="Tổng số lượng món rác được phát hiện trong ảnh")
    category_summary: Dict[str, int] = Field(..., example={"plastic": 4}, description="Thống kê số lượng theo từng loại rác")
    detected_objects: List[DetectedItem] = Field(..., description="Chi tiết tọa độ và loại của từng món rác")
    annotated_image_base64: Optional[str] = Field(None, description="Hình ảnh đã vẽ Bounding Box trực quan (chuỗi Base64 Data URL)")
    inference_time_ms: float = Field(..., example=12.5, description="Thời gian suy luận (ms)")

class FeedbackCreateRequest(BaseModel):
    predicted_label: str = Field(..., example="plastic")
    user_reported_label: str = Field(..., example="paper")
    confidence_score: float = Field(..., example=0.62)
    note: Optional[str] = Field("", example="Chai nhựa có dán nhãn giấy lớn")
    image_url: Optional[str] = Field(None, example="")

class CuratedYoloBox(BaseModel):
    category_code: str
    x_center: float
    y_center: float
    width: float
    height: float

class CuratedDatasetSample(BaseModel):
    item_id: str
    image_url: str
    image_sha256: str
    split: str = Field(..., pattern="^(train|val|validation|test)$")
    category_code: str
    annotations: List[CuratedYoloBox] = Field(default_factory=list)

class DatasetCurateRequest(BaseModel):
    version_code: str = Field(..., example="v1.1.0")
    version_name: str = Field(..., example="Dataset T11/2026")
    train_ratio: int = Field(70, ge=1, le=100)
    val_ratio: int = Field(20, ge=0, le=99)
    test_ratio: int = Field(10, ge=0, le=99)
    items: List[CuratedDatasetSample] = Field(default_factory=list)

class RuleUpdateRequest(BaseModel):
    category: Optional[str] = Field(None, example="plastic")
    bin_color_name: Optional[str] = Field(None, example="Thùng Màu Vàng")
    instructions: Optional[Union[List[str], str]] = Field(None, example=["Tráng sạch", "Bóp dẹp chai"])
    confidence_threshold: Optional[float] = Field(None, description="Ngưỡng tin cậy OOD", example=0.65)
    title: Optional[str] = Field(None, example="Quy tắc phân loại Nhựa tái chế")
    handling_action: Optional[str] = Field(None, example="Bỏ vào thùng chuyên biệt")
    hazard_warning: Optional[str] = Field(None, example="")
    is_active: Optional[bool] = Field(None, example=True)


# --- API Routes ---

@app.get("/", include_in_schema=False)
def root():
    """Chuyển hướng về trang tài liệu Swagger OpenAPI"""
    return RedirectResponse(url="/docs")


@app.get("/health", tags=["1. System & Health"])
def health_check():
    """Kiểm tra tình trạng sức khỏe của dịch vụ, cấu hình phần cứng và model"""
    rules = load_rules_data()
    return {
        "status": "healthy",
        "service": "EcoLink.AiService",
        "version": "3.0.0",
        "uptime_seconds": round(time.time() - START_TIME, 1),
        "hardware_device": str(DEVICE),
        "cuda_available": DEVICE.type == "cuda",
        "models_available": [m["id"] for m in model_manager.list_available_models() if m["is_ready"]],
        "default_model": DEFAULT_MODEL_ID,
        "confidence_threshold": rules.get("confidence_threshold", DEFAULT_THRESHOLD)
    }


@app.get("/api/v1/models", tags=["2. Model Management"])
def list_models():
    """Lấy danh sách các mô hình AI có sẵn và trạng thái file trọng số"""
    return {
        "models": model_manager.list_available_models(),
        "default_model": DEFAULT_MODEL_ID,
        "supported_classes": CLASS_NAMES,
        "classes_count": len(CLASS_NAMES)
    }


@app.get("/api/v1/models/{model_id}", tags=["2. Model Management"])
def get_model_details(model_id: str):
    """Lấy thông số kỹ thuật, cấu trúc mạng và chỉ số benchmark của mô hình cụ thể"""
    details = model_manager.get_model_details(model_id)
    if not details:
        raise HTTPException(status_code=404, detail=f"Không tìm thấy mô hình với id '{model_id}'")
    return details


@app.post("/api/v1/classify", response_model=AiScanResponse, tags=["3. Waste Classification"])
async def classify_waste_image(
    file: UploadFile = File(..., description="Tập tin hình ảnh rác cần phân loại (jpg, png, webp)"),
    model: str = Form(DEFAULT_MODEL_ID, description="Mô hình AI: yolo26_detect (Mặc định - YOLO26 End-to-End + YOLO26s-cls), yolo26s_cls (Độ chính xác cao 256px), yolo26n_cls (Siêu nhẹ 224px), hoặc alias cũ yolov8_detect / yolov8n"),
    use_detection_crop: bool = Form(True, description="Tự động khoanh vùng vật thể & lọc bỏ phông nền nhiễu trước khi phân loại (Two-Stage)"),
    confidence_threshold: Optional[float] = Form(None, description="Ngưỡng tin cậy OOD (Mặc định 0.60)")
):
    """
    Nhận diện và phân loại rác thải đa vật thể qua ảnh trên kiến trúc YOLO26 Unified Two-Stage:
    - Tự động khoanh vùng Bounding Box từng món rác, ưu tiên vật thể gần tâm khung hình.
    - Chạy phân loại tinh YOLO26n-cls bằng True Batch Inference trên từng vùng đã cắt.
    - Kiểm tra ngoại lai (OOD): Nếu độ tin cậy < ngưỡng (0.60) thì đánh dấu `is_out_of_distribution = true`.
    """
    try:
        resolved_model = model_manager.resolve_model_id(model)
    except ValueError as ve:
        raise HTTPException(
            status_code=status.HTTP_400_BAD_REQUEST,
            detail=str(ve)
        )

    if not file.content_type or not file.content_type.startswith("image/"):
        raise HTTPException(
            status_code=status.HTTP_400_BAD_REQUEST,
            detail="Tập tin tải lên phải là hình ảnh hợp lệ (jpg, png, webp)."
        )

    try:
        contents = await file.read()
        if not contents or len(contents) == 0:
            raise HTTPException(
                status_code=status.HTTP_400_BAD_REQUEST,
                detail="Tập tin hình ảnh tải lên không có dữ liệu (rỗng)."
            )
        if len(contents) > MAX_IMAGE_SIZE_BYTES:
            raise HTTPException(
                status_code=status.HTTP_400_BAD_REQUEST,
                detail="Kích thước ảnh tải lên vượt quá giới hạn tối đa 10 MB."
            )
        pil_image = Image.open(io.BytesIO(contents)).convert("RGB")
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(
            status_code=status.HTTP_400_BAD_REQUEST,
            detail=f"Không thể đọc file hình ảnh: {str(e)}"
        )

    rules_data = load_rules_data()
    threshold = confidence_threshold if confidence_threshold is not None else rules_data.get("confidence_threshold", DEFAULT_THRESHOLD)

    try:
        pred_result = model_manager.predict(pil_image, model_id=resolved_model, use_detection_crop=use_detection_crop)
    except ValueError as ve:
        raise HTTPException(
            status_code=status.HTTP_400_BAD_REQUEST,
            detail=str(ve)
        )
    except Exception as e:
        raise HTTPException(
            status_code=status.HTTP_500_INTERNAL_SERVER_ERROR,
            detail=f"Lỗi trong quá trình suy luận mô hình '{resolved_model}': {str(e)}"
        )

    top_pred_data = pred_result.get("top_prediction")
    top_pred = WastePrediction(**top_pred_data) if top_pred_data else None

    is_ood = False
    if top_pred is None or top_pred.confidence < threshold:
        is_ood = True

    rule_info = None
    if top_pred and not is_ood:
        candidate_rule = rules_data.get("rules", {}).get(top_pred.label.lower())
        if candidate_rule is not None and candidate_rule.get("is_active", True) is False:
            is_ood = True
        else:
            rule_info = candidate_rule

    top_label = top_pred.label if top_pred else "unknown"
    top_conf = top_pred.confidence if top_pred else 0.0

    record_scan_stat(top_label, top_conf, is_ood, pred_result["inference_time_ms"], resolved_model)

    predictions_dto = [WastePrediction(**p) for p in pred_result["predictions"]]
    all_probs_dto = [WastePrediction(**p) for p in pred_result["all_probabilities"]]
    detected_objs_dto = [DetectedObjectItem(**o) for o in pred_result.get("detected_objects", [])]

    return AiScanResponse(
        success=True,
        is_out_of_distribution=is_ood,
        confidence_threshold=round(threshold, 2),
        model_used=pred_result["model_id"],
        model_name=pred_result["model_name"],
        model_family=pred_result["model_family"],
        image_width=pred_result.get("image_width", pil_image.width),
        image_height=pred_result.get("image_height", pil_image.height),
        top_prediction=top_pred,
        predictions=predictions_dto,
        all_probabilities=all_probs_dto,
        detected_count=pred_result.get("detected_count", len(detected_objs_dto)),
        category_summary=pred_result.get("category_summary", {}),
        detected_objects=detected_objs_dto,
        sorting_rule=rule_info,
        pipeline=pred_result.get("pipeline", "yolo26_unified_two_stage"),
        cropped_bbox=pred_result.get("cropped_bbox"),
        inference_time_ms=pred_result["inference_time_ms"]
    )


@app.post("/api/v1/detect", response_model=WasteDetectionResponse, tags=["3. Waste Classification"])
async def detect_waste_objects(
    file: UploadFile = File(..., description="Tập tin hình ảnh rác cần khoanh vùng và nhận diện (jpg, png, webp)"),
    confidence_threshold: float = Form(0.20, description="Ngưỡng tin cậy phát hiện vật thể (Mặc định 0.20)")
):
    """
    Nhận diện và định vị từng món rác thải bằng Unified YOLO26 Two-Stage Object Detection (NMS-Free):
    - Tự động vẽ Bounding Box ôm sát từng chai, lon, hộp, giấy.
    - Loại bỏ phông nền gây nhiễu và đếm số lượng từng loại rác trong ảnh.
    """
    if not file.content_type or not file.content_type.startswith("image/"):
        raise HTTPException(
            status_code=status.HTTP_400_BAD_REQUEST,
            detail="Tập tin tải lên phải là hình ảnh hợp lệ (jpg, png, webp)."
        )

    try:
        contents = await file.read()
        if not contents or len(contents) == 0:
            raise HTTPException(
                status_code=status.HTTP_400_BAD_REQUEST,
                detail="Tập tin hình ảnh tải lên không có dữ liệu (rỗng)."
            )
        if len(contents) > MAX_IMAGE_SIZE_BYTES:
            raise HTTPException(
                status_code=status.HTTP_400_BAD_REQUEST,
                detail="Kích thước ảnh tải lên vượt quá giới hạn tối đa 10 MB."
            )
        pil_image = Image.open(io.BytesIO(contents)).convert("RGB")
    except Exception as e:
        raise HTTPException(
            status_code=status.HTTP_400_BAD_REQUEST,
            detail=f"Không thể đọc file hình ảnh: {str(e)}"
        )

    try:
        result = model_manager.detect_objects(pil_image, conf_threshold=confidence_threshold)
        return WasteDetectionResponse(**result)
    except Exception as e:
        raise HTTPException(
            status_code=status.HTTP_500_INTERNAL_SERVER_ERROR,
            detail=f"Lỗi trong quá trình nhận diện Object Detection: {str(e)}"
        )


@app.post("/api/v1/classify/batch", response_model=BatchScanResponse, tags=["3. Waste Classification"])
async def classify_waste_batch(
    files: List[UploadFile] = File(..., description="Danh sách các file ảnh cần phân loại"),
    model: str = Form("yolo26n_cls", description="Mô hình AI sử dụng (mặc định yolo26n_cls)"),
    confidence_threshold: Optional[float] = Form(None, description="Ngưỡng tin cậy OOD")
):
    """Phân loại rác theo lô nhiều ảnh (Batch Classification) để kiểm thử hiệu năng và độ chính xác"""
    if not files:
        raise HTTPException(status_code=400, detail="Cần cung cấp ít nhất một file ảnh.")

    try:
        resolved_model = model_manager.resolve_model_id(model)
    except ValueError as ve:
        raise HTTPException(
            status_code=status.HTTP_400_BAD_REQUEST,
            detail=str(ve)
        )

    rules_data = load_rules_data()
    threshold = confidence_threshold if confidence_threshold is not None else rules_data.get("confidence_threshold", DEFAULT_THRESHOLD)

    results = []
    total_start_time = time.perf_counter()

    for f in files:
        try:
            content = await f.read()
            img = Image.open(io.BytesIO(content)).convert("RGB")
            pred_data = model_manager.predict(img, model_id=resolved_model)
            top_p = pred_data.get("top_prediction")
            top_pred_dto = WastePrediction(**top_p) if top_p else None
            is_ood = top_pred_dto is None or top_pred_dto.confidence < threshold

            results.append(BatchScanItem(
                filename=f.filename,
                success=True,
                is_out_of_distribution=is_ood,
                top_prediction=top_pred_dto,
                inference_time_ms=pred_data["inference_time_ms"]
            ))
        except Exception:
            results.append(BatchScanItem(
                filename=f.filename,
                success=False,
                is_out_of_distribution=True,
                top_prediction=None,
                inference_time_ms=0.0
            ))

    total_time_ms = round((time.perf_counter() - total_start_time) * 1000, 2)
    avg_time_ms = round(total_time_ms / len(files), 2) if files else 0.0

    return BatchScanResponse(
        success=True,
        total_files=len(files),
        model_used=resolved_model,
        total_inference_time_ms=total_time_ms,
        avg_inference_time_ms=avg_time_ms,
        results=results
    )


@app.get("/api/v1/samples", tags=["4. Testing Data & Samples"])
def get_sample_images_list():
    """Liệt kê danh sách các ảnh mẫu trong tập test theo từng danh mục rác kèm đường dẫn tải về"""
    samples_by_category: Dict[str, List[Dict[str, Any]]] = {}

    if SAMPLES_DIR.exists():
        for cat_dir in sorted(SAMPLES_DIR.iterdir()):
            if cat_dir.is_dir():
                cat_name = cat_dir.name
                imgs = sorted(list(cat_dir.glob("*.jpg")) + list(cat_dir.glob("*.png")))
                samples_by_category[cat_name] = []
                for img in imgs[:5]:
                    samples_by_category[cat_name].append({
                        "category": cat_name,
                        "filename": img.name,
                        "file_size_bytes": img.stat().st_size,
                        "download_url": f"/api/v1/samples/{cat_name}/{img.name}"
                    })

    total_samples = sum(len(v) for v in samples_by_category.values())
    return {
        "total_samples": total_samples,
        "categories": list(samples_by_category.keys()),
        "samples": samples_by_category
    }


@app.get("/api/v1/samples/{category}/{filename}", tags=["4. Testing Data & Samples"])
def download_sample_image(category: str, filename: str):
    """Xem hoặc tải về file ảnh mẫu cụ thể để dùng trong Postman test case"""
    file_path = SAMPLES_DIR / category / filename
    if not file_path.exists() or not file_path.is_file():
        raise HTTPException(status_code=404, detail="Không tìm thấy file ảnh mẫu")
    return FileResponse(path=str(file_path), media_type="image/jpeg", filename=filename)


@app.get("/api/v1/rules", tags=["5. Rules & Knowledge Base"])
def get_all_rules():
    """Tra cứu toàn bộ cơ sở tri thức quy tắc phân loại rác tĩnh (thùng rác, các bước xử lý)"""
    return load_rules_data()


@app.put("/api/v1/rules", tags=["5. Rules & Knowledge Base"])
def update_rules(req: RuleUpdateRequest):
    """Cập nhật ngưỡng tin cậy OOD hoặc cập nhật hướng dẫn phân loại cho danh mục rác"""
    data = load_rules_data()

    if req.confidence_threshold is not None:
        data["confidence_threshold"] = req.confidence_threshold

    if req.category:
        rules_map = data.setdefault("rules", {})
        cat_key = req.category.strip().lower()
        normalized_instructions = None
        if req.instructions is not None:
            if isinstance(req.instructions, str):
                normalized_instructions = [
                    segment.strip()
                    for chunk in req.instructions.replace("\r\n", "\n").split("|")
                    for segment in chunk.split("\n")
                    if segment.strip()
                ]
            else:
                normalized_instructions = [str(x).strip() for x in req.instructions if str(x).strip()]

        target_rule = rules_map.get(cat_key)
        if target_rule is None:
            target_rule = {
                "display_name": req.title or cat_key,
                "bin_color_name": req.bin_color_name or "Cam",
                "instructions": normalized_instructions or ["Phân loại đúng quy chuẩn EcoLink."],
                "handling_action": req.handling_action or "Bàn giao cho đối tác thu mua EcoLink.",
                "hazard_warning": req.hazard_warning or "",
                "is_active": True if req.is_active is None else req.is_active,
            }
            rules_map[cat_key] = target_rule
        else:
            if req.bin_color_name:
                target_rule["bin_color_name"] = req.bin_color_name
            if normalized_instructions:
                target_rule["instructions"] = normalized_instructions
            if req.title:
                target_rule["display_name"] = req.title
            if req.handling_action:
                target_rule["handling_action"] = req.handling_action
            if req.hazard_warning is not None:
                target_rule["hazard_warning"] = req.hazard_warning
            if req.is_active is not None:
                target_rule["is_active"] = req.is_active

    save_rules_data(data)
    return {
        "success": True,
        "message": "Cập nhật quy tắc phân loại thành công",
        "confidence_threshold": data.get("confidence_threshold", DEFAULT_THRESHOLD)
    }


@app.post("/api/v1/feedback", tags=["6. Feedback & Retrain Loop"])
def submit_misclassification_feedback(req: FeedbackCreateRequest):
    """Báo cáo kết quả AI nhận diện sai để người quản trị kiểm chứng và đưa vào tập dữ liệu retrain"""
    items = load_feedback_data()
    new_item = {
        "id": len(items) + 1,
        "predicted_label": req.predicted_label,
        "user_reported_label": req.user_reported_label,
        "confidence_score": req.confidence_score,
        "note": req.note or "",
        "image_url": req.image_url or "",
        "status": "pending_verification",
        "created_at": time.strftime("%Y-%m-%d %H:%M:%S")
    }
    items.insert(0, new_item)
    save_feedback_data(items[:200])

    return {
        "success": True,
        "message": "Ghi nhận phản hồi thành công! Dữ liệu đã được lưu trữ cho vòng lặp huấn luyện lại.",
        "feedback": new_item
    }


@app.get("/api/v1/feedback", tags=["6. Feedback & Retrain Loop"])
def get_all_feedback_logs():
    """Lấy danh sách các phản hồi báo sai từ người dùng"""
    return {
        "total": len(load_feedback_data()),
        "feedback_logs": load_feedback_data()
    }


@app.post("/api/v1/datasets/curate", tags=["6. Feedback & Retrain Loop"])
def curate_dataset_version(req: DatasetCurateRequest):
    """Tiếp nhận phiên bản tập dữ liệu chuẩn hóa Train/Val/Test từ Core Backend và kiểm định chống rò rỉ SHA-256."""
    if req.train_ratio + req.val_ratio + req.test_ratio != 100:
        raise HTTPException(
            status_code=status.HTTP_400_BAD_REQUEST,
            detail="Tổng tỷ lệ train_ratio + val_ratio + test_ratio phải bằng 100."
        )

    split_hashes: Dict[str, set] = {"train": set(), "val": set(), "test": set()}
    split_counts: Dict[str, int] = {"train": 0, "val": 0, "test": 0}
    normalized_items: List[Dict[str, Any]] = []

    for item in req.items:
        sp = "val" if item.split in ("val", "validation") else item.split
        split_hashes[sp].add(item.image_sha256.lower())
        split_counts[sp] += 1
        normalized_items.append({
            "item_id": item.item_id,
            "image_url": item.image_url,
            "image_sha256": item.image_sha256.lower(),
            "split": sp,
            "category_code": item.category_code,
            "annotations": [a.model_dump() for a in item.annotations]
        })

    # Kiểm định Zero Data Leakage (BR-CLS-07): tuyệt đối không trùng SHA-256 giữa train và test/val
    leakage_train_test = split_hashes["train"] & split_hashes["test"]
    leakage_train_val = split_hashes["train"] & split_hashes["val"]
    if leakage_train_test or leakage_train_val:
        raise HTTPException(
            status_code=status.HTTP_400_BAD_REQUEST,
            detail="Phát hiện rò rỉ dữ liệu (trùng image_sha256 giữa tập Train và Validation/Test)."
        )

    safe_code = "".join(c for c in req.version_code if c.isalnum() or c in ("v", ".", "-", "_"))
    target_dir = DATA_DIR / "curated_datasets" / (safe_code or "latest")
    target_dir.mkdir(parents=True, exist_ok=True)
    manifest_path = target_dir / "manifest.json"
    with open(manifest_path, "w", encoding="utf-8") as f:
        json.dump({
            "version_code": req.version_code,
            "version_name": req.version_name,
            "ratios": {
                "train": req.train_ratio,
                "val": req.val_ratio,
                "test": req.test_ratio
            },
            "counts": split_counts,
            "created_at": time.strftime("%Y-%m-%d %H:%M:%S"),
            "classes": CLASS_NAMES,
            "items": normalized_items
        }, f, ensure_ascii=False, indent=2)

    return {
        "success": True,
        "version_code": req.version_code,
        "manifest_path": str(manifest_path),
        "total_samples": len(normalized_items),
        "train_count": split_counts["train"],
        "val_count": split_counts["val"],
        "test_count": split_counts["test"],
        "leakage_detected": False
    }


@app.post("/api/v1/models/reload", tags=["2. AI Model Governance & Monitoring"])
def reload_ai_models():
    """Nạp nóng lại trọng số mô hình trong thư mục models/ sau quá trình huấn luyện lại."""
    return model_manager.reload_models()


@app.get("/api/v1/stats", tags=["7. Analytics & Stats"])
def get_inference_stats():
    """Xem thống kê sử dụng AI: tổng lượt quét, phân bổ danh mục rác, tỷ lệ OOD và lịch sử gần nhất"""
    stats = {
        "total_scans": 0,
        "categories": {},
        "ood_count": 0,
        "avg_latency_ms": 0.0,
        "recent": []
    }
    if STATS_FILE.exists():
        try:
            with open(STATS_FILE, "r", encoding="utf-8") as f:
                stats = json.load(f)
        except Exception:
            pass

    ood_rate = round((stats["ood_count"] / stats["total_scans"] * 100), 1) if stats["total_scans"] > 0 else 0.0
    return {
        **stats,
        "ood_rate_percent": ood_rate,
        "active_models_count": len([m for m in model_manager.list_available_models() if m["is_ready"]])
    }


if __name__ == "__main__":
    import uvicorn
    uvicorn.run("app:app", host="0.0.0.0", port=8000, reload=False)
