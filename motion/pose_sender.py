#!/usr/bin/env python3
"""Snowball Chaos - Cross-Platform Pose Motion Capture & UDP Sender.

Captures webcam frames asynchronously (always dropping stale buffered frames),
runs YOLO11-Pose (MPS on Apple Silicon Mac, CUDA/TensorRT on Windows RTX, CPU fallback),
applies a 1€ (One Euro) low-latency adaptive filter, corrects mirrored left/right
hands, detects jumps / squats / hand slash speed, and streams normalized coordinates
plus action events over UDP to Unity URP (default 127.0.0.1:5005).
"""

from __future__ import annotations

import argparse
import json
import math
import os
import platform
import socket
import sys
import threading
import time
from collections import deque
from dataclasses import dataclass, field
from typing import Dict, List, Optional, Tuple

import cv2
import numpy as np
import torch
from ultralytics import YOLO

# COCO 17-keypoint topology
COCO_KEYPOINT_NAMES = [
    "nose",
    "left_eye",
    "right_eye",
    "left_ear",
    "right_ear",
    "left_shoulder",
    "right_shoulder",
    "left_elbow",
    "right_elbow",
    "left_wrist",
    "right_wrist",
    "left_hip",
    "right_hip",
    "left_knee",
    "right_knee",
    "left_ankle",
    "right_ankle",
]

SKELETON_EDGES = [
    (0, 1), (0, 2), (1, 3), (2, 4),
    (5, 6), (5, 7), (7, 9), (6, 8), (8, 10),
    (5, 11), (6, 12), (11, 12),
    (11, 13), (13, 15), (12, 14), (14, 16),
]

LR_SWAP_PAIRS = [
    (1, 2), (3, 4), (5, 6), (7, 8),
    (9, 10), (11, 12), (13, 14), (15, 16),
]

IDX_NOSE = 0
IDX_L_EYE = 1
IDX_R_EYE = 2
IDX_L_SHOULDER = 5
IDX_R_SHOULDER = 6
IDX_L_ELBOW = 7
IDX_R_ELBOW = 8
IDX_L_WRIST = 9
IDX_R_WRIST = 10
IDX_L_HIP = 11
IDX_R_HIP = 12
IDX_L_KNEE = 13
IDX_R_KNEE = 14
IDX_L_ANKLE = 15
IDX_R_ANKLE = 16


# ---------------------------------------------------------------------------
# 1€ Filter (Casiez et al., CHI 2012)
# ---------------------------------------------------------------------------
class LowPassFilter:
    def __init__(self) -> None:
        self._initialized = False
        self._y_prev = 0.0

    def reset(self) -> None:
        self._initialized = False
        self._y_prev = 0.0

    def filter(self, value: float, alpha: float) -> float:
        if not self._initialized:
            self._initialized = True
            self._y_prev = value
            return value
        y = alpha * value + (1.0 - alpha) * self._y_prev
        self._y_prev = y
        return y


class OneEuroFilter1D:
    def __init__(
        self,
        min_cutoff: float = 1.2,
        beta: float = 0.08,
        d_cutoff: float = 1.0,
    ) -> None:
        self.min_cutoff = min_cutoff
        self.beta = beta
        self.d_cutoff = d_cutoff
        self._x_filter = LowPassFilter()
        self._dx_filter = LowPassFilter()
        self._t_prev: Optional[float] = None
        self._x_prev: float = 0.0

    def reset(self) -> None:
        self._x_filter.reset()
        self._dx_filter.reset()
        self._t_prev = None
        self._x_prev = 0.0

    @staticmethod
    def _alpha(cutoff: float, dt: float) -> float:
        tau = 1.0 / (2.0 * math.pi * max(cutoff, 1e-6))
        return 1.0 / (1.0 + tau / max(dt, 1e-6))

    def filter(self, x: float, t: float) -> float:
        if self._t_prev is None:
            self._t_prev = t
            self._x_prev = x
            self._dx_filter.filter(0.0, 1.0)
            return self._x_filter.filter(x, 1.0)

        dt = max(t - self._t_prev, 1e-4)
        self._t_prev = t

        dx = (x - self._x_prev) / dt
        self._x_prev = x

        alpha_d = self._alpha(self.d_cutoff, dt)
        dx_hat = self._dx_filter.filter(dx, alpha_d)

        cutoff = self.min_cutoff + self.beta * abs(dx_hat)
        alpha = self._alpha(cutoff, dt)
        return self._x_filter.filter(x, alpha)


