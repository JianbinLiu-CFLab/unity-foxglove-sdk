"""Regression checks for smoke helper failure handling."""

from __future__ import annotations

from pathlib import Path

from .bridge_phase_tests import BridgePhaseTests
from .foundation import *
from .asset_fetch_tests import AssetFetchTests
from .rviz_launcher_tests import RvizLauncherTests
from .replay_acceptance_tests import ReplayAcceptanceTests
from .tls_mcap_tests import TlsMcapProbeTests
from .transport_core_tests import CoreTransportTests


class CoreSmokeScriptTests(
    CoreTransportTests,
    ReplayAcceptanceTests,
    TlsMcapProbeTests,
    AssetFetchTests,
    RvizLauncherTests,
    BridgePhaseTests,
    unittest.TestCase,
):
    """Regression coverage for smoke helper failure handling."""

    def test_source_uses_named_split_package(self) -> None:
        """Require this suite to keep one named package with a runnable entrypoint."""
        module = __import__(
            "Scripts.smoke.test_core_smoke_scripts",
            fromlist=["__file__"],
        )
        package = Path(module.__file__).with_suffix("")
        self.assertTrue(package.is_dir())
        self.assertTrue((package / "__main__.py").is_file())


__all__ = ["CoreSmokeScriptTests"]
