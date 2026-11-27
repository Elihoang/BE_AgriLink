# ================================================================
# AGRILINK - TRAIN MODEL NHAN DIEN BENH CAY CA PHE
# Export ra ONNX de nhung vao C# (khong can Python server)
#
# HUONG DAN:
# 1. Mo Google Colab: https://colab.research.google.com
# 2. Runtime -> Change runtime type -> GPU (Tesla T4)
# 3. Copy tung CELL vao Colab va chay
# ================================================================

# ================================================================
# CELL 1: Cai dat thu vien
# ================================================================
# !pip install torch torchvision pillow kaggle

# ================================================================
# CELL 2: Mount Google Drive (de luu model)
# ================================================================
from google.colab import drive
drive.mount('/content/drive')

# ================================================================
# CELL 3: Tai dataset tu Kaggle
# ================================================================
# B1: Vao https://www.kaggle.com/settings -> API -> Create New Token
# B2: Tai file kaggle.json ve may
# B3: Upload file kaggle.json len Colab

from google.colab import files
print("Upload file kaggle.json:")
files.upload()  # chon file kaggle.json vua tai

import os
os.makedirs('/root/.config/kaggle', exist_ok=True)
os.rename('kaggle.json', '/root/.config/kaggle/kaggle.json')
os.chmod('/root/.config/kaggle/kaggle.json', 0o600)

# Tai Coffee Disease dataset (chuyen ca phe)
os.system('kaggle datasets download -d alvarole/coffee-leaves-disease -p /content/raw_data --unzip')
print("Tai xong!")

# ================================================================
# CELL 4: Kiem tra va to chuc dataset
# ================================================================
import os

# Xem cau truc thu muc vua tai
for root, dirs, files_list in os.walk('/content/raw_data'):
    level = root.replace('/content/raw_data', '').count(os.sep)
    indent = ' ' * 2 * level
    print(f'{indent}{os.path.basename(root)}/')
    if level < 2:
        subindent = ' ' * 2 * (level + 1)
        for file in files_list[:3]:
            print(f'{subindent}{file}')

# ================================================================
# CELL 5: Chuan bi dataset (chia train/val)
# ================================================================
import os, shutil, random
from pathlib import Path

# === CHINH SUA BIEN NAY THEO CAU TRUC DATASET BAN TAI VE ===
RAW_DIR    = '/content/raw_data'       # thu muc chua anh goc
OUTPUT_DIR = '/content/dataset'        # thu muc output
VAL_RATIO  = 0.2                       # 20% dung de validate

def prepare_dataset(raw_dir, output_dir, val_ratio=0.2):
    """
    Chuan bi dataset theo cau truc ImageFolder cua PyTorch:
    dataset/train/class_name/*.jpg
    dataset/val/class_name/*.jpg
    """
    raw_path = Path(raw_dir)
    out_path = Path(output_dir)

    # Tim tat ca cac class (thu muc con)
    classes = [d for d in raw_path.iterdir() if d.is_dir()]
    print(f"Tim thay {len(classes)} loai benh: {[c.name for c in classes]}")

    for cls_dir in classes:
        images = list(cls_dir.glob('*.jpg')) + list(cls_dir.glob('*.jpeg')) + list(cls_dir.glob('*.png'))
        random.shuffle(images)

        split = int(len(images) * (1 - val_ratio))
        train_imgs = images[:split]
        val_imgs   = images[split:]

        # Copy vao train/
        train_cls = out_path / 'train' / cls_dir.name
        train_cls.mkdir(parents=True, exist_ok=True)
        for img in train_imgs:
            shutil.copy(img, train_cls / img.name)

        # Copy vao val/
        val_cls = out_path / 'val' / cls_dir.name
        val_cls.mkdir(parents=True, exist_ok=True)
        for img in val_imgs:
            shutil.copy(img, val_cls / img.name)

        print(f"  {cls_dir.name}: {len(train_imgs)} train | {len(val_imgs)} val")

prepare_dataset(RAW_DIR, OUTPUT_DIR, VAL_RATIO)
print("\nChuan bi dataset xong!")

# ================================================================
# CELL 6: Import va cau hinh
# ================================================================
import torch
import torch.nn as nn
import torch.optim as optim
from torchvision import datasets, transforms, models
from torch.utils.data import DataLoader
import json, os

DATA_DIR    = '/content/dataset'
SAVE_DIR    = '/content/drive/MyDrive/AgriLink_AI'   # Luu vao Drive
NUM_EPOCHS  = 25
BATCH_SIZE  = 32
LR          = 0.001
DEVICE      = torch.device('cuda' if torch.cuda.is_available() else 'cpu')

os.makedirs(SAVE_DIR, exist_ok=True)
print(f"Su dung thiet bi: {DEVICE}")
if torch.cuda.is_available():
    print(f"GPU: {torch.cuda.get_device_name(0)}")

