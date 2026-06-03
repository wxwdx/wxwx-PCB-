import sys
import os
import urllib.request
import zipfile

def download_file(url, save_path):
    try:
        print(f"正在下载: {url}")
        urllib.request.urlretrieve(url, save_path)
        print(f"下载完成: {save_path}")
        return True
    except Exception as e:
        print(f"下载失败: {e}")
        return False

def main():
    model_type = "yolov8n"
    base_url = "https://github.com/ultralytics/assets/releases/download/v8.4.0"
    
    pt_path = f"{model_type}.pt"
    onnx_path = f"{model_type}.onnx"
    
    pt_url = f"{base_url}/{model_type}.pt"
    onnx_url = f"{base_url}/{model_type}.onnx"
    
    output_dir = os.path.join(os.path.dirname(__file__), "models")
    os.makedirs(output_dir, exist_ok=True)
    
    pt_save_path = os.path.join(output_dir, pt_path)
    onnx_save_path = os.path.join(output_dir, onnx_path)
    
    print("=" * 50)
    print("YOLO模型下载工具")
    print("=" * 50)
    
    print(f"\n模型类型: {model_type}")
    print(f"输出目录: {output_dir}")
    print("\n尝试下载ONNX模型...")
    
    if download_file(onnx_url, onnx_save_path):
        print("\n✓ ONNX模型下载成功!")
        print(f"模型已保存到: {onnx_save_path}")
    else:
        print("\n✗ ONNX模型下载失败")
        print("尝试下载PT模型...")
        
        if download_file(pt_url, pt_save_path):
            print("\n✓ PT模型下载成功!")
            print("需要将PT转换为ONNX格式...")
            
            try:
                from ultralytics import YOLO
                model = YOLO(pt_save_path)
                model.export(format='onnx', opset=12)
                print(f"✓ 转换成功! ONNX模型已保存到: {onnx_save_path}")
            except ImportError:
                print("✗ 需要安装ultralytics: pip install ultralytics")
            except Exception as e:
                print(f"✗ 转换失败: {e}")
        else:
            print("\n✗ 所有下载都失败了")
            print("\n请手动下载模型文件:")
            print(f"  PT模型: {pt_url}")
            print(f"  ONNX模型: {onnx_url}")
            print(f"\n下载后放到目录: {output_dir}")

if __name__ == "__main__":
    main()