class KeypointSmoother:
    """Applies independent 1€ filters to (x, y) of all 17 COCO keypoints."""

    def __init__(
        self,
        num_keypoints: int = 17,
        min_cutoff: float = 1.2,
        beta: float = 0.08,
        d_cutoff: float = 1.0,
        conf_thresh: float = 0.15,
        stale_timeout: float = 0.35,
    ) -> None:
        self.num_keypoints = num_keypoints
        self.conf_thresh = conf_thresh
        self.stale_timeout = stale_timeout
        self._fx = [OneEuroFilter1D(min_cutoff, beta, d_cutoff) for _ in range(num_keypoints)]
        self._fy = [OneEuroFilter1D(min_cutoff, beta, d_cutoff) for _ in range(num_keypoints)]
        self._last_seen = [-1.0] * num_keypoints
        self._last_pos = [(0.0, 0.0)] * num_keypoints

    def reset_all(self) -> None:
        for i in range(self.num_keypoints):
            self._fx[i].reset()
            self._fy[i].reset()
            self._last_seen[i] = -1.0

    def update(
        self, kpts_norm: np.ndarray, t: float
    ) -> Tuple[np.ndarray, np.ndarray]:
        """Smooth normalized keypoints shape (17, 3) -> [x, y, conf].

        Returns (smoothed_xy (17, 2), conf (17,)).
        """
        out_xy = np.zeros((self.num_keypoints, 2), dtype=np.float32)
        out_conf = np.zeros((self.num_keypoints,), dtype=np.float32)

        for i in range(self.num_keypoints):
            x, y, conf = float(kpts_norm[i, 0]), float(kpts_norm[i, 1]), float(kpts_norm[i, 2])
            if conf >= self.conf_thresh and -0.15 <= x <= 1.15 and -0.15 <= y <= 1.15:
                cx = max(0.0, min(1.0, x))
                cy = max(0.0, min(1.0, y))
                if self._last_seen[i] >= 0.0 and (t - self._last_seen[i]) > self.stale_timeout:
                    self._fx[i].reset()
                    self._fy[i].reset()
                sx = self._fx[i].filter(cx, t)
                sy = self._fy[i].filter(cy, t)
                self._last_seen[i] = t
                self._last_pos[i] = (sx, sy)
                out_xy[i, 0] = max(0.0, min(1.0, sx))
                out_xy[i, 1] = max(0.0, min(1.0, sy))
                out_conf[i] = conf
            else:
                # Hold briefly if momentarily occluded; otherwise report zero conf
                if self._last_seen[i] >= 0.0 and (t - self._last_seen[i]) <= self.stale_timeout:
                    out_xy[i, 0] = self._last_pos[i][0]
                    out_xy[i, 1] = self._last_pos[i][1]
                else:
                    self._fx[i].reset()
                    self._fy[i].reset()
                    self._last_seen[i] = -1.0
                out_conf[i] = 0.0

        return out_xy, out_conf


# ---------------------------------------------------------------------------
# Async Camera Grabber (always drops stale buffered frames)
# ---------------------------------------------------------------------------
class AsyncCameraGrabber:
    """Continuously grabs frames in a background thread, retaining only the latest."""

    def __init__(
        self,
        source: int | str = 0,
        width: int = 1280,
        height: int = 720,
        fps: int = 60,
        backend: Optional[int] = None,
        crop_9_16: bool = False,
        rotate_code: Optional[int] = None,
    ) -> None:
        self.source = source
        self.crop_9_16 = crop_9_16
        self.rotate_code = rotate_code

        if backend is not None and isinstance(source, int):
            self.cap = cv2.VideoCapture(source, backend)
        else:
            self.cap = cv2.VideoCapture(source)

        if not self.cap.isOpened() and isinstance(source, int) and source > 0:
            print(f"[Camera] Index {source} not connected; falling back to camera 0...")
            self.source = 0
            self.cap = cv2.VideoCapture(0, backend) if backend is not None else cv2.VideoCapture(0)

        if not self.cap.isOpened():
            raise RuntimeError(f"Failed to open camera/video source: {source}")

        # Request low buffer + target resolution/fps (drivers may clamp to nearest)
        self.cap.set(cv2.CAP_PROP_BUFFERSIZE, 1)
        if width > 0:
            self.cap.set(cv2.CAP_PROP_FRAME_WIDTH, width)
        if height > 0:
            self.cap.set(cv2.CAP_PROP_FRAME_HEIGHT, height)
        if fps > 0:
            self.cap.set(cv2.CAP_PROP_FPS, fps)

        self.actual_width = int(self.cap.get(cv2.CAP_PROP_FRAME_WIDTH))
        self.actual_height = int(self.cap.get(cv2.CAP_PROP_FRAME_HEIGHT))
        self.actual_fps = float(self.cap.get(cv2.CAP_PROP_FPS))

        self._cond = threading.Condition()
        self._running = False
        self._thread: Optional[threading.Thread] = None
        self._latest_frame: Optional[np.ndarray] = None
        self._frame_id = 0
        self._frame_ts = 0.0
        self._dropped_frames = 0
        self._read_failures = 0

    def start(self) -> "AsyncCameraGrabber":
        self._running = True
        self._thread = threading.Thread(target=self._loop, name="AsyncCamGrabber", daemon=True)
        self._thread.start()
        return self

    def _process_frame(self, frame: np.ndarray) -> np.ndarray:
        if self.rotate_code is not None:
            frame = cv2.rotate(frame, self.rotate_code)
        if self.crop_9_16:
            h, w = frame.shape[:2]
            target_w = int(round(h * 9.0 / 16.0))
            if target_w < w:
                x0 = (w - target_w) // 2
                frame = frame[:, x0 : x0 + target_w]
        return np.ascontiguousarray(frame)

    def _loop(self) -> None:
        while self._running:
            ok, frame = self.cap.read()
            if not ok or frame is None:
                self._read_failures += 1
                time.sleep(0.005)
                continue

            frame = self._process_frame(frame)
            now = time.perf_counter()
            with self._cond:
                if self._latest_frame is not None:
                    self._dropped_frames += 1
                self._latest_frame = frame
                self._frame_id += 1
                self._frame_ts = now
                self._cond.notify_all()

    def get_latest(
        self, last_id: int, timeout: float = 0.5
    ) -> Tuple[Optional[np.ndarray], int, float, int]:
        """Wait for a frame newer than last_id, returning (frame, frame_id, ts, dropped)."""
        with self._cond:
            if self._frame_id == last_id and self._running:
                self._cond.wait(timeout=timeout)
            if self._frame_id == last_id or self._latest_frame is None:
                return None, last_id, 0.0, self._dropped_frames
            frame = self._latest_frame
            fid = self._frame_id
            ts = self._frame_ts
            dropped = self._dropped_frames
            self._latest_frame = None
            return frame, fid, ts, dropped

    def stop(self) -> None:
        self._running = False
        with self._cond:
            self._cond.notify_all()
        if self._thread is not None:
            self._thread.join(timeout=1.5)
        self.cap.release()