# ================================================================
# CELL 7: Load dataset
# ================================================================
train_transform = transforms.Compose([
    transforms.Resize((224, 224)),
    transforms.RandomHorizontalFlip(),
    transforms.RandomVerticalFlip(p=0.2),
    transforms.RandomRotation(20),
    transforms.ColorJitter(brightness=0.3, contrast=0.3, saturation=0.2),
    transforms.RandomGrayscale(p=0.05),
    transforms.ToTensor(),
    transforms.Normalize([0.485, 0.456, 0.406], [0.229, 0.224, 0.225])
])

val_transform = transforms.Compose([
    transforms.Resize((224, 224)),
    transforms.ToTensor(),
    transforms.Normalize([0.485, 0.456, 0.406], [0.229, 0.224, 0.225])
])

train_dataset = datasets.ImageFolder(os.path.join(DATA_DIR, 'train'), train_transform)
val_dataset   = datasets.ImageFolder(os.path.join(DATA_DIR, 'val'),   val_transform)
train_loader  = DataLoader(train_dataset, batch_size=BATCH_SIZE, shuffle=True,  num_workers=2)
val_loader    = DataLoader(val_dataset,   batch_size=BATCH_SIZE, shuffle=False, num_workers=2)

CLASS_NAMES = train_dataset.classes
NUM_CLASSES = len(CLASS_NAMES)

print(f"Cac loai benh ({NUM_CLASSES}): {CLASS_NAMES}")
print(f"So anh train: {len(train_dataset)} | So anh val: {len(val_dataset)}")

# Luu class_names.json
with open(f'{SAVE_DIR}/class_names.json', 'w', encoding='utf-8') as f:
    json.dump(CLASS_NAMES, f, ensure_ascii=False, indent=2)
print("Luu class_names.json xong!")

# ================================================================
# CELL 8: Tao model (ResNet50 Transfer Learning)
# ================================================================
# Dung ResNet50 (tot hon ResNet18 cua Roboflow)
model = models.resnet50(weights=models.ResNet50_Weights.IMAGENET1K_V1)

# Dong bang tat ca layer cu - chi train layer cuoi
for param in model.parameters():
    param.requires_grad = False

# Thay fully connected layer cuoi
model.fc = nn.Sequential(
    nn.Linear(2048, 512),
    nn.BatchNorm1d(512),
    nn.ReLU(),
    nn.Dropout(0.4),
    nn.Linear(512, NUM_CLASSES)
)

model = model.to(DEVICE)
print("Tao model xong!")
print(f"So tham so co the train: {sum(p.numel() for p in model.parameters() if p.requires_grad):,}")

# ================================================================
# CELL 9: Train - Phase 1: Chi train layer cuoi (10 epochs)
# ================================================================
criterion = nn.CrossEntropyLoss()
optimizer = optim.Adam(model.fc.parameters(), lr=LR, weight_decay=1e-4)
scheduler = optim.lr_scheduler.StepLR(optimizer, step_size=5, gamma=0.5)

best_val_acc = 0.0
history = []

print("=== PHASE 1: Train layer cuoi ===")
for epoch in range(10):
    # --- Train ---
    model.train()
    train_loss, train_correct = 0.0, 0
    for images, labels in train_loader:
        images, labels = images.to(DEVICE), labels.to(DEVICE)
        optimizer.zero_grad()
        outputs = model(images)
        loss    = criterion(outputs, labels)
        loss.backward()
        optimizer.step()
        train_loss    += loss.item() * images.size(0)
        train_correct += (outputs.argmax(1) == labels).sum().item()

    # --- Validate ---
    model.eval()
    val_correct = 0
    with torch.no_grad():
        for images, labels in val_loader:
            images, labels = images.to(DEVICE), labels.to(DEVICE)
            val_correct += (model(images).argmax(1) == labels).sum().item()

    train_acc = train_correct / len(train_dataset) * 100
    val_acc   = val_correct   / len(val_dataset)   * 100
    scheduler.step()

    history.append({'epoch': epoch+1, 'train_acc': train_acc, 'val_acc': val_acc})
    print(f"Epoch [{epoch+1:2d}/10]  Train: {train_acc:.1f}%  Val: {val_acc:.1f}%")

    if val_acc > best_val_acc:
        best_val_acc = val_acc
        torch.save(model.state_dict(), f'{SAVE_DIR}/best_model.pt')
        print(f"  --> Luu model: Val={val_acc:.1f}%")

# ================================================================
# CELL 10: Train - Phase 2: Fine-tune toan bo model (15 epochs)
# ================================================================
print("\n=== PHASE 2: Fine-tune toan bo model ===")

# Mo khoa tat ca layer de fine-tune
for param in model.parameters():
    param.requires_grad = True

# Learning rate nho hon khi fine-tune
optimizer2 = optim.Adam(model.parameters(), lr=LR * 0.1, weight_decay=1e-4)
scheduler2 = optim.lr_scheduler.CosineAnnealingLR(optimizer2, T_max=15)

