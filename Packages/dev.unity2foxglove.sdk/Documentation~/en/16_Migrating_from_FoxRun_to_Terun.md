# 16. Migrating from FoxRun to Terun

Version 1.10.0 renames FoxRun to Terun (**te**lemetry **run**). Code of version 1.9 does not compile until you rename it, and there are no aliases for the old names. A small tool does the work for you. You do this once.

## Upgrade a project

1. Commit or copy your project and close Unity.
2. Set all Unity2Foxglove packages in `Packages/manifest.json` to version 1.10.0.
3. Look at the changes. The tool needs Python 3.8 or later:

   ```bash
   python foxrun_to_terun.py "path/to/your/project"
   ```

   The file is in the `Tools~` folder of the package `dev.unity2foxglove.sdk`. If you install packages with a Git URL, download it from the repository: `Packages/dev.unity2foxglove.sdk/Tools~/foxrun_to_terun.py`.
4. Run the same command with `--apply`. The old files are copied to `TerunMigrationBackup` in the project folder.
5. Read the lines that start with `check:`. They name what you have to do or look at yourself. A text in your code that still has the old name is either your own, such as a label or a topic, or it names something of the packages, such as a ROS 2 type.
6. Open Unity. It writes the generated files again under the new names.

The tool renames only names that the packages declare. Your classes, namespaces, data types and topic names stay as they are, also when they contain `FoxRun`. You can run it again at any time. A second run changes nothing.

Scenes and prefabs need no change. The Manager reads the settings of version 1.9 under their old names, and Unity saves them under the new ones.

## New names

| Version 1.9 | Version 1.10 |
|---|---|
| `[FoxRun]`, `[FoxRunMessage]`, `[FoxRunField]` | `[Terun]`, `[TerunMessage]`, `[TerunField]` |
| `[FoxService]` | `[TerunService]` |
| `FoxRunFlow`, `FoxRunPolicy`, `FoxRunEncoding`, `FoxRunStream<T>` and all other `FoxRun…` types | `TerunFlow`, `TerunPolicy`, `TerunEncoding`, `TerunStream<T>`, `Terun…` |
| `FoxRun_Publish_name()`, `FoxRun_Apply_name()` | `Terun_Publish_name()`, `Terun_Apply_name()` |
| Diagnostics `FOXRUN…`, `FOXSERVICE…` | `TERUN…`, `TERUNSERVICE…` |
| Scripting defines `UNITY2FOXGLOVE_FOXRUN_…` | `TERUN_…` |
| Files `*_FoxRun.g.cs`, `Assets/Generated/FoxRun`, `Assets/FoxRun_link.xml` | `*_Terun.g.cs`, `Assets/Generated/Terun`, `Assets/Terun_link.xml` |
| Package `dev.unity2foxglove.foxrun.ros2.interfaces` | `dev.terun.ros2.interfaces` |
| ROS 2 package `unity2foxglove_foxrun_interfaces_v1` | `terun_interfaces_v1` |
| Foxglove panel `FoxRun Publish` | `Terun Publish` |

The types that you write in your own code moved to the namespace `Terun`: the attributes, `TerunEncoding`, `TerunFlow`, `TerunPolicy`, the delivery options and `TerunStream` with its options. Add `using Terun;` to files that use them. All other types keep their namespace.

## Without Python

Replace the names of the table by hand, add `using Terun;`, and delete the generated files listed above before you open Unity. In `ProjectSettings`, rename `FoxRunRos2InterfacePackageSettings.asset` to `TerunRos2InterfacePackageSettings.asset`.

## Old recordings

MCAP files of version 1.9 still replay and open in version 1.10. New recordings contain the new names, which version 1.9 does not know.

## Foxglove panel and layouts

Install the new extension `terun-publish-panel` and remove `foxrun-publish-panel`. Export your layout and pass it to the tool, then import the changed file:

```bash
python foxrun_to_terun.py "path/to/your/project" --layout layout.json --apply
```

## ROS 2

- The old and the new interfaces cannot talk to each other. Upgrade Unity and all other nodes that use the generated interfaces at the same time.
- If you generated interfaces for your own data types, delete the old interface package, generate it again, and build the type support and your other nodes with it.
- Bags recorded with the old interfaces hold the old type names. New nodes cannot subscribe to them directly.
- Launch remappings and SROS 2 policies that name the old nodes or topics need the new names.
