# ros2-windows

Local entry points for Windows ROS 2 distributions.

This directory contains directory junctions, not the ROS 2 distributions
themselves:

```text
ros2_humble  -> C:\ros2_humble\ros2-windows
ros2_jazzy   -> C:\ros2_jazzy\ros2-windows
ros2_lyrical -> C:\ros2_lyrical\ros2-windows
```

Keep this folder lightweight. Do not copy full ROS 2 installs into this
directory. Install or extract each distro under `C:\ros2_*`, then create a
junction here.

## Official Windows Archives

Use stable GitHub release URLs in notes and scripts. Browser download links from
`release-assets.githubusercontent.com` are temporary signed URLs and should not
be saved as canonical references.

### Humble

ROS 2 Humble Hawksbill Patch Release 14:

```text
release-humble-20260220
```

Stable download URL:

```text
https://github.com/ros2/ros2/releases/download/release-humble-20260220/ros2-humble-20260220-windows-release-amd64.zip
```

Expected local install root:

```text
C:\ros2_humble\ros2-windows
```

### Jazzy

Tested ROS 2 Jazzy Jalisco Patch Release 7:

```text
release-jazzy-20260128
```

Stable download URL:

```text
https://github.com/ros2/ros2/releases/download/release-jazzy-20260128/ros2-jazzy-20260128-windows-release-amd64.zip
```

Expected local install root:

```text
C:\ros2_jazzy\ros2-windows
```

### Lyrical

Tested ROS 2 Lyrical Windows archive:

```text
release-lyrical-20260522
```

Stable download URL:

```text
https://github.com/ros2/ros2/releases/download/release-lyrical-20260522/ros2-lyrical-2026-05-22-windows-AMD64.zip
```

Expected local install root:

```text
C:\ros2_lyrical\ros2-windows
```

## Recreate Junctions

Run this from the repository root. Set `$distros` to the distributions installed on this machine. The loop keeps each junction that already points to its expected installation.

```powershell
$distros = 'humble', 'jazzy', 'lyrical'
$linkRoot = '.\ros2-windows'
$entries = Get-ChildItem -LiteralPath $linkRoot -Force -ErrorAction Stop

foreach ($distro in $distros) {
    $name = "ros2_$distro"
    $target = "C:\$name\ros2-windows"
    $linkPath = Join-Path $linkRoot $name
    $entry = $entries | Where-Object { $_.Name -eq $name }

    if (-not (Test-Path -LiteralPath $target -PathType Container)) {
        throw "ROS 2 installation directory is missing: $target"
    }
    if ($null -eq $entry) {
        New-Item -ItemType Junction -Path $linkPath -Target $target -ErrorAction Stop
    } elseif ($entry.LinkType -ne 'Junction' -or ([string]$entry.Target).TrimEnd('\') -ne $target) {
        throw "Inspect '$linkPath' before continuing. Expected a junction to '$target'."
    }
}
```

If an existing junction points elsewhere, inspect its target first. To replace it, rename the confirmed junction to an unused name and rerun the example for that distribution. If a regular file or directory occupies the link path, inspect its contents before deciding how to resolve the name conflict.
