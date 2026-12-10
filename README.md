# Snowball Chaos

Cross-platform AR Christmas interactive livestream game for **TikTok (9:16)** & **Twitch (16:9)**.
Developed on **Apple Silicon Mac (MPS)** and deployed on **Windows + RTX 5080 (CUDA / TensorRT + Spout2 + OBS NVENC)**.

## Architecture

- **`motion/` (Python Motion Capture & Event Tools)**
  - `pose_sender.py`: Async frame grabber (drops stale frames) + `YOLO11-Pose` (`mps` / `cuda:0` / TensorRT `.engine`) + 1€ Filter + Mirror L/R correction + Jump counter / Squat / Saber slash detection -> streams JSON over **UDP `127.0.0.1:5005`**.
  - `udp_monitor.py`: CLI monitor for UDP `5005` packets.
  - `test_events.py`: Local simulator for **UDP `127.0.0.1:5006`** danmaku/gift events (`snowball`, `gift`, `coal`, `blizzard`).
- **`unity/` (Unity `6000.7.0f1` URP)**
  - Main scene: `Assets/Scenes/SnowballChaos.unity` (can be rebuilt anytime via menu `Snowball Chaos -> Setup Main Scene`).
  - Dual-hand Candy Cane Lightsabers, flying 3D Snowballs / Gift Boxes / Black Coal, Frost screen freeze (`JUMP 3 TIMES TO THAW`), `Tab` live toggle between `9:16` and `16:9`.

---

## Quick Start (macOS Apple Silicon)

```bash
cd motion
python3 -m venv venv
./venv/bin/pip install -r requirements.txt

# List cameras (MacBook FaceTime vs iPhone Continuity Camera)
./venv/bin/python pose_sender.py --list-cameras

# Run pose capture (auto downloads yolo11s-pose.pt on first run)
./venv/bin/python pose_sender.py --camera 0 --model ./yolo11s-pose.pt --imgsz 640 --kpt-conf 0.15
```

Open `unity/` in **Unity `6000.7.0f1`**, open `Assets/Scenes/SnowballChaos.unity`, and press **Play**.

---

## Quick Start (Windows + RTX 5080 Migration)

1. Install **Python 3.11 / 3.12** and **Unity `6000.7.0f1`** via Unity Hub.
2. Set up Python with CUDA 12.8+ (for RTX 5080 Blackwell):
   ```powershell
   cd motion
   python -m venv venv
   .\venv\Scripts\activate
   pip install torch torchvision --index-url https://download.pytorch.org/whl/cu128
   pip install -r requirements.txt
   ```
3. *(Optional)* Export TensorRT `.engine` on the RTX 5080 for sub-2ms inference:
   ```powershell
   yolo export model=yolo11s-pose.pt format=engine half=True imgsz=640
   python pose_sender.py --camera 0 --model yolo11s-pose.engine --imgsz 640 --headless
   ```
4. Open `unity/` in Unity Hub (`6000.7.0f1`), open `Assets/Scenes/SnowballChaos.unity`, and press **Play**.