for epoch in range(15):
    model.train()
    train_correct = 0
    for images, labels in train_loader:
        images, labels = images.to(DEVICE), labels.to(DEVICE)
        optimizer2.zero_grad()
        outputs = model(images)
        loss    = criterion(outputs, labels)
        loss.backward()
        optimizer2.step()
        train_correct += (outputs.argmax(1) == labels).sum().item()

    model.eval()
    val_correct = 0
    with torch.no_grad():
        for images, labels in val_loader:
            images, labels = images.to(DEVICE), labels.to(DEVICE)
            val_correct += (model(images).argmax(1) == labels).sum().item()

    train_acc = train_correct / len(train_dataset) * 100
    val_acc   = val_correct   / len(val_dataset)   * 100
    scheduler2.step()

    print(f"Epoch [{epoch+1:2d}/15]  Train: {train_acc:.1f}%  Val: {val_acc:.1f}%")

    if val_acc > best_val_acc:
        best_val_acc = val_acc
        torch.save(model.state_dict(), f'{SAVE_DIR}/best_model.pt')
        print(f"  --> Luu model tot nhat: Val={val_acc:.1f}%")

print(f"\nXONG! Do chinh xac tot nhat: {best_val_acc:.1f}%")

# ================================================================
# CELL 11: EXPORT RA FILE .ONNX (QUAN TRONG NHAT)
# ================================================================
# Load lai model tot nhat
model.load_state_dict(torch.load(f'{SAVE_DIR}/best_model.pt', map_location=DEVICE))
model.eval()

# Tao dummy input de export
dummy_input = torch.randn(1, 3, 224, 224).to(DEVICE)

# Export ra ONNX
onnx_path = f'{SAVE_DIR}/coffee_disease.onnx'
torch.onnx.export(
    model,
    dummy_input,
    onnx_path,
    export_params=True,
    opset_version=17,
    do_constant_folding=True,
    input_names=['input'],
    output_names=['output'],
    dynamic_axes={
        'input':  {0: 'batch_size'},
        'output': {0: 'batch_size'}
    }
)

print(f"Export ONNX thanh cong: {onnx_path}")
print(f"Kich thuoc file: {os.path.getsize(onnx_path) / 1024 / 1024:.1f} MB")

# ================================================================
# CELL 12: Xac minh file ONNX hop le
# ================================================================
import onnx
onnx_model = onnx.load(onnx_path)
onnx.checker.check_model(onnx_model)
print("File ONNX hop le!")

# ================================================================
# CELL 13: TAI VE MAY TINH
# ================================================================
from google.colab import files

# File da duoc luu vao Google Drive roi
# Nhung ban co the tai thang tu Colab:
files.download(onnx_path)
files.download(f'{SAVE_DIR}/class_names.json')

print("\nTai xong 2 file:")
print(f"  1. coffee_disease.onnx  --> copy vao AgriLink_DH.Api/AI/Models/")
print(f"  2. class_names.json     --> copy vao AgriLink_DH.Api/AI/Models/")

# ================================================================
# CELL 14: (TUY CHON) Kiem tra model voi 1 anh thu
# ================================================================
import onnxruntime as ort
import numpy as np
from PIL import Image

# !pip install onnxruntime pillow

def preprocess_image(image_path):
    """Tien xu ly anh dau vao cho model"""
    img = Image.open(image_path).convert('RGB')
    img = img.resize((224, 224))
    img_array = np.array(img).astype(np.float32) / 255.0
    # Normalize theo ImageNet
    mean = np.array([0.485, 0.456, 0.406])
    std  = np.array([0.229, 0.224, 0.225])
    img_array = (img_array - mean) / std
    # HWC -> CHW -> NCHW
    img_array = img_array.transpose(2, 0, 1)[np.newaxis, ...]
    return img_array.astype(np.float32)

def softmax(x):
    e_x = np.exp(x - np.max(x))
    return e_x / e_x.sum()

# Test voi mot anh bat ky
# Thay duong dan nay bang anh cua ban
TEST_IMAGE = '/content/raw_data/ri_sat/anh_thu.jpg'

if os.path.exists(TEST_IMAGE):
    session   = ort.InferenceSession(onnx_path)
    input_arr = preprocess_image(TEST_IMAGE)
    outputs   = session.run(['output'], {'input': input_arr})
    probs     = softmax(outputs[0][0])
    top_idx   = probs.argmax()

    print(f"\nKet qua du doan:")
    print(f"  Benh: {CLASS_NAMES[top_idx]}")
    print(f"  Do tin cay: {probs[top_idx]*100:.1f}%")
    print(f"\nTop 3 du doan:")
    top3_idx = probs.argsort()[::-1][:3]
    for i in top3_idx:
        print(f"  {CLASS_NAMES[i]}: {probs[i]*100:.1f}%")