# ---------------------------------------------------------------------------
# Action Detection: Jump Counter, Squat, Hand Slash Velocity
# ---------------------------------------------------------------------------
@dataclass
class ActionState:
    jump_count: int = 0
    jump_event: bool = False
    is_airborne: bool = False
    is_squatting: bool = False
    left_slash: bool = False
    right_slash: bool = False
    left_speed: float = 0.0
    right_speed: float = 0.0
    left_dir: Tuple[float, float] = (0.0, 0.0)
    right_dir: Tuple[float, float] = (0.0, 0.0)
    baseline_y: Optional[float] = None
    body_y: Optional[float] = None
    torso_scale: float = 0.25


class ActionDetector:
    """Detects jump count (for unfreeze), squats (dodge), and hand slash vectors."""

    def __init__(
        self,
        conf_thresh: float = 0.15,
        jump_enter_thresh: float = 0.17,
        jump_exit_thresh: float = 0.08,
        jump_cooldown: float = 0.28,
        squat_enter_thresh: float = 0.24,
        squat_exit_thresh: float = 0.14,
        slash_speed_thresh: float = 1.25,
        slash_hold_sec: float = 0.12,
    ) -> None:
        self.conf_thresh = conf_thresh
        self.jump_enter_thresh = jump_enter_thresh
        self.jump_exit_thresh = jump_exit_thresh
        self.jump_cooldown = jump_cooldown
        self.squat_enter_thresh = squat_enter_thresh
        self.squat_exit_thresh = squat_exit_thresh
        self.slash_speed_thresh = slash_speed_thresh
        self.slash_hold_sec = slash_hold_sec

        self.state = ActionState()
        self._last_jump_time = -10.0
        self._recent_up_vel = 0.0
        self._squat_since = -1.0
        self._prev_body_y: Optional[float] = None
        self._prev_t: Optional[float] = None

        self._prev_l_wrist: Optional[Tuple[float, float, float]] = None
        self._prev_r_wrist: Optional[Tuple[float, float, float]] = None
        self._l_slash_until = -1.0
        self._r_slash_until = -1.0

    def reset_calibration(self) -> None:
        self.state.jump_count = 0
        self.state.jump_event = False
        self.state.is_airborne = False
        self.state.is_squatting = False
        self.state.baseline_y = None
        self.state.body_y = None
        self._prev_body_y = None
        self._squat_since = -1.0

    def _valid(self, conf: np.ndarray, idx: int) -> bool:
        return float(conf[idx]) >= self.conf_thresh

    def _estimate_body_anchor(
        self, xy: np.ndarray, conf: np.ndarray
    ) -> Tuple[Optional[float], float]:
        """Returns (head_anchor_y, torso_scale) normalized to [0..1].

        Uses head (nose/eyes) as primary vertical anchor so arm raises, shoulder
        shrugs, and hip edge-clipping never cause false jump triggers.
        """
        has_ls, has_rs = self._valid(conf, IDX_L_SHOULDER), self._valid(conf, IDX_R_SHOULDER)
        has_lh, has_rh = self._valid(conf, IDX_L_HIP), self._valid(conf, IDX_R_HIP)

        shoulder_y: Optional[float] = None
        shoulder_x_span: Optional[float] = None
        if has_ls and has_rs:
            shoulder_y = 0.5 * (float(xy[IDX_L_SHOULDER, 1]) + float(xy[IDX_R_SHOULDER, 1]))
            shoulder_x_span = abs(float(xy[IDX_L_SHOULDER, 0]) - float(xy[IDX_R_SHOULDER, 0]))
        elif has_ls:
            shoulder_y = float(xy[IDX_L_SHOULDER, 1])
        elif has_rs:
            shoulder_y = float(xy[IDX_R_SHOULDER, 1])

        hip_y: Optional[float] = None
        if has_lh and has_rh:
            hip_y = 0.5 * (float(xy[IDX_L_HIP, 1]) + float(xy[IDX_R_HIP, 1]))
        elif has_lh:
            hip_y = float(xy[IDX_L_HIP, 1])
        elif has_rh:
            hip_y = float(xy[IDX_R_HIP, 1])

        head_pts = [
            float(xy[idx, 1])
            for idx in (IDX_NOSE, IDX_L_EYE, IDX_R_EYE)
            if self._valid(conf, idx)
        ]
        head_y: Optional[float] = (sum(head_pts) / len(head_pts)) if head_pts else None

        # Freeze torso_scale updates while slashing or raising hands above shoulders
        arms_raised = False
        if shoulder_y is not None:
            if self._valid(conf, IDX_L_WRIST) and float(xy[IDX_L_WRIST, 1]) <= shoulder_y + 0.05:
                arms_raised = True
            if self._valid(conf, IDX_R_WRIST) and float(xy[IDX_R_WRIST, 1]) <= shoulder_y + 0.05:
                arms_raised = True
        arms_neutral = (
            not arms_raised
            and not self.state.left_slash
            and not self.state.right_slash
            and self.state.left_speed < 0.6
            and self.state.right_speed < 0.6
        )

        if arms_neutral:
            measured_scale: Optional[float] = None
            if shoulder_y is not None and hip_y is not None and (hip_y - shoulder_y) > 0.10:
                measured_scale = max(0.10, min(0.65, hip_y - shoulder_y))
            elif shoulder_x_span is not None and shoulder_x_span > 0.05:
                measured_scale = max(0.10, min(0.65, shoulder_x_span * 1.45))
            elif head_y is not None and shoulder_y is not None and (shoulder_y - head_y) > 0.04:
                measured_scale = max(0.10, min(0.65, (shoulder_y - head_y) * 2.2))

            if measured_scale is not None:
                self.state.torso_scale = 0.88 * self.state.torso_scale + 0.12 * measured_scale

        # Primary vertical anchor: head_y (immune to shoulder shrug & hip clipping)
        if head_y is not None:
            return head_y, self.state.torso_scale
        if shoulder_y is not None:
            return shoulder_y - 0.45 * self.state.torso_scale, self.state.torso_scale
        if hip_y is not None:
            return hip_y - 1.45 * self.state.torso_scale, self.state.torso_scale
        return None, self.state.torso_scale

    def _compute_wrist_kinematics(
        self,
        idx: int,
        xy: np.ndarray,
        conf: np.ndarray,
        t: float,
        aspect: float,
        prev_record: Optional[Tuple[float, float, float]],
    ) -> Tuple[float, Tuple[float, float], Optional[Tuple[float, float, float]]]:
        if not self._valid(conf, idx):
            return 0.0, (0.0, 0.0), None

        wx, wy = float(xy[idx, 0]), float(xy[idx, 1])
        if prev_record is None:
            return 0.0, (0.0, 0.0), (wx, wy, t)

        px, py, pt = prev_record
        dt = t - pt
        if dt <= 1e-4 or dt > 0.25:
            return 0.0, (0.0, 0.0), (wx, wy, t)

        # Isotropic screen-height units / sec (accounts for 9:16 vs 16:9 aspect)
        vx = ((wx - px) * aspect) / dt
        vy = (wy - py) / dt
        speed = math.hypot(vx, vy)
        if speed > 1e-4:
            direction = (vx / speed, vy / speed)
        else:
            direction = (0.0, 0.0)

        return speed, direction, (wx, wy, t)

    def update(
        self,
        detected: bool,
        xy: np.ndarray,
        conf: np.ndarray,
        t: float,
        aspect: float,
    ) -> ActionState:
        self.state.jump_event = False

        if not detected:
            self.state.left_speed = 0.0
            self.state.right_speed = 0.0
            self.state.left_slash = False
            self.state.right_slash = False
            self._prev_l_wrist = None
            self._prev_r_wrist = None
            self._prev_t = t
            return self.state

        # 1. Wrist slash speed & direction
        l_speed, l_dir, self._prev_l_wrist = self._compute_wrist_kinematics(
            IDX_L_WRIST, xy, conf, t, aspect, self._prev_l_wrist
        )
        r_speed, r_dir, self._prev_r_wrist = self._compute_wrist_kinematics(
            IDX_R_WRIST, xy, conf, t, aspect, self._prev_r_wrist
        )

        # Smooth instantaneous speed slightly
        self.state.left_speed = 0.45 * self.state.left_speed + 0.55 * l_speed
        self.state.right_speed = 0.45 * self.state.right_speed + 0.55 * r_speed
        self.state.left_dir = l_dir
        self.state.right_dir = r_dir

        if self.state.left_speed >= self.slash_speed_thresh:
            self._l_slash_until = t + self.slash_hold_sec
        if self.state.right_speed >= self.slash_speed_thresh:
            self._r_slash_until = t + self.slash_hold_sec

        self.state.left_slash = t <= self._l_slash_until
        self.state.right_slash = t <= self._r_slash_until

        # 2. Body vertical anchor -> Jump & Squat detection
        body_y, scale = self._estimate_body_anchor(xy, conf)
        self.state.body_y = body_y

        if body_y is not None:
            if self.state.baseline_y is None:
                self.state.baseline_y = body_y

            up_disp = (self.state.baseline_y - body_y) / scale
            down_disp = (body_y - self.state.baseline_y) / scale

            up_vel = 0.0
            body_vel = 0.0
            if self._prev_body_y is not None and self._prev_t is not None:
                dt = max(t - self._prev_t, 1e-4)
                up_vel = (self._prev_body_y - body_y) / (scale * dt)
                body_vel = abs(up_vel)
            self._recent_up_vel = max(up_vel, self._recent_up_vel * 0.78)

            # Jump state machine with hysteresis + recent takeoff impulse + cooldown
            if not self.state.is_airborne:
                if (
                    up_disp >= self.jump_enter_thresh
                    and (self._recent_up_vel >= 0.35 or up_disp >= 0.28)
                    and (t - self._last_jump_time) >= self.jump_cooldown
                    and not self.state.is_squatting
                ):
                    self.state.is_airborne = True
                    self.state.jump_count += 1
                    self.state.jump_event = True
                    self._last_jump_time = t
                    self._recent_up_vel = 0.0
            else:
                if up_disp <= self.jump_exit_thresh:
                    self.state.is_airborne = False
                elif (t - self._last_jump_time) > 0.85:
                    # Self-heal if user stood up from sitting or changed distance
                    self.state.is_airborne = False
                    self.state.baseline_y = body_y

            # Squat state machine with hysteresis + camera-move self-heal

            if not self.state.is_squatting:
                if down_disp >= self.squat_enter_thresh and not self.state.is_airborne:
                    self.state.is_squatting = True
                    self._squat_since = t
            else:
                if down_disp <= self.squat_exit_thresh:
                    self.state.is_squatting = False
                    self._squat_since = -1.0
                elif self._squat_since > 0.0 and (t - self._squat_since) > 3.5 and body_vel < 0.20:
                    # Self-heal if camera tripod tilted upward making standing look lower
                    self.state.is_squatting = False
                    self._squat_since = -1.0
                    self.state.baseline_y = body_y

            # Slowly adapt standing baseline only when stationary & upright
            if not self.state.is_airborne and not self.state.is_squatting and body_vel < 0.35:
                self.state.baseline_y = 0.97 * self.state.baseline_y + 0.03 * body_y

            self._prev_body_y = body_y

        self._prev_t = t
        return self.state


