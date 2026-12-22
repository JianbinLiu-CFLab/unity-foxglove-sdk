# Third-Party Notices

This optional package is a Phase 171 preview package. It uses the official
`foxglove-sdk` C ABI built with the `remote-access` feature.

Native build inventory for foxglove-sdk `ce6d8cd4`:

- `foxglove.dll` SHA256:
  `CF7564CDF7C73E9E02FA2DCA3ACB5B36CD79BD5C15198F0D770E7285E6F92FB0`
- Cargo metadata package count: 580
- License inventory source:
  `build/remotegateway/cargo-license-inventory.tsv`

Key upstream components observed in the cargo dependency closure:

- foxglove-sdk / MCAP: MIT
- LiveKit Rust SDK, LiveKit WebRTC bindings, and libwebrtc package metadata:
  Apache-2.0
- draco-core (point cloud compression): Apache-2.0
- AWS-LC Rust crates: ISC plus Apache-2.0/ISC and bundled notices
- Rustls / Reqwest / Tokio family crates: MIT, Apache-2.0, or compatible
  dual-license expressions as reported by cargo metadata

Preview redistribution boundary: this package is not release-ready for native
artifact redistribution until the inventory is regenerated from the exact build,
packages with missing cargo license metadata are resolved, and the required
upstream notice text for Foxglove SDK, LiveKit/WebRTC, AWS-LC, and transitive
crates is copied into this file.
