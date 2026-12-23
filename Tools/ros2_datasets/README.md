# ROS 2 Dataset Tools

RViz2 for ROS 2 cannot open a ROS 1 `.bag` file. These tools convert the file
once and then play it as if the sensors were online:

```text
rosbag1/drive.bag  ->  convert_bag.py  ->  mcap/drive_15s/  ->  play_and_rviz.py  ->  RViz2 or Unity
```

| Tool | What it does | What it needs |
| --- | --- | --- |
| `convert_bag.py` | Turns a ROS 1 `.bag` file into a ROS 2 bag, stored as `.mcap` or `.db3` | Python with a few packages, no ROS |
| `play_and_rviz.py` | Plays a ROS 2 bag and can open RViz2 | ROS 2 Jazzy for Windows |

If you already have a ROS 2 bag, skip the conversion and go to [Play](#play).

### Do You Need This Converter?

Other tools already cover the common cases:

| What you want | Tool |
| --- | --- |
| Look into a `.bag`, `.db3` or `.mcap` file without ROS | BAGEL on your own computer, see [View a Bag With BAGEL](#view-a-bag-with-bagel) |
| Convert between `.bag`, `.db3` and `.mcap` | `rosbags-convert`, see [Convert Between Bag Formats](#convert-between-bag-formats) |
| Show Livox `CustomMsg` clouds in RViz2, store images as JPEG, cut a short clip, or check a bag for Unity | `convert_bag.py` |

## Set Up Once

Run all commands in PowerShell from the repository root, the folder that contains
`Tools` and `datasets`.

**1. Create a Python environment for the converter.** Use Python 3.12 or newer.

```powershell
python -m venv build/ros2-datasets-venv
build/ros2-datasets-venv/Scripts/python.exe -m pip install -r Tools/ros2_datasets/requirements.txt
```

This is your normal Python in a separate folder, so the packages do not change
your other projects. The Python that comes with ROS 2 Jazzy does not work here,
because it lacks packages that the converter needs.

**2. Install ROS 2 Jazzy and link it.** Download and extract the Jazzy archive as
described in [ros2-windows](../../ros2-windows/README.md), so that
`C:\ros2_jazzy\ros2-windows` exists.

The archive does not contain the Python and the libraries that ROS 2 needs. Install
[pixi](https://pixi.sh/latest/), open a new PowerShell window, and let pixi
download them. They take about 3 GB on disk:

```powershell
pixi install --manifest-path C:\ros2_jazzy\ros2-windows\pixi.toml
```

Then create the link that the player looks for. It copies nothing:

```powershell
New-Item -ItemType Junction -Path ros2-windows/ros2_jazzy -Target C:\ros2_jazzy\ros2-windows
```

**3. Copy your `.bag` file into `datasets/rosbag1`.** Create the folder if it is
missing. The examples below use `datasets/rosbag1/drive.bag`. Replace `drive`
with the name of your file. The [datasets README](../../datasets/README.md)
explains the folder.

## Convert and Watch a Bag

**1. Activate the environment.** Do this in every new PowerShell window. The
prompt then starts with `(ros2-datasets-venv)`, and `python` means the Python
from the setup.

```powershell
build/ros2-datasets-venv/Scripts/Activate.ps1
```

**2. Convert the first 15 seconds.** `--src` is the file to read and `--dst` is
the folder to write, both inside `datasets`.

```powershell
python Tools/ros2_datasets/convert_bag.py --src rosbag1/drive.bag --dst mcap/drive_15s --duration-sec 15
```

The tool lists the topics and warnings. The last line, `Wrote ...`, shows where
the result is:

```text
datasets/mcap/drive_15s/
  drive_15s.mcap      # the sensor data
  metadata.yaml       # topics, message counts and times
```

If the bag has raw camera images (`sensor_msgs/Image`) that you want to see in
RViz2, add `--keep-raw-image`. They are stored as JPEG by default, and RViz2 on
Windows cannot show those. The option does not help if the bag already contains
compressed images (`sensor_msgs/CompressedImage`): they stay compressed.

**3. Check the result without playing it.** The topics and message counts should
match the list from step 2.

```powershell
python Tools/ros2_datasets/play_and_rviz.py --bag mcap/drive_15s --info-only
```

**4. Play it in RViz2.** `--bag` is the folder from step 2.

```powershell
python Tools/ros2_datasets/play_and_rviz.py --bag mcap/drive_15s --rviz --loop
```

RViz2 opens with every point cloud and raw image topic of the bag, and
`Global Status: Ok` on the left. Drag with the left mouse button to rotate and
use the wheel to zoom. To stop, press `Ctrl+C` in PowerShell and close RViz2.

**5. Convert the full bag** when the clip looks right.

```powershell
python Tools/ros2_datasets/convert_bag.py --src rosbag1/drive.bag --dst mcap/drive
```

### If Something Goes Wrong

| Message | What to do |
| --- | --- |
| `No module named 'rosbags'` | Activate the environment (step 1) |
| `Activate.ps1 cannot be loaded` | Run `Set-ExecutionPolicy -Scope Process RemoteSigned`, then activate again. It applies only to this window |
| `Invalid ROS2 root` | If `ros2-script.py` is listed as missing, create the link from setup step 2, or add `--ros2-root <path>`. If only the file in `.pixi` is missing, run `pixi install` from that step |
| `... does not exist` | Check the path. If `U2F_DATASET_ROOT` is set, the tools look there and not in `datasets` |
| `... already exists; add --overwrite` | The bag was converted before. Play it, or add `--overwrite` to convert it again |

## Convert

To find problems before a long conversion, use `--dry-run`. It converts every
message without writing a bag:

```powershell
python Tools/ros2_datasets/convert_bag.py --src rosbag1/<name>.bag --dry-run
```

Useful options:

| Option | Effect |
| --- | --- |
| `--duration-sec <N>` | Convert only the first N seconds |
| `--topics /a /b` | Convert only these topics |
| `--topic-remap /old=/new` | Rename a topic; repeat it for more topics |
| `--keep-raw-image` | Also write raw images uncompressed, for example to view them in RViz2. Images that are already compressed stay compressed |
| `--camera-frame-id <frame>` | Set the `frame_id` of images that have none |
| `--drop-zero-points` | Remove empty and invalid Livox points |
| `--dst <folder>` | Choose the output folder. Without it, the result is `datasets/<name>/`, or `datasets/<name>_<N>s/` for a clip |
| `--storage sqlite3` | Write a `.db3` file instead of `.mcap` |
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
- The bag uses format version 8, so ROS 2 Humble, Jazzy and Lyrical can all read
  it. Humble cannot read version 9, which Jazzy and Lyrical write themselves.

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
python Tools/ros2_datasets/play_and_rviz.py --bag mcap/<name> --rviz --loop
```

`--bag` is a ROS 2 bag folder in `datasets`. Without `--rviz`, the tool only
publishes the data. Without `--loop`, it stops at the end of the bag. Add
`--rate 0.5` to play at half speed.

- RViz2 on Windows cannot show JPEG or IMU topics; check those with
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

## View a Bag With BAGEL

[BAGEL](https://github.com/Hussain004/BAGEL) is an open-source viewer that shows
point clouds, images and plots in the browser. Run it on your own computer. Do
not use its public website for sensitive recordings: the site can change at any
time, while a local copy stays at the version you installed.

You need Git and [Node.js](https://nodejs.org) 22. Install it once from the
repository root; this needs internet access:

```powershell
git clone https://github.com/Hussain004/BAGEL.git build/bagel
cd build/bagel
git checkout 6de69d22de12d8419f7ef7803b4a75a3a6ed1dde
corepack pnpm@11 install --frozen-lockfile
```

Start it from `build/bagel`, open <http://localhost:5173> and drag a bag onto the
page. Stop it with Ctrl+C.

```powershell
corepack pnpm@11 dev
```

To keep a recording private:

- Leave the map under GPS tracks off, which is the default. It loads map images
  from OpenStreetMap, which reveals where the recording was made.
- Open local files only. BAGEL connects to any bag URL or robot address you enter.

BAGEL is a viewer, not a full converter. Its **Edit** button cuts the time range,
drops topics and always saves a single `.mcap` file. A `.bag` file saved this way
still holds ROS 1 messages, so use the converters on this page for RViz2.

## Convert Between Bag Formats

`rosbags-convert` is part of the [rosbags](https://pypi.org/project/rosbags/)
package, so the setup above has installed it. [Activate the
environment](#convert-and-watch-a-bag) first. The output must not exist yet.

```powershell
# ROS 1 .bag to ROS 2 .mcap
rosbags-convert --src datasets/rosbag1/<name>.bag --dst datasets/mcap/<name> --dst-storage mcap --dst-version 8 --dst-typestore ros2_jazzy

# ROS 2 bag back to a ROS 1 .bag
rosbags-convert --src datasets/mcap/<name> --dst datasets/rosbag1/<name>_new.bag --dst-typestore ros1_noetic
```

Paths start at the repository root here, not at `datasets`. Messages are copied
as they are: Livox clouds stay `CustomMsg`, which RViz2 cannot show without the
Livox driver. To play the result, add `--fixed-frame <frame_id>` to
`play_and_rviz.py`.

## ROS 2 Bags With SQLite Storage

RViz2 and `play_and_rviz.py` can play `.db3` bags directly. To turn an existing
`.db3` bag into an `.mcap` file, use the official converter with an output file
such as `convert.yaml`:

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