# ---------------------------------------------------------------------------
# Helpers: Device Selection, Camera Probe, UDP Serialization, HUD Drawing
# ---------------------------------------------------------------------------
def select_device(requested: str, model_path: str) -> str:
    if requested != "auto":
        return requested
    # TensorRT .engine runs on CUDA GPU 0
    if model_path.lower().endswith(".engine"):
        return "0" if torch.cuda.is_available() else "cpu"
    if torch.cuda.is_available():
        return "cuda:0"
    if torch.backends.mps.is_available():
        return "mps"
    return "cpu"


def probe_cameras(max_index: int = 6) -> List[Dict[str, object]]:
    found = []
    for idx in range(max_index):
        cap = cv2.VideoCapture(idx)
        if cap.isOpened():
            ok, frame = cap.read()
            w = int(cap.get(cv2.CAP_PROP_FRAME_WIDTH))
            h = int(cap.get(cv2.CAP_PROP_FRAME_HEIGHT))
            fps = float(cap.get(cv2.CAP_PROP_FPS))
            found.append(
                {
                    "index": idx,
                    "readable": bool(ok and frame is not None),
                    "width": w,
                    "height": h,
                    "fps": fps,
                }
            )
            cap.release()
    return found


def build_udp_payload(
    seq: int,
    ts_wall: float,
    fps: float,
    infer_ms: float,
    total_ms: float,
    mirror: bool,
    detected: bool,
    frame_w: int,
    frame_h: int,
    xy: np.ndarray,
    conf: np.ndarray,
    actions: ActionState,
) -> bytes:
    """Build Unity JsonUtility-friendly flat JSON payload."""
    joints = {}
    for i, name in enumerate(COCO_KEYPOINT_NAMES):
        joints[name] = {
            "x": round(float(xy[i, 0]), 4),
            "y": round(float(xy[i, 1]), 4),
            "conf": round(float(conf[i]), 3),
        }

    payload = {
        "seq": seq,
        "ts": round(ts_wall, 4),
        "fps": round(fps, 1),
        "infer_ms": round(infer_ms, 2),
        "total_ms": round(total_ms, 2),
        "mirror": mirror,
        "detected": detected,
        "frame_w": frame_w,
        "frame_h": frame_h,
        "joints": joints,
        "actions": {
            "jump_count": actions.jump_count,
            "jump_event": actions.jump_event,
            "is_airborne": actions.is_airborne,
            "is_squatting": actions.is_squatting,
            "left_slash": actions.left_slash,
            "right_slash": actions.right_slash,
            "left_speed": round(actions.left_speed, 3),
            "right_speed": round(actions.right_speed, 3),
            "left_dir_x": round(actions.left_dir[0], 3),
            "left_dir_y": round(actions.left_dir[1], 3),
            "right_dir_x": round(actions.right_dir[0], 3),
            "right_dir_y": round(actions.right_dir[1], 3),
        },
    }
    return json.dumps(payload, separators=(",", ":")).encode("utf-8")


