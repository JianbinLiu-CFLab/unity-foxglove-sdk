"""Tests of the tool that moves a user project from FoxRun to Terun."""

from __future__ import annotations

import contextlib
import importlib.util
import io
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]
TOOL = ROOT / "Packages" / "dev.unity2foxglove.sdk" / "Tools~" / "foxrun_to_terun.py"

DEMO = '''// A demo of FoxRunFlow.
#define DEMO
#pragma warning disable FOXRUN012, FOXSERVICE003
using System;
using Unity.FoxgloveSDK.Components;
using static Unity.FoxgloveSDK.Components.FoxRunFlow;
using Policy = Unity.FoxgloveSDK.Components.FoxRunPolicy;

namespace My.FoxRun
{
    public partial class MyFoxRunDemo
    {
        [SerializeField, FoxRun("/foxrun/speed", Policy = FoxRunPolicy.Change)] private float _foxRunSpeed;
        [field: FoxRun("/x")] public float X { get; set; }
        [Unity.FoxgloveSDK.Components.FoxRun("/y", Flow = Unity.FoxgloveSDK.Components.FoxRunFlow.Subscribe)] private int _y;
        private FoxRunStream<int> _stream = new FoxRunStream<int>(new FoxRunStreamOptions());
        [FoxService("/reset")] public Reply Reset(Request r) => new Reply();

        private void Update()
        {
            FoxRun_Publish_foxRunSpeed();
            var FoxRunMine = $"{FoxRunFlow.Publish} of {{FoxRunFlow}} FoxRunFlow";
            Debug.Log("[FoxRun] " + @"C:\\FoxRun\\" + FoxRunMine + '"');
#if UNITY2FOXGLOVE_FOXRUN_CUSTOM_ROS2
            new unity2foxglove_foxrun_interfaces_v1.msg.State().Foxrun_origin_id = 1;
#endif
        }
    }

    [FoxRunMessage] public sealed class Reply { [FoxRunField(1)] public int Value; }
}
'''
DEMO_AFTER = '''// A demo of TerunFlow.
#define DEMO
#pragma warning disable TERUN012, TERUNSERVICE003
using System;
using Terun;
using Unity.FoxgloveSDK.Components;
using static Terun.TerunFlow;
using Policy = Terun.TerunPolicy;

namespace My.FoxRun
{
    public partial class MyFoxRunDemo
    {
        [SerializeField, Terun("/foxrun/speed", Policy = TerunPolicy.Change)] private float _foxRunSpeed;
        [field: Terun("/x")] public float X { get; set; }
        [global::Terun.Terun("/y", Flow = global::Terun.TerunFlow.Subscribe)] private int _y;
        private TerunStream<int> _stream = new TerunStream<int>(new TerunStreamOptions());
        [TerunService("/reset")] public Reply Reset(Request r) => new Reply();

        private void Update()
        {
            Terun_Publish_foxRunSpeed();
            var FoxRunMine = $"{TerunFlow.Publish} of {{FoxRunFlow}} FoxRunFlow";
            Debug.Log("[FoxRun] " + @"C:\\FoxRun\\" + FoxRunMine + '"');
#if TERUN_CUSTOM_ROS2
            new terun_interfaces_v1.msg.State().Terun_origin_id = 1;
#endif
        }
    }

    [TerunMessage] public sealed class Reply { [TerunField(1)] public int Value; }
}
'''
GIT = "https://example.com/x.git?path=/Packages/"
FILES = {
    "Assets/Scripts/Demo.cs": (DEMO, DEMO_AFTER),
    "Assets/Scripts/NoImport.cs": (
        'using UnityEngine;\r\nnamespace Unity.FoxgloveSDK.Components.Mine\r\n{ class A { [FoxRun("/a")] int a; } }\r\n',
        'using Terun;\r\nusing UnityEngine;\r\nnamespace Unity.FoxgloveSDK.Components.Mine\r\n{ class A { [Terun("/a")] int a; } }\r\n',
    ),
    "Assets/Scripts/Mark.cs": (
        "\ufeffusing Unity.FoxgloveSDK.Components;\nclass M\u00e4rz { FoxRunFlow Flow; }\n",
        "\ufeffusing Terun;\nusing Unity.FoxgloveSDK.Components;\nclass M\u00e4rz { TerunFlow Flow; }\n",
    ),
    "Assets/Scripts/Other.cs": ('class Other { string FoxRunText = "FoxRun"; }\n',) * 2,
    "Assets/Scripts/Own.cs": ("class MyFoxRun { } // FoxRun\n",) * 2,
    "Assets/Scripts/My.asmdef": (
        '{"references":["Unity2Foxglove.FoxRun.CustomRos2Typesupport","My.FoxRun"]}',
        '{"references":["Terun.CustomRos2Typesupport","My.FoxRun"]}',
    ),
    "Assets/csc.rsp": ("-define:UNITY2FOXGLOVE_FOXRUN_CUSTOM_ROS2", "-define:TERUN_CUSTOM_ROS2"),
    "Assets/Scripts/Generated/Demo_FoxRun.g.cs": ("old", None),
    "Assets/Scripts/Generated/Demo_FoxRun.g.cs.meta": ("old", None),
    "Assets/FoxRun_link.xml": ("old", None),
    "Assets/Evidence/FoxRun/foxrun.manifest.json": ("old", None),
    "Assets/Evidence/FoxRun.meta": ("old", None),
    "Assets/Mine/FoxRun/data.json": ("mine",) * 2,
    "Packages/com.me.tools/T.cs": (
        "class T { Unity.FoxgloveSDK.Components.FoxRunEncoding e; }\n",
        "class T { global::Terun.TerunEncoding e; }\n",
    ),
    "Packages/dev.unity2foxglove.sdk/Runtime/S.cs": ("class S { FoxRunFlow f; }\n",) * 2,
    "Packages/manifest.json": (
        f'{{\n"dev.unity2foxglove.foxrun.ros2.interfaces": "{GIT}dev.unity2foxglove.foxrun.ros2.interfaces#v1.10.0",\n'
        '"dev.unity2foxglove.foxrun.ros2.interfaces.typesupport.jazzy.win64": "file:../missing"\n}',
        f'{{\n"dev.terun.ros2.interfaces": "{GIT}dev.terun.ros2.interfaces#v1.10.0",\n'
        '"dev.unity2foxglove.foxrun.ros2.interfaces.typesupport.jazzy.win64": "file:../missing"\n}',
    ),
    "ProjectSettings/ProjectSettings.asset": ("Standalone: A;UNITY2FOXGLOVE_FOXRUN_CUSTOM_ROS2;B", "Standalone: A;TERUN_CUSTOM_ROS2;B"),
    "ProjectSettings/Unity2FoxgloveSchemaEvidenceSettings.asset": ("  _currentEvidenceRoot: Assets/Evidence\n",) * 2,
    "ProjectSettings/FoxRunRos2InterfacePackageSettings.asset": ("  _initialRosPackageName: unity2foxglove_foxrun_interfaces_v1\n", None),
}
LAYOUT = '{"configById":{"FoxRun Publish.FoxRunPublish!3ab":{"topic":"/foxrun/x"}},"layout":"FoxRun Publish.FoxRunPublish!3ab"}'
LAYOUT_AFTER = LAYOUT.replace("FoxRun Publish.FoxRunPublish", "Terun Publish.TerunPublish")


