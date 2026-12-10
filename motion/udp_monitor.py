#!/usr/bin/env python3
"""Minimal UDP listener for Snowball Chaos pose packets (127.0.0.1:5005)."""

import json
import socket
import sys


def main() -> int:
    ip = sys.argv[1] if len(sys.argv) > 1 else "127.0.0.1"
    port = int(sys.argv[2]) if len(sys.argv) > 2 else 5005

    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    sock.bind((ip, port))
    print(f"[UDP Monitor] Listening on {ip}:{port} ... (Ctrl+C to stop)")

    try:
        while True:
            data, _addr = sock.recvfrom(65535)
            msg = json.loads(data.decode("utf-8"))
            act = msg["actions"]
            rw = msg["joints"]["right_wrist"]
            lw = msg["joints"]["left_wrist"]
            if msg["seq"] % 10 == 0 or act["jump_event"] or act["left_slash"] or act["right_slash"]:
                print(
                    f"seq={msg['seq']:5d} fps={msg['fps']:4.1f} infer={msg['infer_ms']:5.1f}ms "
                    f"det={int(msg['detected'])} jumps={act['jump_count']} squat={int(act['is_squatting'])} "
                    f"L=({lw['x']:.2f},{lw['y']:.2f})[{act['left_speed']:.1f}{'*' if act['left_slash'] else ''}] "
                    f"R=({rw['x']:.2f},{rw['y']:.2f})[{act['right_speed']:.1f}{'*' if act['right_slash'] else ''}]"
                )
    except KeyboardInterrupt:
        print("\n[UDP Monitor] Stopped.")
    finally:
        sock.close()
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
