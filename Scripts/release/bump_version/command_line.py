from __future__ import annotations

from .release_publisher import *

_PHASE192_FACADE_FILE = __import__("pathlib").Path(__file__).resolve().parents[1] / "bump_version.py"
__file__ = str(_PHASE192_FACADE_FILE)
del _PHASE192_FACADE_FILE


def parse_args() -> argparse.Namespace:
    """Parse CLI arguments for the version-bump and publish workflow."""
    parser = argparse.ArgumentParser(description="Synchronize Unity2Foxglove package version references.")
    parser.add_argument("version", help="Target semantic version, for example 1.2.0.")
    parser.add_argument(
        "--package",
        choices=("foxglove", "rerun"),
        default="foxglove",
        help="Package to release. The Rerun package has its own versions.",
    )
    parser.add_argument(
        "--date",
        type=parse_release_date,
        default=date.today().isoformat(),
        help="Release date for new changelog/release notes.",
    )
    parser.add_argument("--dry-run", action="store_true", help="Print planned changes without writing files.")
    parser.add_argument(
        "--verify",
        action="store_true",
        help="Run fast local release validation checks after synchronizing version references.",
    )
    parser.add_argument(
        "--publish",
        action="store_true",
        help="Post-merge step on main: verify CI, create/push tag, and create/update GitHub Release.",
    )
    parser.add_argument(
        "--repo",
        default=None,
        help="Optional GitHub OWNER/REPO override for --publish.",
    )
    return parser.parse_args()


def main() -> int:
    """Validate CLI input and run version synchronization or post-merge publishing."""
    args = parse_args()
    if not VERSION_RE.match(args.version):
        raise SystemExit(f"Invalid version '{args.version}'. Expected MAJOR.MINOR.PATCH.")
    if args.publish and args.verify:
        raise SystemExit("Use --verify during release preparation or --publish after merging to main, not both.")

    root = resolve_repo_root()
    if args.publish:
        try:
            return ReleasePublisher(root, args.version, args.package, args.dry_run, repo=args.repo).run()
        except (OSError, ValueError) as error:
            raise SystemExit(f"Publish aborted. {error}") from error

    bump = RerunVersionBump if args.package == "rerun" else VersionBump
    try:
        code = bump(root, args.version, args.date, args.dry_run).run()
    except (OSError, ValueError) as error:
        raise SystemExit(f"Nothing was changed. {error}") from error

    if args.verify and not args.dry_run:
        try:
            return run_release_verification(root, args.package)
        except (OSError, ValueError) as error:
            raise SystemExit(
                f"Version files were updated, but local verification failed. "
                f"Do not tag or publish until fixed. {error}"
            ) from error
    return code


__all__ = [name for name in globals() if not name.startswith("__")]
