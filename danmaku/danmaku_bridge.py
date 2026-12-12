#!/usr/bin/env python3
"""Snowball Chaos - Multi-Source Danmaku & Gift -> Unity UDP Bridge (127.0.0.1:5006).

Supports 3 concurrent input sources (Mac & Windows 100% compatible):
  1. TikTok Live direct room connection (--tiktok @unique_id, via TikTokLive)
  2. Twitch Chat zero-token IRC connection (--twitch channel_name, stdlib asyncio SSL/TCP)
  3. Local HTTP Webhook + Browser Director Deck (http://127.0.0.1:8088, for Windows
     TikFinity / Streamer.bot webhooks and 1-click live producer testing)

Forwards normalized StreamEventPacket JSON to Unity URP on UDP 127.0.0.1:5006:
  {"type": "snowball"|"gift"|"coal"|"blizzard", "sender": "...", "count": 1, "platform": "..."}
"""

from __future__ import annotations

import argparse
import asyncio
import json
import os
import random
import socket
import ssl
import time
import urllib.parse
from pathlib import Path
from typing import Any, Dict, List, Optional, Tuple

VALID_TYPES = {"snowball", "gift", "coal", "blizzard"}

DIRECTOR_HTML = """<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width, initial-scale=1" />
<title>Snowball Chaos - Director Deck</title>
<style>
  body { font-family: -apple-system, BlinkMacSystemFont, sans-serif; background: #0d1321; color: #f0f4f8; margin: 0; padding: 24px; text-align: center; }
  h1 { margin-top: 0; font-size: 22px; color: #7dd3fc; }
  .sub { color: #94a3b8; font-size: 13px; margin-bottom: 20px; }
  .grid { display: grid; grid-template-columns: repeat(2, minmax(130px, 200px)); gap: 14px; justify-content: center; margin-bottom: 20px; }
  button { border: none; border-radius: 12px; padding: 18px 14px; font-size: 16px; font-weight: 700; cursor: pointer; color: #fff; transition: transform 0.08s; }
  button:active { transform: scale(0.95); }
  .snow { background: #0284c7; }
  .gift { background: #dc2626; }
  .coal { background: #334155; }
  .bliz { background: #7c3aed; }
  #log { font-family: ui-monospace, monospace; font-size: 12px; color: #86efac; margin-top: 12px; min-height: 20px; }
  code { background: #1e293b; padding: 3px 6px; border-radius: 4px; font-size: 12px; }
</style>
</head>
<body>
  <h1>❄️ Snowball Chaos Director Deck</h1>
  <div class="sub">Fires live events to Unity UDP <code>127.0.0.1:5006</code><br/>TikFinity / Streamer.bot URL: <code>http://127.0.0.1:8088/trigger?type=snowball&amp;sender=Viewer&amp;count=1</code></div>
  <div class="grid">
    <button class="snow" onclick="fire('snowball', 1)">❄️ Snowball x1</button>
    <button class="gift" onclick="fire('gift', 1)">🎁 Gift Box x1</button>
    <button class="coal" onclick="fire('coal', 1)">🪨 Black Coal x1</button>
    <button class="bliz" onclick="fire('blizzard', 1)">🌨️ Blizzard (x5)</button>
  </div>
  <div id="log">Ready.</div>
  <script>
    async function fire(type, count) {
      const r = await fetch(`/trigger?type=${type}&count=${count}&sender=Director`);
      const j = await r.json();
      document.getElementById('log').textContent = `Sent: ${JSON.stringify(j)}`;
    }
  </script>
</body>
</html>
"""


