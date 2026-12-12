# Snowball Chaos

Cross-platform AR Christmas interactive livestream game for **TikTok (9:16)** & **Twitch (16:9)**.
Developed on **Apple Silicon Mac (MPS)** and deployed on **Windows + RTX 5080 (CUDA / TensorRT + Spout2 + OBS NVENC)**.

## Architecture

1. **`motion/` (Python Motion Capture -> UDP `127.0.0.1:5005`)**
   - `pose_sender.py`: Async frame grabber (drops stale frames) + `YOLO11-Pose` (`mps` / `cuda:0` / TensorRT `.engine`) + 1€ Filter + Mirror L/R correction + Head-anchored Jump counter (zero arm-slash crosstalk) / Squat / Saber slash detection.
   - `udp_monitor.py`: CLI monitor for UDP `5005` packets.
   - `test_events.py`: CLI trigger for UDP `5006`.
2. **`unity/` (Unity `6000.7.0f1` URP)**
   - Main scene: `Assets/Scenes/SnowballChaos.unity` (can be rebuilt anytime via menu `Snowball Chaos -> Setup Main Scene`).
   - Dual-hand Candy Cane Lightsabers, flying 3D Snowballs / Gift Boxes / Black Coal, Frost screen freeze (`JUMP 3 TIMES TO THAW`), `Tab` live toggle between `9:16` and `16:9`.
3. **`danmaku/` (TikTok / Twitch / TikFinity Bridge -> UDP `127.0.0.1:5006`)**
   - `danmaku_bridge.py`: Multi-source event router supporting:
     - **TikTok Live** (`--tiktok @handle` via `TikTokLive`)
     - **Twitch Chat** (`--twitch channel` zero-token anonymous IRC over TLS)
     - **TikFinity / Streamer.bot HTTP Webhook & Browser Director Deck** (`http://127.0.0.1:8088/`)
   - `gift_rules.json`: Customizable keyword & gift-to-action rules (`snowball`, `gift`, `coal`, `blizzard`), per-user cooldowns, and rate limiting.

---

## Quick Start (macOS Apple Silicon)

```bash
# 1. Motion Capture
cd motion
python3 -m venv venv
./venv/bin/pip install -r requirements.txt
./venv/bin/python pose_sender.py --camera 1 --model ./yolo11s-pose.pt --imgsz 640 --kpt-conf 0.15

# 2. Danmaku & Gift Bridge (in another terminal)
cd ../danmaku
../motion/venv/bin/python danmaku_bridge.py --demo
# Open http://127.0.0.1:8088/ for 1-click Director Deck, or pass --twitch <channel> / --tiktok @<handle>
```

Open `unity/` in **Unity `6000.7.0f1`**, open `Assets/Scenes/SnowballChaos.unity`, and press **Play**.

---

## Quick Start (Windows + RTX 5080 + OBS NVENC Migration)

1. Install **Python 3.11 / 3.12** and **Unity `6000.7.0f1`** via Unity Hub.
2. Set up Python with CUDA 12.8+ (for RTX 5080 Blackwell):
   ```powershell
   cd motion
   python -m venv venv
   .\venv\Scripts\activate
   pip install torch torchvision --index-url https://download.pytorch.org/whl/cu128
   pip install -r requirements.txt
   pip install -r ..\danmaku\requirements.txt
   ```
3. *(Optional)* Export TensorRT `.engine` on the RTX 5080 for sub-2ms inference:
   ```powershell
   yolo export model=yolo11s-pose.pt format=engine half=True imgsz=640
   python pose_sender.py --camera 0 --model yolo11s-pose.engine --imgsz 640 --headless
   ```
4. Connect **TikFinity** or **Streamer.bot** on Windows:
   - Run `python ..\danmaku\danmaku_bridge.py` (or `--twitch yourchannel --tiktok @yourhandle`).
   - In TikFinity -> Actions -> Webhook / Fetch URL:
     - Snowball: `http://127.0.0.1:8088/trigger?type=snowball&sender={nickname}&count=1`
     - Gift Box: `http://127.0.0.1:8088/trigger?type=gift&sender={nickname}&count=1`
     - Black Coal: `http://127.0.0.1:8088/trigger?type=coal&sender={nickname}&count=1`
     - Blizzard: `http://127.0.0.1:8088/trigger?type=blizzard&sender={nickname}&count=1`
5. Open `unity/` in Unity `6000.7.0f1`:
   - For **OBS Spout2 transparent AR compositing**, select `WebcamFeed` under `ARBackgroundCanvas` and check `Transparent For Spout` (and set `Main Camera` Background Alpha to `0`), or keep `WebcamArBackground` active and capture the Unity output directly in OBS NVENC.
