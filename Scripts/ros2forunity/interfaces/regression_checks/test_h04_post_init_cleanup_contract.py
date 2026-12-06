import unittest

from Scripts.ros2forunity.interfaces.regression_checks.test_h04_native_registration_phase_contract import packaged_context_lifecycle


class H04PostInitCleanupTests(unittest.TestCase):
    """Check the release context's ownership transaction on initialization failure."""

    def test_constructor_post_init_failure_has_cleanup_boundary(self):
        """A rejected loaded middleware reaches native cleanup before the exception escapes."""
        for distro in ("humble", "jazzy", "lyrical"):
            with self.subTest(distro=distro):
                source = packaged_context_lifecycle(distro)
                constructor = source.split("internal ROS2ForUnity()", 1)[1].split("private static void ThrowIfUninitialized", 1)[0]
                validation = constructor.index("ValidateStandaloneRmw(rmwImpl);")
                self.assertLess(constructor.index("Ros2cs.Init();"), validation)
                self.assertLess(validation, constructor.index("catch", validation))
                cleanup = constructor.split("catch", 1)[1].split("throw;", 1)[0]
                self.assertIn("CompleteNativeShutdownLocked();", cleanup)
                native = source.split("private static void CompleteNativeShutdownLocked()", 1)[1].split("private static bool QueueNativeShutdownRetriesLocked", 1)[0]
                self.assertIn("TryReleaseNativeContextLocked()", native)
                self.assertIn("Ros2cs.TryShutdown(out error)", source)

    def test_lifecycle_flags_are_not_left_owned_on_validation_failure(self):
        """Publish ownership only after validating the actual loaded middleware."""
        for distro in ("humble", "jazzy", "lyrical"):
            with self.subTest(distro=distro):
                source = packaged_context_lifecycle(distro)
                constructor = source.split("internal ROS2ForUnity()", 1)[1].split("private static void ThrowIfUninitialized", 1)[0]
                native_init = constructor.index("Ros2cs.Init();")
                validation = constructor.index("ValidateStandaloneRmw(rmwImpl);", native_init)
                catch = constructor.index("catch", validation)
                for assignment in ("lifecycleState = LifecycleState.Initialized;", "referenceCount = 1;", "ownsReference = true;"):
                    self.assertIn(assignment, constructor[validation:catch])
                    self.assertNotIn(assignment, constructor[native_init:validation])
                native = source.split("private static void CompleteNativeShutdownLocked()", 1)[1]
                self.assertLess(native.index("lifecycleState = LifecycleState.NativeShutdownPending;"), native.index("TryReleaseNativeContextLocked()"))


if __name__ == "__main__":
    unittest.main()
