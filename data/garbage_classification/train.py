from ultralytics import YOLO
from ultralytics.data.split import split_classify_dataset

if __name__ == "__main__":
    data = split_classify_dataset(r"G:\intelligent-waste-sorting-trading\data\garbage_classification", train_ratio=0.8)

    model = YOLO("yolo26s-cls.pt")
    model.train(data=data, epochs=30, imgsz=224, batch=32)