from pathlib import Path
import unittest


ROOT = Path(__file__).resolve().parents[4]


def packaged_context_lifecycle(distro: str) -> str:
    """Read the release context partial that owns native registration and rollback."""
    package = ROOT / "Packages" / f"dev.unity2foxglove.ros2forunity.runtime.{distro}.win64"
    lifecycle = package / "Runtime/Ros2ForUnity/Scripts/Decomposed/ROS2ForUnity/ROS2ForUnity.Lifecycle.cs"
    return lifecycle.read_text(encoding="utf-8")


class H04LateRegistrationTests(unittest.TestCase):
    """Check when custom plugins may register against a standalone context."""

    def test_jazzy_and_lyrical_seal_before_init_and_reset_after_shutdown(self):
        """Seal before native initialization and reopen only after a completed release."""
        for distro in ("jazzy", "lyrical"):
            with self.subTest(distro=distro):
                source = packaged_context_lifecycle(distro)
                constructor = source.split("internal ROS2ForUnity()", 1)[1].split("private static void ThrowIfUninitialized", 1)[0]
                self.assertLess(constructor.index("SealNativeLibraryRegistration();"), constructor.index("Ros2cs.Init();"))
                release = source.split("private static NativeReleaseResult TryReleaseNativeContextLocked()", 1)[1]
                self.assertLess(release.index("Ros2cs.TryShutdown(out error)"), release.index("ResetNativeLibraryRegistration();"))
                self.assertRegex(release, r"if \(lifecycleState == LifecycleState\.Uninitialized\)\s*\{\s*Ros2ForUnityNativePluginBootstrap\.ResetNativeLibraryRegistration\(\);")

    def test_init_failure_resets_registration_phase(self):
        """A failed attempt keeps registration sealed until native release succeeds."""
        for distro in ("jazzy", "lyrical"):
            with self.subTest(distro=distro):
                source = packaged_context_lifecycle(distro)
                constructor = source.split("Ros2cs.Init();", 1)[1].split("private static void ThrowIfUninitialized", 1)[0]
                self.assertIn("CompleteNativeShutdownLocked();", constructor.split("catch", 1)[1].split("throw;", 1)[0])
                self.assertEqual(1, source.count("ResetNativeLibraryRegistration();"))
                release = source.split("private static NativeReleaseResult TryReleaseNativeContextLocked()", 1)[1]
                reset = release.index("ResetNativeLibraryRegistration();")
                self.assertRegex(release[:reset], r"if \(result == NativeReleaseResult\.RetryableFailure\)\s*\{[^{}]*return result;")
                self.assertIn("LifecycleState.ShutdownFailed", release[:reset])


if __name__ == "__main__":
    unittest.main()
