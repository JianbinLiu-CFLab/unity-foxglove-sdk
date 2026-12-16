# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Record camera WebSocket frames during the manual Windows endpoint matrix."""

import asyncio
from pathlib import Path
import struct
import sys
import traceback

import websockets

from Scripts.smoke.websocket.topic_rate_probe import FOXGLOVE_SUBPROTOCOL, subscribe, wait_for_channel


async def receive(root: Path, port: str, topic: str) -> None:
    """Subscribe to one advertised image topic and retain each timestamp and payload."""
    async with websockets.connect(
        f"ws://127.0.0.1:{port}", subprotocols=[FOXGLOVE_SUBPROTOCOL], proxy=None,
        close_timeout=1, ping_interval=None,
    ) as ws:
        if ws.subprotocol != FOXGLOVE_SUBPROTOCOL:
            raise RuntimeError("Unexpected WebSocket subprotocol")
        channel = await wait_for_channel(ws, topic, 12)
        if channel.encoding != "protobuf":
            raise RuntimeError(f"Expected a protobuf camera channel, got {channel}")
        await subscribe(ws, channel.channel_id, 99)
        (root / "subscribed").write_text(topic, encoding="utf-8")
        try:
            async for frame in ws:
                if isinstance(frame, str) or not frame or frame[0] != 1:
                    continue
                _, subscription, stamp = struct.unpack_from("<BIQ", frame)
                if subscription != 99 or not stamp or len(frame) <= 13:
                    raise RuntimeError("Invalid camera MessageData header")
                with (root / f"{stamp}.proto").open("xb") as stream:
                    stream.write(frame[13:])
        except websockets.ConnectionClosed:
            return


async def monitor(root: Path) -> None:
    """Track one connection per scene, including the cases that stop the listener."""
    active = {}
    try:
        while not (root / "matrix-done").exists():
            for path in root.glob("*/socket.txt"):
                if path in active:
                    continue
                port, topic = path.read_text(encoding="utf-8-sig").splitlines()
                if not port.isdecimal() or not 0 < int(port) < 65536 or not topic.startswith("/probe_"):
                    raise ValueError(f"Unexpected loopback target in {path}")
                active[path] = asyncio.create_task(receive(path.parent, port, topic))
            for job in active.values():
                if job.done():
                    job.result()
            await asyncio.sleep(0.05)
    finally:
        for job in active.values():
            job.cancel()
        results = await asyncio.gather(*active.values(), return_exceptions=True)
        for result in results:
            if isinstance(result, Exception):
                raise result


if __name__ == "__main__":
    try:
        asyncio.run(monitor(Path(sys.argv[1])))
    except Exception:
        (Path(sys.argv[1]) / "receiver-error.txt").write_text(traceback.format_exc(), encoding="utf-8")
        raise
