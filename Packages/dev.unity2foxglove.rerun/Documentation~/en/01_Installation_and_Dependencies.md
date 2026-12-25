# Install and remove the adapter

The adapter is optional. Projects using only the Foxglove SDK can keep their existing package and build settings. This guide targets Windows x64 and Unity 6000.3.14f1.

## Install from local checkouts

1. Keep the two repositories next to a project named `Host`. Use the same Unity2Foxglove checkout for the core and adapter. Check out Unity2Rerun at the commit in [Third-party notices](../../THIRD_PARTY_NOTICES.md).
2. In the host, select the Windows target. Add `UNITY2RERUN_USE_EXTERNAL_SHARED_DEPS` to **Project Settings → Player → Scripting Define Symbols** and apply the change. Repeat for every target that will load both SDKs.
3. Merge these entries into the existing `dependencies` object of the host's `Packages/manifest.json`. Preserve the project's other packages.

```json
{
  "dependencies": {
    "dev.unity2foxglove.sdk": "file:../../unity-foxglove-sdk/Packages/dev.unity2foxglove.sdk",
    "dev.unity2rerun.sdk": "file:../../unity-rerun-sdk/Packages/dev.unity2rerun.sdk",
    "dev.unity2foxglove.rerun": "file:../../unity-foxglove-sdk/Packages/dev.unity2foxglove.rerun"
  }
}
```

For a Git install, replace each local value with the repository URL followed by `?path=/Packages/<package-name>#<full-commit>`. Use the [pinned Rerun URL](../../README.md) and a single compatible commit for both Unity2Foxglove packages. Keep these paths in the host manifest. The adapter declares semantic versions in its own package manifest.

Both SDKs supply the same three dependencies. The define leaves the Foxglove copies of Protobuf, LZ4 and xxHash active. Do not edit the package cache. An assembly using the adapter needs explicit asmdef references to `Unity.FoxgloveSDK`, `Unity.FoxgloveSDK.Rerun` and, for output settings, `Unity.RerunSDK`.

## Live gRPC

FileOnly works without a Viewer or HTTP/2 package. For live output, merge the following registry and dependencies into the host manifest before running the sample in live mode.

```json
{
  "scopedRegistries": [
    {
      "name": "Unity NuGet",
      "url": "https://unitynuget-registry.openupm.com",
      "scopes": ["org.nuget"]
    }
  ],
  "dependencies": {
    "com.cysharp.yetanotherhttphandler": "https://github.com/Cysharp/YetAnotherHttpHandler.git?path=src/YetAnotherHttpHandler#1.11.5",
    "com.cysharp.yetanotherhttphandler.dependencies": "https://github.com/Cysharp/YetAnotherHttpHandler.git?path=src/YetAnotherHttpHandler.Dependencies#1.11.5"
  }
}
```

For IL2CPP live builds keep the handler's constructor and `Http2Only` property available to reflection. The imported sample includes a [link.xml](../../Samples~/MultiEndpointTelemetry/link.xml). In other projects merge its Cysharp assembly entry into a linker descriptor under `Assets`.

Install Rerun Viewer 0.31.4 so that the `rerun` command is on `PATH`, then restart Unity Hub and Unity:

```shell
pip install rerun-sdk==0.31.4
```

Set the provider endpoint, for example `rerun+http://127.0.0.1:9876/proxy`, and click **Open Rerun Viewer** in the provider settings. The button needs a `rerun+http` endpoint on this computer with an explicit port. You can also start the Viewer yourself and copy the port it reports into the endpoint. Keep plaintext traffic on loopback. The provider never launches or closes the Viewer at runtime.

## Return to core only

Stop Play Mode. Remove the imported sample from Build Profiles and remove its copied assets after saving any local changes. Remove Rerun components and provider IDs from scenes and prefabs, including explicit FoxRun selections. Keep the Foxglove Manager and core publishers. Remove adapter scripts and asmdef references from your own integration. Save the scene.

Remove the adapter and the Rerun SDK in the same manifest edit. Remove optional HTTP/2 dependencies only if no other package uses them. Then remove the shared-dependency define. Reopen the core scene, check the Console for missing scripts or assemblies and verify a core publication. If you keep only the Rerun SDK, remove the define so its built-in copies become active again.
