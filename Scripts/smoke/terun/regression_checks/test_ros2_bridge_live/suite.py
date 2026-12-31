from __future__ import annotations
import asyncio
import sys
from Scripts.smoke.terun.ros2_bridge_live_peer import wire_codec as _foxglove_actor
from .runtime import *
_PHASE192_FACADE_FILE = __import__("pathlib").Path(__file__).resolve().parents[1] / "test_ros2_bridge_live.py"
__file__ = str(_PHASE192_FACADE_FILE)
del _PHASE192_FACADE_FILE
class Phase186BridgeLiveTests(_Phase186BridgeLiveTests_support, _Phase186BridgeLiveTests_fixtures, _Phase186BridgeLiveTests_validation, _Phase186BridgeLiveTests_runtime, unittest.TestCase):
    """Group checks for phase186 bridge live tests."""
    pass


class FoxgloveReceiveDeadlineTests(unittest.IsolatedAsyncioTestCase):
    """Exercise channel discovery and message delivery against one actor deadline."""

    async def receive_fanout(self, arrivals):
        """Run the Foxglove client with packets arriving at the specified times."""
        topic = "/fanout"
        advertise = json.dumps({"op": "advertise", "channels": [{"topic": topic, "id": 3}]})
        data = struct.pack("<BIQ", _foxglove_actor.FOXGLOVE_MESSAGE_OPCODE, 186001, 1) + b"x"
        socket = mock.AsyncMock()
        socket.recv.side_effect = [advertise, data, data]
        now = 0.0
        times = iter(arrivals)

        async def wait_for_packet(read, timeout):
            """Advance the test clock to the packet arrival or the receive deadline."""
            nonlocal now
            arrival = next(times)
            if arrival > now + timeout:
                now += timeout
                read.close()
                raise asyncio.TimeoutError()
            now = arrival
            return await read

        runner = mock.Mock(wraps=asyncio, wait_for=wait_for_packet, TimeoutError=asyncio.TimeoutError)
        websockets = types.SimpleNamespace(connect=mock.AsyncMock(return_value=socket))
        with mock.patch.dict(sys.modules, {"websockets": websockets}), \
             mock.patch.object(_foxglove_actor, "asyncio", runner), \
             mock.patch.object(_foxglove_actor, "time", types.SimpleNamespace(monotonic=lambda: now)), \
             mock.patch.object(_foxglove_actor, "_write_actor_document"), \
             mock.patch.object(_foxglove_actor, "_wait_for_unity_ready"):
            try:
                return await _foxglove_actor._run_foxglove_async({
                    "foxgloveHost": "127.0.0.1", "foxglovePort": 1234,
                    "topics": [topic], "caseId": "fanout-fairness-health",
                })
            finally:
                socket.close.assert_awaited_once()

    async def test_delayed_advertisement_and_samples_within_actor_deadline_count(self):
        """Accept both samples when their arrival times fall inside the deadline."""
        result = await self.receive_fanout([8, 20, 299])
        self.assertEqual({"/fanout": 2}, result["messageCounts"])

    async def test_missing_second_sample_at_actor_deadline_fails(self):
        """Reject an incomplete subscription when the second sample arrives late."""
        with self.assertRaisesRegex(_foxglove_actor.LiveActorFailure, "did not deliver every fanout topic"):
            await self.receive_fanout([1, 299, 301])


__all__ = [name for name in globals() if not name.startswith("__")]
