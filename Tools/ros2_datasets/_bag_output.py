# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Write bags so that a failure or a cancel never damages a recording or another bag."""

from __future__ import annotations

import contextlib
import secrets
import shutil
import time
from collections.abc import Callable, Iterable, Iterator
from pathlib import Path

from rosbags.rosbag2 import Reader, StoragePlugin, Writer

from _converters import ConversionError

LOG_PREFIX = "[convert-bag]"
CONVERTED_MARK = "converted_from"
RUN_ID = secrets.token_hex(8)
ROS2_STORAGES = tuple(plugin.name.lower() for plugin in StoragePlugin)


def with_progress(messages: Iterable, total: int, on_progress: Callable | None) -> Iterator:
    """Call on_progress(done, total) after each message; an exception from it stops the conversion."""
    for done, message in enumerate(messages, 1):
        yield message
        if on_progress:
            on_progress(done, total)


def partial_folder(output: Path) -> Path:
    """Holds the new bag while it is written, and keeps other runs away from the output."""
    return output.with_name(f".{output.name}.partial")


def owner_file(output: Path) -> Path:
    """Holds the RUN_ID of the run that has created the partial folder."""
    return partial_folder(output) / f"{output.name}.owner"


def delete_partial(output: Path, run_id: str) -> None:
    """Delete what a killed run has left, but never the folder of another run.

    Call this only after the run has ended.
    """
    # Without the file, the run was killed before it had the folder, or while it deleted the folder.
    with contextlib.suppress(OSError):
        if owner_file(output).read_text(encoding="utf-8") == run_id:
            move_away(output, run_id)
    delete_moved(output, run_id)


def moved_folder(output: Path, run_id: str) -> Path:
    partial = partial_folder(output)
    return partial.with_name(f"{partial.name}.{run_id}")


def move_away(output: Path, run_id: str) -> None:
    """Give the folder a name that only this run uses, so other runs can start before it is deleted."""
    retry(lambda: partial_folder(output).rename(moved_folder(output, run_id)))


def delete_moved(output: Path, run_id: str) -> None:
    retry(lambda: shutil.rmtree(moved_folder(output, run_id)))


def retry(action: Callable[[], object]) -> None:
    """Another program, such as a virus scanner, can have a file open for a moment."""
    deadline = time.monotonic() + 3
    while time.monotonic() < deadline:
        try:
            action()
            return
        except FileNotFoundError:
            return
        except OSError:
            time.sleep(0.05)


def backup_folder(output: Path) -> Path:
    """Holds the old bag while it is replaced; deleted only after the new bag is in place."""
    return output.with_name(f".{output.name}.old")


def check_output(output: Path, overwrite: bool) -> None:
    """Refuse to replace anything except a converted bag, and only when asked to."""
    backup = backup_folder(output)
    if backup.exists():
        raise ConversionError(
            f"{backup} is the old bag of an interrupted run; "
            f"rename it to {output.name} if that is missing, or delete it"
        )
    if not output.exists():
        return
    if not overwrite:
        raise ConversionError(f"{output} already exists; add --overwrite to replace it")
    if not is_converted_bag(output):
        raise ConversionError(f"{output} is not a converted bag, so it is not replaced")


def is_converted_bag(folder: Path) -> bool:
    """Accept only a marked bag that holds exactly the files listed in its metadata."""
    entries = {path.name: path.is_file() for path in folder.iterdir()} if folder.is_dir() else {}
    if "metadata.yaml" not in entries or not all(entries.values()):
        return False
    try:
        with Reader(folder) as bag:
            files = {"metadata.yaml", *(file["path"] for file in bag.storage.files)}
            marks = bag.storage.metadata.custom or {}
            return CONVERTED_MARK in marks and entries.keys() == files
    except Exception:
        # A damaged bag can cause almost any error inside rosbags.
        return False


def restore(backup: Path, output: Path, cause: OSError) -> None:
    try:
        backup.rename(output)
    except OSError as error:
        raise ConversionError(
            f"{cause}; the old bag is safe in {backup}, rename it to {output.name}"
        ) from error


@contextlib.contextmanager
def new_bag(output: Path, storage: str, overwrite: bool = False) -> Iterator[Path]:
    """Yield a path next to the output, so a failure never leaves or destroys a bag."""
    if storage == "sqlite3":
        check_sqlite_path(output)
    partial, backup = partial_folder(output), backup_folder(output)
    partial.parent.mkdir(parents=True, exist_ok=True)
    try:
        partial.mkdir()
    except FileExistsError:
        raise ConversionError(
            f"{partial} already exists: another run is writing this bag, or a run was stopped; "
            "delete the folder if no other run is active"
        ) from None
    try:
        owner_file(output).write_text(RUN_ID, encoding="utf-8")
        check_output(output, overwrite)
        yield partial / output.name
        # Other programs may have changed the folder during a long conversion.
        check_output(output, overwrite)
        replace_bag(partial / output.name, output, backup)
    finally:
        # From here on, other runs can write this bag, so nothing after this may touch it.
        move_away(output, RUN_ID)
        delete_moved(output, RUN_ID)


def check_sqlite_path(path: Path) -> None:
    """Reject paths that rosbags would open as a different file, because it uses SQLite URIs."""
    if any(character in str(path) for character in "#%?"):
        raise ConversionError(f"a .db3 file cannot be in a path with '#', '%' or '?': {path}")


def ros2_writer(path: Path, storage: str) -> Writer:
    """Write version 8: every ROS 2 release since Humble can read it, but Humble cannot read 9."""
    return Writer(path, version=8, storage_plugin=StoragePlugin[storage.upper()])


def replace_bag(new: Path, output: Path, backup: Path) -> None:
    has_old_bag = output.exists()
    # Moving fails without damage when the old bag is in use; deleting would not.
    if has_old_bag:
        output.rename(backup)
    try:
        new.rename(output)
    except OSError as error:
        if has_old_bag:
            restore(backup, output, error)
        raise
    if has_old_bag:
        shutil.rmtree(backup, ignore_errors=True)
        if backup.exists():
            print(f"{LOG_PREFIX} The new bag is complete, but delete the old one yourself: {backup}")
