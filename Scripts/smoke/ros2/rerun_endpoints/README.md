# Native ROS2 and Rerun endpoint checks

Run this manual matrix on an idle Windows graphics host with Unity 6000.3.14f1 and the packaged standalone Jazzy runtime. Open a fresh shell without sourcing an external ROS2 distribution. Use Python with `rerun-sdk==0.31.4`, `websockets>=15`, `mcap`, `pyarrow`, `protobuf` and `Pillow`. Set `RERUN_CLI` to the matching executable if it is outside the Python scripts directory and PATH.

The Rerun repository must be at the commit in `Scripts/release/regression_checks/test_release_tooling/rerun_dependency_lock.json`. Open its example project once to resolve YetAnotherHttpHandler 1.11.5, its companion package and transitive NuGet dependencies. An existing compatible Unity package cache may be supplied with `--cache`. No project Library or compiler response files are copied.

From the repository root run

```powershell
python -B -m Scripts.smoke.ros2.rerun_endpoints.run --rerun-root "$env:UNITY2RERUN_ROOT"
```

Use `--case WithoutWebSocket` for the Native + Rerun case or `--help` to list the other cases. Omit the filter for all 11 Native cases, the Bridge CDR check and the scene lifetime check. Each invocation creates a separate project and evidence directory below `build/rr/`. The short path accommodates Unity's assembly updater. The project loads a copy of the Jazzy runtime from the sibling `Packages` directory where the Editor discovers runtime candidates.

Keep DDS domain 84 available. Discovery is local to the machine. The WebSocket client and the gRPC receivers use ephemeral loopback ports.

The scene captures a JPEG, publishes it to DDS and sends the inbound frame through the Manager router. The final delivery must have one matching frame, identical bytes and the same stamp. When WebSocket is active, the independent client must receive the Protobuf bytes recorded in MCAP. When recording is active, the RRD must pass the CLI verifier and contain distinct outbound and inbound entities. The two fault cases use local gRPC receiver processes. One terminates the first receiver and checks delivery on its replacement. The other pauses the file writer for over two seconds and checks continued live delivery. Receiver files may lack a footer after termination. Only the SDK-owned RRD is required to close cleanly.

Check `verified.json`, `results.xml`, `editor.log` and the per-case captures. A failing run retains its files for inspection. This probe covers data delivery on the local machine. Hardware synchronization, remote acknowledgements and Viewer rendering require separate evidence.
