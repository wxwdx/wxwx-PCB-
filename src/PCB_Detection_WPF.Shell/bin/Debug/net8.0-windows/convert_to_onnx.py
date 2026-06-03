
import sys
from ultralytics import YOLO

model = YOLO(sys.argv[1])
model.export(format='onnx', opset=12)
