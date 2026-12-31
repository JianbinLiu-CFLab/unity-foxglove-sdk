# ROS 2 Dataset Tools

RViz2 for ROS 2 cannot open a ROS 1 `.bag` file. These tools convert the file
once and then play it as if the sensors were online:

```text
rosbag1/drive.bag  ->  convert  ->  mcap/drive/  ->  play  ->  RViz2 or Unity
```

| Tool | What it does | What it needs |
| --- | --- | --- |
| `bag_converter_gui.py` | A window that converts a bag between ROS 1, MCAP and SQLite, and plays it in RViz2 | Nothing if you [download the program](#download-the-program); ROS 2 for Windows only to play |
| `convert_bag.py` | Command line: turns a ROS 1 `.bag` file into a ROS 2 bag, with more options | Python with a few packages, no ROS |
| `replay_bag_rviz.py` | Command line: plays a ROS 2 bag and can open RViz2 | ROS 2 for Windows |

Start with [the window](#use-the-window). The [command line](#set-up-the-command-line)
can also cut a short clip, choose topics, and send data to Unity.

## Use the Window

The window runs on Windows and on Ubuntu 24.04 or newer. On older Ubuntu
releases, use the command line. You can download the window as a program, or run
it with Python.

### Download the Program

The program contains Python and all packages. Releases that are older than the
program do not have it; [run the window with Python](#run-it-with-python) instead.
The newer [releases](https://github.com/Brotarbeiter/csharp-terun-sdk/releases)
have an archive for each system:

| System | Archive |
| --- | --- |
| Windows, 64-bit | `ros-bag-converter-windows-x64.zip` |
| Ubuntu 24.04 or newer, 64-bit | `ros-bag-converter-ubuntu-x64.tar.gz` |

**1. Extract the archive** to a folder of your choice. Do not start the program
inside the archive, because it creates a `datasets` folder beside itself. If you
extract it inside this repository, it uses the `datasets` folder of the repository.

**2. Start `ros-bag-converter`.** The window appears after a few seconds. Windows may
say that it protected your PC, because the program is not signed. Choose **More
info** and then **Run anyway**. On Ubuntu, install these libraries once before you
start it:

```bash
sudo apt install libgtk-3-0t64 libsdl2-2.0-0 libnotify4
```

Go on with [Convert and Play](#convert-and-play).

### Run It With Python

You need Python 3.12 or newer.

**1. Install it once.** Open PowerShell in the repository root, the folder that
contains `Tools` and `datasets`:

```powershell
python -m venv build/bag-gui-venv
build/bag-gui-venv/Scripts/python.exe -m pip install -r Tools/ros2_datasets/requirements-gui.txt
```

**2. Open the window.**

```powershell
build/bag-gui-venv/Scripts/python.exe Tools/ros2_datasets/bag_converter_gui.py
```

On Ubuntu, use these commands instead:

```bash
sudo apt install python3-venv libgtk-3-0t64 libsdl2-2.0-0 libnotify4
python3 -m venv build/bag-gui-venv
build/bag-gui-venv/bin/python -m pip install -r Tools/ros2_datasets/requirements-gui.txt
build/bag-gui-venv/bin/python Tools/ros2_datasets/bag_converter_gui.py
```

### Convert and Play

**1. Convert a bag.** Fill in the **Convert** page and press **Start**:

| Field | What to enter |
| --- | --- |
| Source | A ROS 1 `.bag` file, or the `.mcap` or `.db3` file inside a ROS 2 bag folder. The type is detected |
| Convert to | ROS 2 MCAP, ROS 2 SQLite, or ROS 1 bag |
| Save in | The folder for the result, `datasets/mcap` by default. Relative paths start at the repository root, or at the folder of the downloaded program |
| Images | Tick it to store the raw images of a ROS 1 bag only as JPEG. The file is smaller, but RViz2 on Windows cannot show them. Otherwise the new bag has both |

The new bag gets the name of the source. The window never replaces an existing
bag. **Stop** deletes the unfinished one. The log ends with everything that the
new bag does not contain, such as topics with an unsupported type.

**2. Play it in RViz2 (optional, Windows only).** Install ROS 2 Humble, Jazzy or
Lyrical first, see [Install ROS 2 for Windows](#install-ros-2-for-windows). On
the **Play in RViz2** page, choose the `.mcap` or `.db3` file and the
installation. The list has those in `C:\ros2_<name>\ros2-windows` and those that
are [linked](#set-up-the-command-line) in this repository. RViz2 stays open after
the last message; **Stop** closes it.

Good to know:

- ROS 2 bags of Humble and later releases are supported. Older bags may be
  rejected, because some message types have changed since then.
- Foxglove may warn that a cloud has points with `NaN` values. Some sensors, such
  as Ouster, record a missing return this way. The converter keeps these points.
- RViz2 cannot show the Livox `CustomMsg` clouds of a ROS 2 bag. Those of a ROS 1
  bag become normal point clouds when you convert it.
- RViz2 on Windows cannot show compressed images. If a bag has no raw images, the log
  names their topics when you play it.
- ROS 2 on Windows prints `Path is not a file` for a file larger than 2 GB, but it
  plays the whole bag.

### Build the Program

You need Python from [python.org](https://www.python.org/downloads/). Anaconda does
not work, because it lacks license texts that the program must contain. Use the
environment from [Run It With Python](#run-it-with-python):

```powershell
build/bag-gui-venv/Scripts/python.exe -m pip install -r Tools/ros2_datasets/packaging/requirements-build.txt
build/bag-gui-venv/Scripts/python.exe Tools/ros2_datasets/packaging/build_executable.py
```

This takes about two minutes and creates the program for your system in
`Tools/ros2_datasets/bin`, which Git ignores. To test it:

```powershell
$env:U2F_BAG_CONVERTER = Resolve-Path Tools/ros2_datasets/bin/ros-bag-converter/ros-bag-converter.exe
build/bag-gui-venv/Scripts/python.exe Tools/ros2_datasets/tests/test_executable.py
```

The archives of a release come from the workflow
[bag-converter.yml](../../.github/workflows/bag-converter.yml), which builds, tests
and attaches them when the release is published.

### Do You Need These Tools?

Other tools already cover the common cases:

| What you want | Tool |
| --- | --- |
| Look into a `.bag`, `.db3` or `.mcap` file without ROS | BAGEL on your own computer, see [View a Bag With BAGEL](#view-a-bag-with-bagel) |
| Convert between `.bag`, `.db3` and `.mcap` in a script | `rosbags-convert`, see [Convert Between Bag Formats](#convert-between-bag-formats) |
| Show Livox `CustomMsg` clouds in RViz2, store images as JPEG, or check a bag for Unity | The window or `convert_bag.py` |

## Set Up the Command Line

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

**2. Install ROS 2 and link it.** Follow [Install ROS 2 for
Windows](#install-ros-2-for-windows). Then create the link that the player looks
for. It copies nothing:

```powershell
New-Item -ItemType Junction -Path ros2-windows/ros2_jazzy -Target C:\ros2_jazzy\ros2-windows
```

**3. Copy your `.bag` file into `datasets/rosbag1`.** Create the folder if it is
missing. The examples below use `datasets/rosbag1/drive.bag`. Replace `drive`
with the name of your file. The [datasets README](../../datasets/README.md)
explains the folder.

### Install ROS 2 for Windows

Download and extract the Jazzy archive as described in
[ros2-windows](../../ros2-windows/README.md), so that
`C:\ros2_jazzy\ros2-windows` exists. Humble and Lyrical work the same way.

The archive does not contain the Python and the libraries that ROS 2 needs. Install
[pixi](https://pixi.sh/latest/), open a new PowerShell window, and let pixi
download them. They take about 3 GB on disk:

```powershell
pixi install --manifest-path C:\ros2_jazzy\ros2-windows\pixi.toml
```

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
RViz2, add `--keep-raw-image`. Unlike the window, this command stores them only as
JPEG by default, and RViz2 on Windows cannot show those. The option does not help if
the bag already contains compressed images (`sensor_msgs/CompressedImage`): they stay
compressed.

**3. Check the result without playing it.** The topics and message counts should
match the list from step 2.

```powershell
python Tools/ros2_datasets/replay_bag_rviz.py --bag mcap/drive_15s --info-only
```

**4. Play it in RViz2.** `--bag` is the folder from step 2.

```powershell
python Tools/ros2_datasets/replay_bag_rviz.py --bag mcap/drive_15s --rviz --loop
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
| `Cannot infer ROS_DISTRO` or `Invalid ROS2 root` | Create the link from setup step 2, or add `--ros2-root <path>`. The path must contain `humble`, `jazzy` or `lyrical` |
| `... the Python that it needs is missing` | Run the `pixi install` command that the message shows |
| `Humble cannot read this bag` | Convert the bag to another format, or play it with Jazzy or Lyrical |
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
- If the bag already has the compressed images of a raw topic, on
  `<topic>/compressed`, they are kept and no JPEG images are made. Without
  `--keep-raw-image`, each raw image needs a compressed one with the same recording
  time, as in a bag from this converter. Otherwise the conversion stops, so that no
  images are lost.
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
them and tells you what to do. You can always delete `.<name>.partial.<number>`,
which is an unfinished bag that a run was deleting.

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
python Tools/ros2_datasets/replay_bag_rviz.py --bag mcap/<name> --rviz --loop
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
- To use another release or folder, add `--ros2-root <path>`, for example
  `--ros2-root C:\ros2_humble\ros2-windows`.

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
`replay_bag_rviz.py`.

## ROS 2 Bags With SQLite Storage

RViz2 and `replay_bag_rviz.py` can play `.db3` bags directly. To turn an existing
`.db3` bag into an `.mcap` file, use [the window](#use-the-window), or the official
converter with an output file such as `convert.yaml`:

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