def load_migration_tool():
    """Import the tool from the package, where its folder is not a Python package."""

    spec = importlib.util.spec_from_file_location("foxrun_to_terun", TOOL)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class FoxRunToTerunTests(unittest.TestCase):
    """Run the tool on a small project."""

    def setUp(self) -> None:
        """Write the project of version 1.9."""

        self.tool = load_migration_tool()
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.project = Path(folder.name).resolve() / "Project"
        for name, (before, _) in FILES.items():
            path = self.project / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(before.encode("utf-8"))
        self.layout = self.project.parent / "layout.json"
        self.layout.write_text(LAYOUT, encoding="utf-8")

    def run_tool(self, *arguments: str) -> str:
        """Run the command line and return its output."""

        output = io.StringIO()
        with contextlib.redirect_stdout(output):
            self.assertEqual(0, self.tool.main([str(self.project), "--layout", str(self.layout), *arguments]))
        return output.getvalue()

    def files(self) -> dict[str, bytes]:
        """Return every file of the project without the backup."""

        return {
            path.relative_to(self.project).as_posix(): path.read_bytes()
            for path in self.project.rglob("*")
            if path.is_file() and self.tool.BACKUP not in path.parts
        }

    def test_preview_writes_nothing(self) -> None:
        """Without --apply the project stays as it is."""

        before = self.files()
        self.assertIn("would change  Assets/Scripts/Demo.cs", self.run_tool())
        self.assertEqual(before, self.files())
        self.assertFalse((self.project / self.tool.BACKUP).exists())

    def test_apply_changes_only_names_of_the_packages(self) -> None:
        """The project uses the new names and keeps the names and texts of the user."""

        output = self.run_tool("--apply")
        expected = {name: after.encode("utf-8") for name, (_, after) in FILES.items() if after is not None}
        expected["ProjectSettings/TerunRos2InterfacePackageSettings.asset"] = b"  _initialRosPackageName: terun_interfaces_v1\n"
        self.assertEqual(expected, self.files())
        self.assertFalse((self.project / "Assets" / "Evidence" / "FoxRun").exists())
        self.assertEqual(LAYOUT_AFTER, self.layout.read_text(encoding="utf-8"))
        self.assertIn("replace this entry", output)

    def test_only_texts_with_the_old_name_need_a_look(self) -> None:
        """A text can name something of the packages. Own names and comments cannot."""

        checks = [line for line in self.run_tool().splitlines() if line.startswith("check:") and ".cs" in line]
        self.assertEqual(
            [
                "check:  Assets/Scripts/Demo.cs: a text still has the old name, line 14, 23, 24",
                "check:  Assets/Scripts/Other.cs: a text still has the old name, line 1",
            ],
            checks,
        )

    def test_backup_holds_the_old_files(self) -> None:
        """Every changed, deleted and moved file can be restored."""

        before = self.files()
        self.run_tool("--apply")
        after = self.files()
        backup = next((self.project / self.tool.BACKUP).iterdir())
        saved = {path.relative_to(backup).as_posix(): path.read_bytes() for path in backup.rglob("*") if path.is_file()}
        self.assertEqual(LAYOUT.encode("utf-8"), saved.pop("layouts/layout.json"))
        self.assertEqual({name: data for name, data in before.items() if after.get(name) != data}, saved)

    def test_second_run_changes_nothing(self) -> None:
        """The tool can run again."""

        self.run_tool("--apply")
        after = self.files()
        self.assertIn("Nothing to change.", self.run_tool("--apply"))
        self.assertEqual(after, self.files())

    def test_apply_stops_while_unity_is_open(self) -> None:
        """Unity holds a lock file in Temp."""

        lock = self.project / "Temp" / "UnityLockfile"
        lock.parent.mkdir()
        lock.touch()
        before = self.files()
        with contextlib.redirect_stderr(io.StringIO()), self.assertRaises(SystemExit):
            self.run_tool("--apply")
        self.assertEqual(before, self.files())


if __name__ == "__main__":
    unittest.main()