def draw_hud(
    canvas: np.ndarray,
    detected: bool,
    xy: np.ndarray,
    conf: np.ndarray,
    conf_thresh: float,
    actions: ActionState,
    fps: float,
    infer_ms: float,
    total_ms: float,
    device: str,
    udp_target: str,
    mirror: bool,
    l_trail: deque,
    r_trail: deque,
) -> None:
    h, w = canvas.shape[:2]

    # Standing baseline & current body anchor guide
    if actions.baseline_y is not None:
        by_px = int(actions.baseline_y * h)
        cv2.line(canvas, (0, by_px), (w, by_px), (120, 120, 120), 1, cv2.LINE_AA)
        cv2.putText(
            canvas, "BASE", (8, max(18, by_px - 6)),
            cv2.FONT_HERSHEY_SIMPLEX, 0.45, (180, 180, 180), 1, cv2.LINE_AA,
        )

    if detected:
        # Skeleton edges
        for a, b in SKELETON_EDGES:
            if conf[a] >= conf_thresh and conf[b] >= conf_thresh:
                pa = (int(xy[a, 0] * w), int(xy[a, 1] * h))
                pb = (int(xy[b, 0] * w), int(xy[b, 1] * h))
                cv2.line(canvas, pa, pb, (255, 220, 100), 2, cv2.LINE_AA)

        # Joints
        for i in range(17):
            if conf[i] >= conf_thresh:
                pt = (int(xy[i, 0] * w), int(xy[i, 1] * h))
                color = (0, 255, 180)
                radius = 4
                if i == IDX_L_WRIST:
                    color = (0, 80, 255) if actions.left_slash else (50, 180, 255)
                    radius = 9 if actions.left_slash else 6
                elif i == IDX_R_WRIST:
                    color = (0, 255, 80) if actions.right_slash else (80, 255, 140)
                    radius = 9 if actions.right_slash else 6
                cv2.circle(canvas, pt, radius, color, -1, cv2.LINE_AA)

        # Explicit L / R labels + live confidence on wrists so user can verify mirror & tracking quality
        for idx, tag, col in [
            (IDX_L_WRIST, "L", (50, 180, 255)),
            (IDX_R_WRIST, "R", (80, 255, 140)),
        ]:
            if conf[idx] >= conf_thresh:
                pt = (int(xy[idx, 0] * w) + 10, int(xy[idx, 1] * h) - 8)
                cv2.putText(
                    canvas,
                    f"{tag} {conf[idx]:.2f}",
                    pt,
                    cv2.FONT_HERSHEY_SIMPLEX,
                    0.55,
                    col,
                    2,
                    cv2.LINE_AA,
                )

    # Saber slash trails
    for trail, active, col in [
        (l_trail, actions.left_slash, (0, 120, 255)),
        (r_trail, actions.right_slash, (0, 255, 120)),
    ]:
        pts = list(trail)
        for k in range(1, len(pts)):
            thickness = max(2, int(8 * (k / len(pts)))) if active else 2
            cv2.line(canvas, pts[k - 1], pts[k], col, thickness, cv2.LINE_AA)

    # Top-left Telemetry Panel
    panel_h = 155
    overlay = canvas.copy()
    cv2.rectangle(overlay, (10, 10), (355, 10 + panel_h), (18, 22, 30), -1)
    cv2.addWeighted(overlay, 0.65, canvas, 0.35, 0, canvas)

    lines = [
        (f"SNOWBALL CHAOS | {device.upper()} | {w}x{h}", (255, 255, 255)),
        (f"FPS: {fps:5.1f}  Infer: {infer_ms:5.1f} ms  Loop: {total_ms:5.1f} ms", (120, 255, 180)),
        (f"UDP: {udp_target}  Mirror: {'ON' if mirror else 'OFF'}", (180, 220, 255)),
        (
            f"JUMPS: {actions.jump_count}  "
            f"{'[AIR]' if actions.is_airborne else ''} "
            f"{'[SQUAT]' if actions.is_squatting else ''}",
            (0, 220, 255) if (actions.is_airborne or actions.is_squatting) else (230, 230, 230),
        ),
        (
            f"SLASH L:{actions.left_speed:4.2f}{'*' if actions.left_slash else ' '} "
            f"R:{actions.right_speed:4.2f}{'*' if actions.right_slash else ' '}",
            (100, 180, 255) if (actions.left_slash or actions.right_slash) else (200, 200, 200),
        ),
    ]
    for idx_line, (txt, col) in enumerate(lines):
        cv2.putText(
            canvas,
            txt,
            (20, 36 + idx_line * 26),
            cv2.FONT_HERSHEY_SIMPLEX,
            0.55,
            col,
            1 if idx_line > 0 else 2,
            cv2.LINE_AA,
        )

    cv2.putText(
        canvas,
        "[Q/ESC] Quit  [R] Reset Jumps/Base  [M] Toggle Mirror",
        (12, h - 14),
        cv2.FONT_HERSHEY_SIMPLEX,
        0.48,
        (220, 220, 220),
        1,
        cv2.LINE_AA,
    )


