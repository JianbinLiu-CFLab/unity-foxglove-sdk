# Terun Attribute Sample

This sample records values of a script with `[Terun]`, without calling `RerunManager`.

## Setup

1. In Package Manager, import **Terun Attribute**.
2. Create a cube in the scene and add `TerunSample` to it.
3. Drag another object into **Target**, or leave it empty.
4. Add a `RerunManager` to the scene.
5. Enter Play Mode for a few seconds.

## Expected Output

Open the `.rrd` file in Rerun Viewer. It contains:

- `world/terun_cube`: the pose of the cube.
- `logs/terun`: a text about once per second.
- `metrics/terun_fps`: the frame rate.
- `world/terun_target`: the pose of **Target**, if you chose one.

If something is missing, see [the manual page](../../Documentation~/en/06_Terun_Attribute.md).
