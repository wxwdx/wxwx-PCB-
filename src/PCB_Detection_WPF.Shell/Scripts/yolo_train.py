import sys
import os
import json

try:
    from ultralytics import YOLO
except ImportError:
    print(json.dumps({"type": "error", "message": "请先安装ultralytics: pip install ultralytics"}))
    sys.exit(1)


def _normalize_model_type(model_type):
    if not model_type:
        return "yolov8n"
    key = str(model_type).strip()
    aliases = {
        "yolov8": "yolov8n", "YOLOv8": "yolov8n", "YOLOV8": "yolov8n",
        "yolov11": "yolo11n", "YOLOv11": "yolo11n", "yolo11": "yolo11n",
        "faster r-cnn": "yolov8n", "Faster R-CNN": "yolov8n", "ssd": "yolov8n", "SSD": "yolov8n",
    }
    if key in aliases:
        return aliases[key]
    if key.lower().endswith(".pt"):
        key = key[:-3]
    return key


def _find_latest_last_pt(output_path, train_name_prefix):
    """Ultralytics 可能写入 train_yolov8n-2、-3 等目录，而非仅 train_yolov8n。"""
    if not os.path.isdir(output_path):
        return None
    candidates = []
    for name in os.listdir(output_path):
        path = os.path.join(output_path, name)
        if not os.path.isdir(path):
            continue
        if not (name == train_name_prefix or name.startswith(train_name_prefix + "-")):
            continue
        lp = os.path.join(path, "weights", "last.pt")
        if os.path.isfile(lp):
            candidates.append((os.path.getmtime(lp), lp))
    if not candidates:
        return None
    candidates.sort(key=lambda x: -x[0])
    return candidates[0][1]


def train_yolo(dataset_path, output_path, epochs=50, lr=0.001, batch=16, model_type="yolov8n", resume=False):
    try:
        model_type = _normalize_model_type(model_type)
        train_name = f"train_{model_type}"
        canonical_last = os.path.join(output_path, train_name, "weights", "last.pt")

        if resume:
            last_pt = canonical_last if os.path.isfile(canonical_last) else _find_latest_last_pt(output_path, train_name)
            if not last_pt or not os.path.isfile(last_pt):
                print(json.dumps({"type": "error", "message": f"无法继续: 未找到检查点（已查 {canonical_last} 及 {train_name}-*）"}))
                sys.exit(1)
            print(json.dumps({"type": "info", "message": f"从检查点恢复训练: {last_pt}"}))
            sys.stdout.flush()
            model = YOLO(last_pt)
            results = model.train(resume=True)
        else:
            model_filename = f"{model_type}.pt"
            local_model_paths = [
                model_filename,
                os.path.join(os.path.dirname(__file__), "models", model_filename),
                os.path.join(os.path.dirname(__file__), "..", model_filename),
                os.path.join(output_path, model_filename),
                os.path.join(os.path.expanduser("~/.cache/ultralytics"), model_filename),
            ]

            model_path = None
            for path in local_model_paths:
                if os.path.exists(path):
                    model_path = path
                    print(json.dumps({"type": "info", "message": f"使用本地模型: {path}"}))
                    sys.stdout.flush()
                    break

            if model_path is None:
                print(json.dumps({"type": "warning", "message": f"未找到本地模型 {model_filename}，将尝试从网络下载"}))
                sys.stdout.flush()
                model_path = model_filename

            model = YOLO(model_path)

            data_yaml = os.path.join(dataset_path, "data.yaml")
            if not os.path.exists(data_yaml):
                print(json.dumps({"type": "error", "message": f"数据集配置文件不存在: {data_yaml}"}))
                return

            results = model.train(
                data=data_yaml,
                epochs=epochs,
                lr0=lr,
                batch=batch,
                project=output_path,
                name=train_name,
                verbose=True,
            )

        metrics = results.results_dict if hasattr(results, "results_dict") else {}

        def pick(*keys):
            for k in keys:
                if k in metrics and metrics[k] is not None:
                    try:
                        return float(metrics[k])
                    except (TypeError, ValueError):
                        pass
            return 0.0

        map50 = pick("metrics/mAP50(B)", "metrics/mAP50", "mAP50(B)")
        map5095 = pick("metrics/mAP50-95(B)", "metrics/mAP50-95", "mAP50-95(B)")
        precision = pick("metrics/precision(B)", "metrics/precision")
        recall = pick("metrics/recall(B)", "metrics/recall")
        loss = pick("train/box_loss", "train/loss")

        payload = {
            "type": "complete",
            "message": "训练完成",
            "metrics": {
                "mAP50": map50,
                "mAP50_95": map5095,
                "precision": precision,
                "recall": recall,
                "loss": loss,
            },
            "model_path": os.path.join(output_path, train_name, "weights", "best.pt"),
        }
        print(json.dumps(payload))
        sys.stdout.flush()

    except Exception as e:
        print(json.dumps({"type": "error", "message": str(e)}))
        sys.stdout.flush()


if __name__ == "__main__":
    if len(sys.argv) < 3:
        print(json.dumps({"type": "error", "message": "参数不足: dataset_path output_path [epochs] [lr] [batch] [model_type] [resume_0_or_1]"}))
        sys.exit(1)

    dataset_path = sys.argv[1]
    output_path = sys.argv[2]
    epochs = int(sys.argv[3]) if len(sys.argv) > 3 else 50
    lr = float(sys.argv[4]) if len(sys.argv) > 4 else 0.001
    batch = int(sys.argv[5]) if len(sys.argv) > 5 else 16
    model_type = sys.argv[6] if len(sys.argv) > 6 else "yolov8n"
    resume = len(sys.argv) > 7 and str(sys.argv[7]).strip() in ("1", "true", "True", "yes")

    train_yolo(dataset_path, output_path, epochs, lr, batch, model_type, resume)
