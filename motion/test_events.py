#!/usr/bin/env python3
"""Quick UDP 5006 event simulator for Snowball Chaos (simulates TikTok/Twitch danmaku & gifts)."""

import json
import socket
import sys
import time


def send_event(sock: socket.socket, event_type: str, count: int = 1, sender: str = "TestViewer") -> None:
    payload = json.dumps({
        "type": event_type,
        "sender": sender,
        "count": count,
        "platform": "simulator",
    }).encode("utf-8")
    sock.sendto(payload, ("127.0.0.1", 5006))
    print(f"[UDP 5006] Sent {event_type} x{count} from {sender}")


def main() -> int:
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    if len(sys.argv) > 1:
        evt = sys.argv[1]
        cnt = int(sys.argv[2]) if len(sys.argv) > 2 else 1
        send_event(sock, evt, cnt)
        sock.close()
        return 0

    print("Snowball Chaos Event Simulator (UDP 127.0.0.1:5006)")
    print("Commands: [1] snowball, [2] gift, [3] coal, [4] blizzard, [q] quit")
    try:
        while True:
            cmd = input("> ").strip().lower()
            if cmd in ("q", "quit", "exit"):
                break
            elif cmd in ("1", "snow", "snowball"):
                send_event(sock, "snowball", 1)
            elif cmd in ("2", "gift"):
                send_event(sock, "gift", 1)
            elif cmd in ("3", "coal"):
                send_event(sock, "coal", 1)
            elif cmd in ("4", "blizzard"):
                send_event(sock, "blizzard", 5)
            else:
                print("Unknown command. Use 1/2/3/4/q.")
    except (KeyboardInterrupt, EOFError):
        pass
    finally:
        sock.close()
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