class EventRouter:
    """Applies keyword/gift rules, per-user cooldowns, and rate limiting -> UDP 5006."""

    def __init__(
        self,
        rules_path: Path,
        udp_ip: str = "127.0.0.1",
        udp_port: int = 5006,
        max_events_per_sec: float = 10.0,
    ) -> None:
        self.udp_target = (udp_ip, udp_port)
        self.sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        self.rules = self._load_rules(rules_path)
        self.max_events_per_sec = max_events_per_sec

        self._user_last_chat: Dict[str, float] = {}
        self._like_accum = 0
        self._window_sec = 0
        self._window_count = 0

    @staticmethod
    def _load_rules(path: Path) -> Dict[str, Any]:
        if path.exists():
            return json.loads(path.read_text(encoding="utf-8"))
        return {
            "chat_keywords": {
                "snowball": ["!snow", "snow"],
                "gift": ["!gift", "gift"],
                "coal": ["!coal", "coal"],
                "blizzard": ["!blizzard"],
            },
            "tiktok_gift_names": {},
            "diamond_tiers": [{"min_diamonds": 1, "type": "snowball", "count": 1}],
            "likes_per_gift": 100,
            "chat_cooldown_per_user_sec": 2.5,
        }

    def emit(self, event_type: str, sender: str = "Viewer", count: int = 1, platform: str = "local") -> bool:
        etype = event_type.lower().strip()
        if etype in ("gift_box", "present"):
            etype = "gift"
        if etype not in VALID_TYPES:
            return False

        now_sec = int(time.monotonic())
        if now_sec != self._window_sec:
            self._window_sec = now_sec
            self._window_count = 0
        if self._window_count >= self.max_events_per_sec:
            return False
        self._window_count += 1

        payload = {
            "type": etype,
            "sender": sender[:32] if sender else "Viewer",
            "count": max(1, min(int(count), 8)),
            "platform": platform,
        }
        raw = json.dumps(payload, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
        self.sock.sendto(raw, self.udp_target)
        print(f"[UDP -> {self.udp_target[0]}:{self.udp_target[1]}] {platform:8s} | {sender:16s} -> {etype} x{payload['count']}")
        return True

    def handle_chat(self, sender: str, text: str, platform: str) -> bool:
        msg = text.strip().lower()
        if not msg:
            return False

        cooldown = float(self.rules.get("chat_cooldown_per_user_sec", 2.5))
        key = f"{platform}:{sender.lower()}"
        now = time.monotonic()
        if (now - self._user_last_chat.get(key, -999.0)) < cooldown:
            return False

        kw_map: Dict[str, List[str]] = self.rules.get("chat_keywords", {})
        for etype, triggers in kw_map.items():
            for trig in triggers:
                t_low = trig.lower()
                if msg == t_low or (len(t_low) >= 2 and t_low in msg):
                    self._user_last_chat[key] = now
                    return self.emit(etype, sender=sender, count=1, platform=platform)
        return False

    def handle_tiktok_gift(self, sender: str, gift_name: str, diamond_count: int, repeat_count: int) -> bool:
        gname = (gift_name or "").strip().lower()
        named: Dict[str, Dict[str, Any]] = self.rules.get("tiktok_gift_names", {})
        if gname in named:
            spec = named[gname]
            return self.emit(spec["type"], sender=sender, count=int(spec.get("count", 1)) * max(1, repeat_count), platform="tiktok")

        total_diamonds = max(1, diamond_count) * max(1, repeat_count)
        for tier in self.rules.get("diamond_tiers", []):
            if total_diamonds >= int(tier["min_diamonds"]):
                return self.emit(tier["type"], sender=sender, count=int(tier.get("count", 1)), platform="tiktok")

        return self.emit("snowball", sender=sender, count=1, platform="tiktok")

    def handle_likes(self, sender: str, count: int, platform: str = "tiktok") -> bool:
        threshold = int(self.rules.get("likes_per_gift", 100))
        if threshold <= 0:
            return False
        self._like_accum += max(1, count)
        if self._like_accum >= threshold:
            self._like_accum %= threshold
            return self.emit("gift", sender=sender, count=1, platform=platform)
        return False


# ---------------------------------------------------------------------------
# 1. HTTP Webhook & Browser Director Deck (TikFinity / Streamer.bot / Local UI)
# ---------------------------------------------------------------------------
async def start_webhook_server(router: EventRouter, host: str, port: int) -> asyncio.AbstractServer:
    async def handle_client(reader: asyncio.StreamReader, writer: asyncio.StreamWriter) -> None:
        try:
            req_line = await asyncio.wait_for(reader.readline(), timeout=3.0)
            if not req_line:
                return
            parts = req_line.decode("utf-8", errors="ignore").strip().split(" ")
            if len(parts) < 2:
                return
            method, raw_target = parts[0].upper(), parts[1]

            content_len = 0
            while True:
                hline = await asyncio.wait_for(reader.readline(), timeout=3.0)
                if not hline or hline in (b"\r\n", b"\n"):
                    break
                hstr = hline.decode("utf-8", errors="ignore").lower()
                if hstr.startswith("content-length:"):
                    content_len = int(hstr.split(":", 1)[1].strip())

            body = b""
            if content_len > 0:
                body = await asyncio.wait_for(reader.readexactly(min(content_len, 65536)), timeout=3.0)

            parsed = urllib.parse.urlparse(raw_target)
            path = parsed.path

            if method == "GET" and path == "/":
                resp_body = DIRECTOR_HTML.encode("utf-8")
                headers = (
                    "HTTP/1.1 200 OK\r\n"
                    "Content-Type: text/html; charset=utf-8\r\n"
                    f"Content-Length: {len(resp_body)}\r\n"
                    "Connection: close\r\n\r\n"
                ).encode("utf-8")
                writer.write(headers + resp_body)
                await writer.drain()
                return

            params = urllib.parse.parse_qs(parsed.query)
            data: Dict[str, Any] = {k: v[0] for k, v in params.items() if v}
            if body:
                try:
                    jbody = json.loads(body.decode("utf-8", errors="ignore"))
                    if isinstance(jbody, dict):
                        data.update(jbody)
                except json.JSONDecodeError:
                    pass

            if path in ("/trigger", "/event", "/webhook"):
                etype = str(data.get("type", "snowball"))
                sender = str(data.get("sender", data.get("username", data.get("user", "Webhook"))))
                count = int(data.get("count", 1))
                platform = str(data.get("platform", "webhook"))
                ok = router.emit(etype, sender=sender, count=count, platform=platform)
                out = json.dumps({"ok": ok, "type": etype, "sender": sender, "count": count}).encode("utf-8")
                status = "200 OK" if ok else "429 Too Many Requests"
            else:
                out = b'{"ok":false,"error":"not_found"}'
                status = "404 Not Found"

            headers = (
                f"HTTP/1.1 {status}\r\n"
                "Content-Type: application/json\r\n"
                "Access-Control-Allow-Origin: *\r\n"
                f"Content-Length: {len(out)}\r\n"
                "Connection: close\r\n\r\n"
            ).encode("utf-8")
            writer.write(headers + out)
            await writer.drain()
        except Exception:
            pass
        finally:
            writer.close()
            try:
                await writer.wait_closed()
            except Exception:
                pass

    server = await asyncio.start_server(handle_client, host, port)
    print(f"[Webhook] Director Deck & TikFinity/Streamer.bot endpoint ready: http://{host}:{port}/")
    return server


# ---------------------------------------------------------------------------
# 2. Twitch Chat Listener (Zero-Token Anonymous IRC over TLS)
# ---------------------------------------------------------------------------
async def run_twitch_irc(router: EventRouter, channel: str, oauth_token: Optional[str] = None) -> None:
    chan = channel.lstrip("#").strip().lower()
    if not chan:
        return

    while True:
        try:
            ssl_ctx = ssl.create_default_context()
            reader, writer = await asyncio.open_connection("irc.chat.twitch.tv", 6697, ssl=ssl_ctx)
            if oauth_token:
                tok = oauth_token if oauth_token.startswith("oauth:") else f"oauth:{oauth_token}"
                nick = chan
            else:
                tok = "SCHMOOPIIE"
                nick = f"justinfan{random.randint(10000, 99999)}"

            writer.write(f"PASS {tok}\r\nNICK {nick}\r\nJOIN #{chan}\r\n".encode("utf-8"))
            await writer.drain()
            print(f"[Twitch] Connected to #{chan} chat (as {nick})")

            while True:
                line_bytes = await reader.readline()
                if not line_bytes:
                    break
                line = line_bytes.decode("utf-8", errors="ignore").strip()
                if line.startswith("PING"):
                    writer.write(b"PONG :tmi.twitch.tv\r\n")
                    await writer.drain()
                    continue

                if "PRIVMSG" in line:
                    # Format: :username!username@username.tmi.twitch.tv PRIVMSG #chan :message
                    prefix, _, msg = line.partition(f"PRIVMSG #{chan} :")
                    sender = prefix.lstrip(":").split("!", 1)[0] or "TwitchViewer"
                    router.handle_chat(sender=sender, text=msg, platform="twitch")
        except asyncio.CancelledError:
            raise
        except Exception as exc:
            print(f"[Twitch] Connection dropped ({exc}); reconnecting in 5s...")
            await asyncio.sleep(5.0)


# ---------------------------------------------------------------------------
# 3. TikTok Live Listener (via TikTokLive library)
# ---------------------------------------------------------------------------
async def run_tiktok_live(router: EventRouter, unique_id: str) -> None:
    try:
        from TikTokLive import TikTokLiveClient
        from TikTokLive.events import CommentEvent, ConnectEvent, DisconnectEvent, GiftEvent, LikeEvent
    except ImportError:
        print(
            "[TikTok] TikTokLive package is not installed in this venv.\n"
            "         Install it with: pip install TikTokLive\n"
            "         (Or on Windows use TikFinity -> http://127.0.0.1:8088/trigger)"
        )
        return

    uid = unique_id if unique_id.startswith("@") else f"@{unique_id}"
    client = TikTokLiveClient(unique_id=uid)

    @client.on(ConnectEvent)
    async def on_connect(event: ConnectEvent) -> None:
        print(f"[TikTok] Connected to {uid} (Room ID: {client.room_id})")

    @client.on(DisconnectEvent)
    async def on_disconnect(_event: DisconnectEvent) -> None:
        print(f"[TikTok] Disconnected from {uid}")

    @client.on(CommentEvent)
    async def on_comment(event: CommentEvent) -> None:
        sender = getattr(event.user, "nickname", None) or getattr(event.user, "unique_id", "TikTokUser")
        router.handle_chat(sender=str(sender), text=str(event.comment), platform="tiktok")

    @client.on(GiftEvent)
    async def on_gift(event: GiftEvent) -> None:
        # Avoid double-counting streakable gifts while streak is still incrementing
        streakable = getattr(event.gift, "streakable", False)
        streaking = getattr(event, "streaking", False)
        if streakable and streaking:
            return
        sender = getattr(event.user, "nickname", None) or getattr(event.user, "unique_id", "TikTokGifter")
        gname = getattr(event.gift, "name", "")
        diamonds = int(getattr(event.gift, "diamond_count", 1) or 1)
        repeat = int(getattr(event, "repeat_count", 1) or 1)
        router.handle_tiktok_gift(sender=str(sender), gift_name=str(gname), diamond_count=diamonds, repeat_count=repeat)

    @client.on(LikeEvent)
    async def on_like(event: LikeEvent) -> None:
        sender = getattr(event.user, "nickname", None) or "TikTokFan"
        cnt = int(getattr(event, "count", 1) or 1)
        router.handle_likes(sender=str(sender), count=cnt, platform="tiktok")

    print(f"[TikTok] Connecting to live room {uid} ...")
    while True:
        try:
            await client.start()
            break
        except asyncio.CancelledError:
            raise
        except Exception as exc:
            print(f"[TikTok] Connection error ({exc}); retrying in 8s...")
            await asyncio.sleep(8.0)


# ---------------------------------------------------------------------------
# Demo Auto-Stream Mode (for testing full chaos loop without going live)
# ---------------------------------------------------------------------------
async def run_demo_traffic(router: EventRouter, interval: float = 2.2) -> None:
    print(f"[Demo] Simulating overseas Christmas chat & gifts every {interval:.1f}s...")
    fake_users = ["SnowQueen99", "SantaSlayer", "ElfMode", "FrostyGG", "RudolphTV", "NoelVibes"]
    sample_actions = [
        ("chat", "!snow"),
        ("chat", "merry christmas 🎁"),
        ("gift", ("Rose", 1, 1)),
        ("chat", "!coal"),
        ("gift", ("Doughnut", 30, 1)),
        ("chat", "!blizzard"),
    ]
    while True:
        await asyncio.sleep(interval)
        user = random.choice(fake_users)
        kind, payload = random.choice(sample_actions)
        if kind == "chat":
            router.handle_chat(sender=user, text=str(payload), platform="demo")
        else:
            gname, diam, rep = payload  # type: ignore[misc]
            router.handle_tiktok_gift(sender=user, gift_name=gname, diamond_count=diam, repeat_count=rep)


# ---------------------------------------------------------------------------
# Main CLI
# ---------------------------------------------------------------------------
def parse_args() -> argparse.Namespace:
    default_rules = Path(__file__).resolve().parent / "gift_rules.json"
    p = argparse.ArgumentParser(description="Snowball Chaos Danmaku & Gift -> Unity UDP 5006 Bridge")
    p.add_argument("--tiktok", type=str, default="", help="TikTok creator handle (e.g. @yourhandle)")
    p.add_argument("--twitch", type=str, default="", help="Twitch channel name (e.g. yourchannel)")
    p.add_argument("--twitch-token", type=str, default="", help="Optional Twitch OAuth token (not required for chat)")
    p.add_argument("--webhook-host", type=str, default="127.0.0.1", help="Local webhook/Director UI bind host")
    p.add_argument("--webhook-port", type=int, default=8088, help="Local webhook/Director UI port (0 to disable)")
    p.add_argument("--udp-ip", type=str, default="127.0.0.1", help="Unity UDP target IP")
    p.add_argument("--udp-port", type=int, default=5006, help="Unity UDP target port")
    p.add_argument("--rules", type=str, default=str(default_rules), help="Path to gift_rules.json")
    p.add_argument("--max-rate", type=float, default=10.0, help="Max UDP events per second (anti-flood)")
    p.add_argument("--demo", action="store_true", help="Run simulated overseas viewers & gifts for local testing")
    return p.parse_args()


async def async_main(args: argparse.Namespace) -> None:
    router = EventRouter(
        rules_path=Path(args.rules),
        udp_ip=args.udp_ip,
        udp_port=args.udp_port,
        max_events_per_sec=args.max_rate,
    )

    tasks: List[asyncio.Task[Any]] = []
    server: Optional[asyncio.AbstractServer] = None

    if args.webhook_port > 0:
        server = await start_webhook_server(router, args.webhook_host, args.webhook_port)

    if args.twitch:
        tasks.append(asyncio.create_task(run_twitch_irc(router, args.twitch, args.twitch_token or None)))

    if args.tiktok:
        tasks.append(asyncio.create_task(run_tiktok_live(router, args.tiktok)))

    if args.demo:
        tasks.append(asyncio.create_task(run_demo_traffic(router)))

    if not tasks and server is None:
        print("Nothing enabled. Pass --tiktok @handle, --twitch channel, --demo, or keep --webhook-port 8088.")
        return

    print(f"[Ready] Forwarding stream triggers -> UDP {args.udp_ip}:{args.udp_port} (Ctrl+C to stop)")
    try:
        if tasks:
            await asyncio.gather(*tasks)
        elif server is not None:
            await server.serve_forever()
    finally:
        if server is not None:
            server.close()
            await server.wait_closed()


def main() -> int:
    args = parse_args()
    try:
        asyncio.run(async_main(args))
    except KeyboardInterrupt:
        print("\n[Shutdown] Danmaku bridge stopped.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
