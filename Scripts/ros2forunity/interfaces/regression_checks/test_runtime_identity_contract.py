import pathlib
import unittest
ROOT = pathlib.Path(__file__).resolve().parents[4]
SELECTOR = ROOT / 'Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeSelection.cs'
SELECTOR_PARTIALS = (
    'Ros2ForUnityRuntimeSelection.Communication.cs',
    'Ros2ForUnityRuntimeSelection.RestartPolicy.cs',
    'Ros2ForUnityRuntimeSelection.Discovery.cs',
    'Ros2ForUnityRuntimeSelection.Manifest.cs',
)
SELECTOR_HELPERS = (
    'Ros2ForUnityEditorEnvironmentLease.cs',
)

def selector_text():
    """Read the facade and its registered runtime-selection sections."""
    editor_dir = SELECTOR.parent
    actual = tuple(sorted(path.name for path in editor_dir.glob('Ros2ForUnityRuntimeSelection.*.cs')))
    expected = tuple(sorted(SELECTOR_PARTIALS))
    if actual != expected:
        raise AssertionError(f'Unexpected runtime-selection sections: {actual!r}')
    return SELECTOR.read_text(encoding='utf-8') + ''.join(
        (editor_dir / name).read_text(encoding='utf-8') for name in (*SELECTOR_PARTIALS, *SELECTOR_HELPERS)
    )

class H04RuntimeIdentityContractTests(unittest.TestCase):
    """R4.1 regression contract."""

    def test_descriptor_binds_manifest_identity_to_package_suffix(self):
        """R4.1 regression contract."""
        text = selector_text()
        self.assertIn('capabilities.RosDistro', text)
        self.assertIn('packageRosDistro', text)
        self.assertIn('StringComparison.OrdinalIgnoreCase', text)
        self.assertIn('capabilities.Platform', text)
        self.assertIn('packagePlatform', text)

    def test_fastdds_mode_requires_native_rmw_payload(self):
        """R4.1 regression contract."""
        text = selector_text()
        self.assertIn('FastDdsRmwImplementation', text)
        self.assertIn('"rmw_fastrtps_cpp"', text)
        self.assertIn('WindowsNativePluginRelativeDirectory', text)
        self.assertIn('HasNativeLibrary', text)
if __name__ == '__main__':
    unittest.main()
