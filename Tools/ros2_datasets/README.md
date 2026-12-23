# ROS 2 Dataset Tools

Convert recorded ROS 1 bags for ROS 2 Jazzy, and play them as if the sensors
were online.

- `convert_bag.py` turns a ROS 1 `.bag` file into a ROS 2 bag with MCAP storage.
  It does not need a ROS installation.
- `play_and_rviz.py` plays a ROS 2 bag with the Windows Jazzy runtime and can
  open RViz2. It needs only Python and `ros2-windows/ros2_jazzy`.

Bags belong in the [datasets folder](../../datasets/README.md).

## Set Up the Converter

Use Python 3.12 or newer. Run this once from the repository root:

```powershell
python -m venv build/ros2-datasets-venv
build/ros2-datasets-venv/Scripts/python.exe -m pip install -r Tools/ros2_datasets/requirements.txt
```

Use the Python of this environment for `convert_bag.py`:

```powershell
build/ros2-datasets-venv/Scripts/Activate.ps1
```

Do not use the Python that comes with ROS 2 Jazzy; it lacks packages that the
converter needs.

## Convert

```powershell
python Tools/ros2_datasets/convert_bag.py --src <name>.bag --dry-run
python Tools/ros2_datasets/convert_bag.py --src <name>.bag --duration-sec 15
python Tools/ros2_datasets/convert_bag.py --src <name>.bag
```

The dry run converts every message without writing a bag, so it finds problems
that would stop the real conversion. The other commands write `<name>_15s/` and
`<name>/`.

Useful options:

| Option | Effect |
| --- | --- |
| `--topics /a /b` | Convert only these topics |
| `--topic-remap /old=/new` | Rename a topic; repeat it for more topics |
| `--keep-raw-image` | Also write the uncompressed images, for example to view them in RViz2 |
| `--camera-frame-id <frame>` | Set the `frame_id` of images that have none |
| `--drop-zero-points` | Remove empty and invalid Livox points |
| `--dst <folder>` | Choose the output folder |
| `--overwrite` | Replace an existing converted bag |
| `--report-json <file>.json` | Save message counts, frames, and warnings |

What the converter keeps and changes:

- Message headers, values, and recording times stay the same. Messages are
  written in recording order.
- A leading `/` is removed from frame names, because ROS 2 transforms reject it.
- Static transforms on `/tf_static` are always kept, also with
  `--duration-sec`, and reach programs that start late.
- Livox points keep all their data in a 24-byte layout: `x`, `y`, `z`,
  `intensity`, `t` (time offset in nanoseconds), `reflectivity`, `tag`, `line`.
- Topics with other message types are skipped and listed.

`--overwrite` replaces only bags that this tool has written, never your own
ROS 2 recordings. While it works, the tool uses two folders next to the output:

- `.<name>.partial` holds the new bag until it is complete. Only one run at a
  time can write the same bag.
- `.<name>.old` holds the bag that is being replaced. It is deleted after the new
  bag is in place.

If a run is stopped, these folders can stay behind. The next run does not touch
them and tells you what to do.

### Warnings

Every message is checked. A warning shows how many messages are affected and
describes the first one.

| ID | Meaning |
| --- | --- |
| `RAW_IMAGE_TO_COMPRESSED` | A raw image topic is written as JPEG on `<topic>/compressed` |
| `EMPTY_FRAME_ID` | The messages do not name a frame |
| `ZERO_IMU_ORIENTATION_WITH_ZERO_COV` | The IMU orientation is all zero but marked as available. Check its length before you normalize it |
| `HEADER_VS_BAG_CLOCK_OFFSET` | The sensor clock and the recording clock differ by more than a day. Both times are kept |
| `POINTCLOUD2_INBOUND_INCOMPATIBLE` | RViz2 can show this cloud, but the Unity bridge will reject it with its default settings |

## Play

```powershell
python Tools/ros2_datasets/play_and_rviz.py --bag <name>_15s --info-only
python Tools/ros2_datasets/play_and_rviz.py --bag <name>_15s --rviz --loop
```

RViz2 opens with transforms and every point cloud and raw image topic of the
bag. The Windows Jazzy runtime cannot show JPEG or IMU topics; check those with
`ros2 topic hz <topic>`.

- RViz2 warns "No tf data" when a bag has no transforms. During playback of such
  a bag with `--rviz`, the tool publishes one static transform from the fixed
  frame to `<fixed frame>_rviz` on `/tf_static`.
- With `--rviz --loop`, the tool also publishes the bag time on `/clock`. RViz2
  uses it to drop old transforms when a new pass starts.
- Your own ROS 2 bags do not store a frame for RViz2. Add
  `--fixed-frame <frame_id>`.
- To send data to Unity, add `--rmw rmw_fastrtps_cpp`. Start Play Mode first, or
  use `--delay-sec 3` to give Unity time to subscribe.
- If large point clouds are lost, try `--fastdds-transports DEFAULT`.
- Use `--domain-id <N>` to separate the playback from other ROS 2 programs on
  the same network. Set the same `ROS_DOMAIN_ID` for the programs that listen.
- If Jazzy is installed elsewhere, add `--ros2-root <path>`.

## ROS 2 Bags With SQLite Storage

RViz2 and `play_and_rviz.py` can play `.db3` bags directly. To get an `.mcap`
file, use the official converter with an output file such as `convert.yaml`:

```yaml
output_bags:
  - uri: <name>_mcap
    storage_id: mcap
    all_topics: true
```

```powershell
ros2 bag convert -i <name> -o convert.yaml
```

## Tests

```powershell
python -m unittest discover -s Tools/ros2_datasets/tests -t Tools/ros2_datasets -v
```