# ---------------------------------------------------------------------------
# Main Entrypoint
# ---------------------------------------------------------------------------
def parse_args() -> argparse.Namespace:
    p = argparse.ArgumentParser(description="Snowball Chaos Pose Sender (YOLO11-Pose -> UDP)")
    p.add_argument("--camera", type=str, default="0", help="Camera index (0,1,..) or video path")
    p.add_argument("--list-cameras", action="store_true", help="List available camera indices and exit")
    p.add_argument("--width", type=int, default=1280, help="Requested capture width")
    p.add_argument("--height", type=int, default=720, help="Requested capture height")
    p.add_argument("--cam-fps", type=int, default=60, help="Requested capture FPS")
    p.add_argument("--crop-9-16", action="store_true", help="Center-crop camera feed to 9:16 TikTok portrait")
    p.add_argument(
        "--rotate",
        type=int,
        default=0,
        choices=[0, 90, 180, 270],
        help="Rotate camera feed clockwise (degrees) before inference",
    )

    p.add_argument("--model", type=str, default="yolo11n-pose.pt", help="YOLO11 pose model (.pt/.engine/.onnx)")
    p.add_argument("--device", type=str, default="auto", help="Inference device: auto, mps, cuda:0, cpu")
    p.add_argument("--imgsz", type=int, default=480, help="YOLO inference size (e.g. 320, 480, 640)")
    p.add_argument("--conf", type=float, default=0.35, help="Person bounding-box confidence threshold")
    p.add_argument("--kpt-conf", type=float, default=0.15, help="Keypoint (wrist/joint) visibility threshold")

    p.add_argument("--no-mirror", action="store_true", help="Disable horizontal mirroring (e.g. rear cam)")
    p.add_argument(
        "--swap-lr",
        action="store_true",
        help="Force swap COCO left/right keypoints (use if camera driver pre-mirrors video)",
    )

    p.add_argument("--min-cutoff", type=float, default=1.2, help="1€ filter min cutoff frequency (Hz)")
    p.add_argument("--beta", type=float, default=0.08, help="1€ filter speed coefficient (higher = less lag)")

    p.add_argument("--slash-speed", type=float, default=1.25, help="Slash trigger speed (screen-heights/sec)")
    p.add_argument("--udp-ip", type=str, default="127.0.0.1", help="Target Unity UDP IP")
    p.add_argument("--udp-port", type=int, default=5005, help="Target Unity UDP port")
    p.add_argument("--headless", action="store_true", help="Run without OpenCV preview window")
    p.add_argument("--benchmark", type=int, default=0, help="Run N dummy inference frames without camera and exit")
    return p.parse_args()


def run_benchmark(model: YOLO, device: str, imgsz: int, frames: int) -> None:
    print(f"[Benchmark] Running {frames} frames on device='{device}', imgsz={imgsz}...")
    dummy = np.zeros((480, 640, 3), dtype=np.uint8)
    # Warmup
    for _ in range(5):
        model.predict(dummy, device=device, imgsz=imgsz, verbose=False)

    latencies = []
    for _ in range(frames):
        t0 = time.perf_counter()
        model.predict(dummy, device=device, imgsz=imgsz, verbose=False)
        latencies.append((time.perf_counter() - t0) * 1000.0)

    arr = np.array(latencies)
    print(
        f"[Benchmark] Mean: {arr.mean():.2f} ms | Median: {np.median(arr):.2f} ms | "
        f"P95: {np.percentile(arr, 95):.2f} ms | Est FPS: {1000.0 / arr.mean():.1f}"
    )


def main() -> int:
    args = parse_args()

    if args.list_cameras:
        cams = probe_cameras()
        print("Detected cameras:")
        if not cams:
            print("  (none found — check macOS Camera permissions or Continuity Camera)")
        for c in cams:
            print(f"  index={c['index']}: {c['width']}x{c['height']} @ {c['fps']:.1f}fps readable={c['readable']}")
        return 0

    device = select_device(args.device, args.model)
    print(f"[Init] OS={platform.system()} ({platform.machine()}) | Device={device} | Model={args.model} | imgsz={args.imgsz}")

    model = YOLO(args.model)

    if args.benchmark > 0:
        run_benchmark(model, device, args.imgsz, args.benchmark)
        return 0

    source: int | str = int(args.camera) if args.camera.isdigit() else args.camera
    rotate_map = {
        0: None,
        90: cv2.ROTATE_90_CLOCKWISE,
        180: cv2.ROTATE_180,
        270: cv2.ROTATE_90_COUNTERCLOCKWISE,
    }
    backend = cv2.CAP_AVFOUNDATION if (platform.system() == "Darwin" and isinstance(source, int)) else None

    grabber = AsyncCameraGrabber(
        source=source,
        width=args.width,
        height=args.height,
        fps=args.cam_fps,
        backend=backend,
        crop_9_16=args.crop_9_16,
        rotate_code=rotate_map[args.rotate],
    ).start()
    print(
        f"[Camera] Opened source={grabber.source} ({grabber.actual_width}x{grabber.actual_height} @ {grabber.actual_fps:.1f}fps)"
    )

    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    udp_target = f"{args.udp_ip}:{args.udp_port}"
    print(f"[UDP] Streaming to {udp_target}")

    smoother = KeypointSmoother(
        min_cutoff=args.min_cutoff,
        beta=args.beta,
        conf_thresh=args.kpt_conf,
    )
    detector = ActionDetector(
        conf_thresh=args.kpt_conf,
        slash_speed_thresh=args.slash_speed,
    )

    mirror = not args.no_mirror
    last_frame_id = 0
    seq = 0
    fps_ema = 0.0
    infer_ms_ema = 0.0
    total_ms_ema = 0.0
    last_loop_t = time.perf_counter()

    l_trail: deque = deque(maxlen=10)
    r_trail: deque = deque(maxlen=10)

    # Warmup once on a dummy frame to avoid first-frame shader compilation spike in metrics
    model.predict(np.zeros((320, 320, 3), dtype=np.uint8), device=device, imgsz=args.imgsz, verbose=False)

    try:
        while True:
            frame, fid, _fts, _dropped = grabber.get_latest(last_frame_id, timeout=0.5)
            if frame is None:
                if not args.headless and (cv2.waitKey(1) & 0xFF) in (ord("q"), 27):
                    break
                continue
            last_frame_id = fid

            t_loop_start = time.perf_counter()
            h, w = frame.shape[:2]
            aspect = float(w) / max(1.0, float(h))

            # Run YOLO11-Pose on raw frame
            t_inf0 = time.perf_counter()
            results = model.predict(
                frame,
                device=device,
                imgsz=args.imgsz,
                conf=args.conf,
                verbose=False,
            )
            infer_ms = (time.perf_counter() - t_inf0) * 1000.0

            detected = False
            kpts_norm = np.zeros((17, 3), dtype=np.float32)

            if results and results[0].keypoints is not None and len(results[0].boxes) > 0:
                boxes = results[0].boxes.xyxy.cpu().numpy()
                areas = (boxes[:, 2] - boxes[:, 0]) * (boxes[:, 3] - boxes[:, 1])
                best_idx = int(np.argmax(areas))

                kpts_xy = results[0].keypoints.xyn[best_idx].cpu().numpy()  # (17, 2)
                if results[0].keypoints.conf is not None:
                    kpts_conf = results[0].keypoints.conf[best_idx].cpu().numpy()
                else:
                    kpts_conf = np.ones((17,), dtype=np.float32)

                kpts_norm[:, :2] = kpts_xy
                kpts_norm[:, 2] = kpts_conf
                detected = True

                # Mirror & Left/Right hand correction:
                # Raw camera image shows user's real right hand on the LEFT side (x_raw < 0.5),
                # which YOLO anatomically labels `right_wrist` (idx 10).
                # Flipping x -> (1.0 - x) puts user's real right hand on the RIGHT side (x > 0.5)
                # of the mirrored display/AR overlay while preserving `right_wrist` identity!
                if mirror:
                    kpts_norm[:, 0] = 1.0 - kpts_norm[:, 0]

                if args.swap_lr:
                    for a, b in LR_SWAP_PAIRS:
                        kpts_norm[[a, b]] = kpts_norm[[b, a]]

            now = time.perf_counter()
            if detected:
                xy_smooth, conf_smooth = smoother.update(kpts_norm, now)
            else:
                xy_smooth = np.zeros((17, 2), dtype=np.float32)
                conf_smooth = np.zeros((17,), dtype=np.float32)

            actions = detector.update(detected, xy_smooth, conf_smooth, now, aspect)

            # Update FPS / latency EMAs
            dt_loop = max(now - last_loop_t, 1e-4)
            last_loop_t = now
            inst_fps = 1.0 / dt_loop
            fps_ema = inst_fps if fps_ema == 0.0 else (0.9 * fps_ema + 0.1 * inst_fps)
            infer_ms_ema = infer_ms if infer_ms_ema == 0.0 else (0.9 * infer_ms_ema + 0.1 * infer_ms)
            total_ms = (time.perf_counter() - t_loop_start) * 1000.0
            total_ms_ema = total_ms if total_ms_ema == 0.0 else (0.9 * total_ms_ema + 0.1 * total_ms)

            # Send UDP packet
            seq += 1
            packet = build_udp_payload(
                seq=seq,
                ts_wall=time.time(),
                fps=fps_ema,
                infer_ms=infer_ms_ema,
                total_ms=total_ms_ema,
                mirror=mirror,
                detected=detected,
                frame_w=w,
                frame_h=h,
                xy=xy_smooth,
                conf=conf_smooth,
                actions=actions,
            )
            sock.sendto(packet, (args.udp_ip, args.udp_port))

            # Update debug trails & display
            if not args.headless:
                if detected and conf_smooth[IDX_L_WRIST] >= args.kpt_conf:
                    l_trail.append((int(xy_smooth[IDX_L_WRIST, 0] * w), int(xy_smooth[IDX_L_WRIST, 1] * h)))
                else:
                    l_trail.clear()
                if detected and conf_smooth[IDX_R_WRIST] >= args.kpt_conf:
                    r_trail.append((int(xy_smooth[IDX_R_WRIST, 0] * w), int(xy_smooth[IDX_R_WRIST, 1] * h)))
                else:
                    r_trail.clear()

                display = cv2.flip(frame, 1) if mirror else frame.copy()
                draw_hud(
                    canvas=display,
                    detected=detected,
                    xy=xy_smooth,
                    conf=conf_smooth,
                    conf_thresh=args.kpt_conf,
                    actions=actions,
                    fps=fps_ema,
                    infer_ms=infer_ms_ema,
                    total_ms=total_ms_ema,
                    device=device,
                    udp_target=udp_target,
                    mirror=mirror,
                    l_trail=l_trail,
                    r_trail=r_trail,
                )
                cv2.imshow("Snowball Chaos - Motion Capture", display)

                key = cv2.waitKey(1) & 0xFF
                if key in (ord("q"), 27):
                    break
                elif key == ord("r"):
                    detector.reset_calibration()
                    smoother.reset_all()
                    print("[Action] Reset jump count & standing baseline.")
                elif key == ord("m"):
                    mirror = not mirror
                    smoother.reset_all()
                    print(f"[Mirror] Set mirror={mirror}")

    except KeyboardInterrupt:
        pass
    finally:
        grabber.stop()
        sock.close()
        if not args.headless:
            cv2.destroyAllWindows()
        print("[Shutdown] Pose sender stopped cleanly.")

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
