// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Central registry for CI-safe, local-evidence, and explicit phase validations.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Build-time registry of all phase-level validation entry points used by the
    /// local validation harness and CI pipeline.
    /// </summary>
    /// <remarks>Phase192 source sections: DefaultValidations.cs</remarks>
    internal static partial class PhaseValidationRegistry
    {
        /// <summary>
        /// All validation definitions, including CI-safe and local evidence suites.
        /// </summary>
        public static IReadOnlyList<PhaseValidationCase> All { get; } = Array.AsReadOnly(new[]
        {
            DefaultOnly("Skeleton", SkeletonValidation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase189", "Phase 189: Component MessagePack acceptance contract", ComponentMessagePackAcceptanceValidation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase13", "Phase 13: validates IRuntimeContext indirection, recording/replay controllers, McapBinaryReader bounds checks, client publish auto-increment, seek boundary behavior, coordinate roundtrip, and handler non-accumulation", Phase13Validation.Validate, evidence: ValidationEvidence.Behavior),
            // Phase 15 had no standalone validation file in the historical
            // sequence; package/repository hygiene coverage continues in Phase 16.
            Ci("--phase16", "Phase 16: validates package metadata (package.json, LICENSE), .gitignore build artifact coverage, CI workflows, and asmdef consistency", Phase16Validation.Validate, evidence: ValidationEvidence.Structural),
            Ci("--phase17", "Phase 17: validates UPM samples declaration, BasicVisualization and FullDemoVisualization sample integrity, forbidden items, and layout consistency", Phase17Validation.Validate, evidence: ValidationEvidence.Structural),
            Ci("--phase31", "Phase 31: Terun source generation and MCAP integrity and recovery", Phase31Validation.Validate,
                evidence: ValidationEvidence.Behavior | ValidationEvidence.Structural | ValidationEvidence.Conformance | ValidationEvidence.FaultInjection),
            Ci("--phase32", "Phase 32: validation for protobuf encoding, schema catalog, publish, and MCAP paths", Phase32Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase36", "Phase 36: Transport counters, snapshots and Inspector status", Phase36Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase40", "Phase 40: source constraints on camera inspector backpressure layout", Phase40Validation.Validate, evidence: ValidationEvidence.Structural),
            Ci("--phase50", "Phase 50: regression coverage for critical stability/security fixes", Phase50Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase51", "Phase 51: regression coverage for maintainability, lifecycle,", Phase51Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase52", "Phase 52: validate Phase 52 Unity-native WSS/TLS transport extension,", Phase52Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase53", "Phase 53: Terun explicit trigger telemetry validation", Phase53Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase54", "Phase 54: regression coverage for session backpressure,", Phase54Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase55", "Phase 55: regression coverage for MCAP replay hardening,", Phase55Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase56", "Phase 56: regression coverage for Terun source-generation", Phase56Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase57", "Phase 57: regression coverage for schema/publisher encoding", Phase57Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase67", "Phase 67: source constraints on Manager status facade and logger routing", Phase67Validation.Validate, evidence: ValidationEvidence.Structural),
            Ci("--phase68", "Phase 68: validation for the MCAP indexed reader surface", Phase68Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase69", "Phase 69: validation for MCAP indexed reader Inspector integration", Phase69Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase70", "Phase 70: validation for FoxgloveManager Inspector workflow UX", Phase70Validation.Validate, evidence: ValidationEvidence.Structural),
            Ci("--phase71", "Phase 71: validation for global default publisher rate policy", Phase71Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase72", "Phase 72: validation for stable fixed-rate live publish cadence", Phase72Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase73", "Phase 73: validation for subscription-aware heavy topic demand gating", Phase73Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase74", "Phase 74: validation for H.264 foxglove.CompressedVideo publishing", Phase74Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase75", "Phase 75: validation for unified camera output mode UX and", Phase75Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase76", "Phase 76: validation for H.265/HEVC foxglove.CompressedVideo mode", Phase76Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase77", "Phase 77: validation for manual-only FFmpeg setup UX", Phase77Validation.Validate, evidence: ValidationEvidence.Structural),
            Ci("--phase80", "Phase 80: validation for source-only OpenH264 encoder spike", Phase80Validation.Validate, evidence: ValidationEvidence.Structural),
            Ci("--phase81", "Phase 81: validation for OpenH264 official-binary camera integration", Phase81Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase82", "Phase 82: validation for the experimental Windows native H.264 camera backend", Phase82Validation.Validate, evidence: ValidationEvidence.Behavior),
            Manual("--phase82-native-smoke", "Phase 82 native smoke", Phase82Validation.RunNativeSmoke,
                evidence: ValidationEvidence.ManualEvidence),
            Ci("--phase83", "Phase 83: validation for raw PointCloud QoS budget, LOD,", Phase83Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase84", "Phase 84: validation for raw PointCloud voxel-grid LOD", Phase84Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase87", "Phase 87: validation for CompressedPointCloud / Draco spike scaffolding", Phase87Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase88", "Phase 88: validation for Draco CompressedPointCloud evidence tooling", Phase88Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase89", "Phase 89: validation for Draco CompressedPointCloud productization", Phase89Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase90", "Phase 90: validation for ROS 2 .msg schema registry parity", Phase90Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase91", "Phase 91: validation for minimal ROS 2 CDR payload writing", Phase91Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase92", "Phase 92: validation for productized ROS2 publisher delivery", Phase92Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase93", "Phase 93: validation for full ROS 2 .msg CDR serializer parity", Phase93Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase94", "Phase 94: validation for the localhost Unity-to-ROS2 bridge spike", Phase94Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase95", "Phase 95: validation for ROS2 Bridge productization", Phase95Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase96", "Phase 96: validation for ROS2 Bridge topic profiles and QoS metadata", Phase96Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase97", "Phase 97: validation for ROS2 Bridge health diagnostics", Phase97Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase98", "Phase 98: validation for ROS2 Bridge sample and launch kit evidence", Phase98Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase99", "Phase 99: validation for ROS2 release evidence gate reporting", Phase99Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase100", "Phase 100: runtime hardening closure validation", Phase100Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase107", "Phase 107: ROS2 For Unity optional package distribution gate validation", Phase107Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase108", "Phase 108: ROS2 For Unity facade boundary validation", Phase108Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase112", "Phase 112: Terun canonical manifest and fingerprint validation", Phase112Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase112b", "Phase 112B: Terun debug overlay validation", Phase112BValidation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase113", "Phase 113: Terun runtime schema info and drift gate validation", Phase113Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase114", "Phase 114: Terun MCAP metadata and replay schema guard validation", Phase114Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase115", "Phase 115: SDK schema manifest aggregate validation", Phase115Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase115b", "Phase 115B: schema evidence identity UX validation", Phase115BValidation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase115c", "Phase 115C: schema evidence hardening validation", Phase115CValidation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase115d", "Phase 115D: validates replay pose ownership arbitration without depending on UnityEngine", Phase115DValidation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase115e", "Phase 115E: validates Terun analyzer diagnostics and generation-model equivalence", Phase115EValidation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase115f", "Phase 115F: hardens Terun generation-model equivalence after Phase 115E", Phase115FValidation.Validate,
                evidence: ValidationEvidence.Behavior | ValidationEvidence.Structural | ValidationEvidence.Conformance),
            Ci("--phase115g", "Phase 115G: validates review-fix hardening after replay pose and Terun generation-model reviews", Phase115GValidation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase116", "Phase 116: validation for the local MCAP DataLoader facade", Phase116Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase117", "Phase 117: validation for MCAP spec parity matrix and local direct-message fallback", Phase117Validation.Validate,
                evidence: ValidationEvidence.Behavior | ValidationEvidence.Conformance),
            Ci("--phase118", "Phase 118: validation for MCAP DataLoader hardening and performance harness coverage", Phase118Validation.Validate,
                evidence: ValidationEvidence.Behavior | ValidationEvidence.Performance),
            Local("--phase120", "Phase 120: MCAP official compatibility gate validation and evidence report generation", Phase120Validation.Validate,
                evidence: ValidationEvidence.Conformance),
            Local("--phase120-official", "Phase 120 official compatibility", Phase120Validation.ValidateOfficial,
                evidence: ValidationEvidence.Conformance),
            Local("--phase120b", "Phase 120B: validation for MCAP DataLoader hardening review closure", Phase120BValidation.Validate,
                evidence: ValidationEvidence.Behavior | ValidationEvidence.Conformance),
            Local("--phase121", "Phase 121: validation for the C# MCAP official conformance runner baseline", Phase121Validation.Validate,
                evidence: ValidationEvidence.Conformance),
            Manual("--phase121-conformance", "Phase 121 conformance", Phase121Validation.ValidateConformance,
                evidence: ValidationEvidence.Conformance),
            Ci("--phase122", "Phase 122: validation for MCAP writer option parity", Phase122Validation.Validate, includeInDefault: false,
                evidence: ValidationEvidence.Behavior | ValidationEvidence.Conformance),
            Ci("--phase123", "Phase 123: validation for MCAP streaming reader and query parity", Phase123Validation.Validate, includeInDefault: false,
                evidence: ValidationEvidence.Behavior | ValidationEvidence.Conformance),
            Ci("--phase124", "Phase 124: validation for decoded MCAP DataLoader iteration", Phase124Validation.Validate, includeInDefault: false,
                evidence: ValidationEvidence.Behavior | ValidationEvidence.Conformance),
            Ci("--phase125", "Phase 125: validation for typed ROS2 CDR MCAP decode", Phase125Validation.Validate, includeInDefault: false,
                evidence: ValidationEvidence.Behavior | ValidationEvidence.Conformance),
            Ci("--phase132", "Phase 132: ROS2 standard message expansion validation", Phase132Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Structural),
            Ci("--phase134-1", "Phase 134-1: validates Phase 134-1 runtime facade and lifecycle hardening", Phase134_1Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase134-2", "Phase 134-2: validates Phase 134-2 session protocol and registry hardening", Phase134_2Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase134-3", "Phase 134-3: validates Phase 134-3 recording shutdown and replay callback hardening", Phase134_3Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase134-4", "Phase 134-4: validates Phase 134-4 publisher topic guardrails", Phase134_4Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase134-5", "Phase 134-5: validates Phase 134-5 replay adapter and Terun hub hardening", Phase134_5Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase134-6", "Phase 134-6: validates Phase 134-6 managed WebSocket active-client admission bounds", Phase134_6Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase134-12", "Phase 134-12: regression coverage for protobuf builders and typed publishers", Phase134_12Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase134-14", "Phase 134-14: regression coverage for native Draco point-cloud input bounds", Phase134_14Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase134-16", "Phase 134-16: regression coverage for ROS2 bridge frame payload ownership", Phase134_16Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase134-17", "Phase 134-17: validation for Terun invalid-topic fail-fast behavior", Phase134_17Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase134-18", "Phase 134-18: validation for stale Terun physical fallback cleanup", Phase134_18Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase134-19", "Phase 134-19: validation for OpenH264 installer artifact hash pinning", Phase134_19Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase134-20", "Phase 134-20: validation for safe native editor process execution", Phase134_20Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase134-21", "Phase 134-21: validation for ROS2 For Unity adapter facade behavior", Phase134_21Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase134-24", "Phase 134-24: validation for Unity demo runtime script hardening", Phase134_24Validation.Validate, evidence: ValidationEvidence.Structural),
            Ci("--phase134-25", "Phase 134-25: regression coverage for experimental OpenH264 probe hardening", Phase134_25Validation.Validate, evidence: ValidationEvidence.Structural),
            Ci("--phase134-30", "Phase 134-30: regression coverage for R2FU smoke/build script path hygiene", Phase134_30Validation.Validate, evidence: ValidationEvidence.Structural),
            Ci("--phase134-31", "Phase 134-31: regression coverage for generator/build architecture scripts", Phase134_31Validation.Validate,
                evidence: ValidationEvidence.Structural),
            Ci("--phase134-35", "Phase 134-35: validate Phase 134-35 MCAP test helper hardening", Phase134_35Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase137b", "Phase 137B: recording/replay controller decoupling guard", Phase137BValidation.Validate,
                evidence: ValidationEvidence.Structural),
            Ci("--phase137c", "Phase 137C: editor codegen refactoring guard", Phase137CValidation.Validate,
                evidence: ValidationEvidence.Structural),
            Ci("--phase137d", "Phase 137D: McapReader decode split guard", Phase137DValidation.Validate,
                evidence: ValidationEvidence.Structural),
            Ci("--phase137e", "Phase 137E: FoxgloveManagerEditor partial-class split guard", Phase137EValidation.Validate,
                evidence: ValidationEvidence.Structural),
            Ci("--phase137f", "Phase 137F: runtime orchestration decoupling guard", Phase137FValidation.Validate,
                evidence: ValidationEvidence.Structural),
            Ci("--phase144", "Phase 144: protocol-edge validation for WebSocket fragmentation,", ProtocolEdgeHardeningValidation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase145", "Phase 145: validation for the structured System Info publisher", SystemInfoPublisherValidation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase146b", "Phase 146B: validation for the R2FU Lyrical Win64 runtime package", R2fuLyricalRuntimePackageValidation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase149b", "Phase 149B: validation for post-recording MCAP metadata and attachment amendment", Phase149BValidation.Validate, includeInDefault: false,
                evidence: ValidationEvidence.Behavior | ValidationEvidence.Structural | ValidationEvidence.FaultInjection),
            Ci("--phase153", "Phase 153: validation for Terun topic contracts and local bus boundaries", Phase153Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase154", "Phase 154: validation for Terun message aggregation and schema inference", Phase154Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase155", "Phase 155: validation for additive Terun multi-sink fanout", Phase155Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase157", "Phase 157: repository boundary checks for Terun inbound and local services", Phase157Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase160", "Phase 160: validation for the R2FU Humble Win64 runtime package", R2fuHumbleRuntimePackageValidation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase161", "Phase 161: validation for the R2FU Jazzy Win64 runtime refresh", R2fuJazzyRuntimeRefreshValidation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase162", "Phase 162: phase 146B validation for the R2FU Lyrical Win64 runtime package", R2fuLyricalRuntimePackageValidation.ValidatePhase162, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase168", "Phase 168: validation for MessagePack raw channel encoding support", MessagePackRawChannelEncodingValidation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase172", "Phase 172: camera health-based capture admission", CameraHealthCaptureAdmissionValidation.Validate, includeInDefault: false, evidence: ValidationEvidence.Structural),
            Ci("--phase175a", "Phase 175A: Terun typed Protobuf contract model", Phase175AValidation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase175b", "Phase 175B: Terun dual-codec generation and routing", Phase175BValidation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase175c", "Phase 175C: Terun Manager wire policy and migration", Phase175CValidation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase176", "Phase 176: Terun Subscribe Data and Publish panel", Phase176Validation.Validate, includeInDefault: false,
                evidence: ValidationEvidence.Structural),
#if UNITY2FOXGLOVE_R2FU_VALIDATION
            Ci("--phase179", "Terun R2FU subscription Provider boundary", TerunRos2NativeSubscriptionValidation.Validate, includeInDefault: true,
                evidence: ValidationEvidence.Behavior | ValidationEvidence.Structural),
#endif
            Ci("--phase180", "Data Transport Inspector information architecture", DataTransportInspectorValidation.Validate, includeInDefault: true,
                evidence: ValidationEvidence.Behavior | ValidationEvidence.Structural),
#if UNITY2FOXGLOVE_R2FU_VALIDATION
            Ci("--phase181", "Terun custom R2FU interface interop release gate", TerunCustomRos2InterfaceValidation.Validate, includeInDefault: true,
                evidence: ValidationEvidence.Behavior | ValidationEvidence.Structural),
#endif
            Ci("--phase182", "Terun publish and inbound wire hardening", TerunWireHardeningValidation.Validate, includeInDefault: true,
                evidence: ValidationEvidence.Structural),
            Ci("--phase183a", "Terun declaration and full-duplex update policy", TerunDeclarationModelValidation.Validate, includeInDefault: true,
                evidence: ValidationEvidence.Behavior | ValidationEvidence.Structural),
            Ci("--phase184a", "Terun clean declaration API and endpoint legality matrix", TerunProfileModelValidation.ValidatePhase184A, includeInDefault: true,
                evidence: ValidationEvidence.Behavior | ValidationEvidence.Structural),
            Ci("--phase184b", "Terun frozen directional publish and subscribe profiles", TerunProfileModelValidation.ValidatePhase184B, includeInDefault: true,
                evidence: ValidationEvidence.Behavior),
            Ci("--phase184c", "Terun portable ROS 2 QoS profile resolution", TerunProfileModelValidation.ValidatePhase184C, includeInDefault: true,
                evidence: ValidationEvidence.Behavior),
            Ci("--phase184d", "Terun conditional input, isolated multi-target fanout, and origin governance", TerunProfileModelValidation.ValidatePhase184D, includeInDefault: true,
                evidence: ValidationEvidence.Behavior),
            Ci("--phase184e", "Terun bounded input streams and package hygiene", TerunProfileModelValidation.ValidatePhase184E, includeInDefault: true,
                evidence: ValidationEvidence.Behavior | ValidationEvidence.Structural),
            Ci("--phase185a",
                "Terun MessagePack public contract and source shape",
                TerunMessagePackPublicContractValidation.Validate,
                includeInDefault: true,
                evidence: ValidationEvidence.Structural),
            Ci("--phase185b",
                "Terun MessagePack generated publish and fanout integration",
                TerunMessagePackPublishFanoutValidation.Validate,
                includeInDefault: true,
                evidence: ValidationEvidence.Structural),
            Ci("--phase185c",
                "Terun MessagePack generated bounded input integration",
                TerunMessagePackBoundedInputValidation.Validate,
                includeInDefault: true,
                evidence: ValidationEvidence.Structural),
            Ci("--phase185d",
                "Terun MessagePack duplex tooling and MCAP compatibility",
                TerunMessagePackDuplexToolingValidation.Validate,
                includeInDefault: true,
                evidence: ValidationEvidence.Structural | ValidationEvidence.Conformance),
            Ci("--phase185e",
                "Terun MessagePack artifact sample and package acceptance",
                TerunMessagePackArtifactAcceptanceValidation.Validate,
                includeInDefault: true,
                evidence: ValidationEvidence.Structural),
            Ci("--phase186",
                "ROS-free core and bidirectional ROS2 Bridge",
                Ros2BridgeBidirectionalValidation.Validate,
                includeInDefault: true,
                evidence: ValidationEvidence.Structural | ValidationEvidence.Conformance),
            Ci("--phase163-2", "Phase 163-2: phase163-2 review regression checks for FoxgloveManager lifecycle contracts", Phase163_2Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Structural),
            Ci("--phase163-3", "Phase 163-3: phase163-3 review regression checks for session protocol and client routing", Phase163_3Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Structural),
            Ci("--phase163-5", "Phase 163-5: phase163-5 review regression checks for transport, queues, TLS/auth, and backpressure", Phase163_5Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Structural),
            Ci("--phase163-6", "Phase 163-6: phase163-6 review regression checks for protocol frames, time, and runtime utilities", Phase163_6Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase163-8", "Phase 163-8: phase163-8 review regression checks for replay controller, cursor, and timeline ownership", Phase163_8Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase163-10", "Phase 163-10: phase163-10 review regression checks for MCAP reader parsing", Phase163_10Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase163-11", "Phase 163-11: validation for MCAP DataLoader, Remote File, and Replay Engine review fixes", Phase163_11Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase163-12", "Phase 163-12: validation for schema catalog and identity review fixes", Phase163_12Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            // Promoted after the stale source-shape guard was replaced with an
            // independent descriptor-edge behavior check (the old guard had
            // been red for 677 commits). Keep the semantic gate in the default set.
            Ci("--phase163-13", "Phase 163-13: validation for protobuf/JSON builder review fixes", Phase163_13Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase163-14", "Phase 163-14: validation for publisher base, cadence, and output policy review fixes", Phase163_14Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase163-15", "Phase 163-15: validation for camera publisher and editor review fixes", Phase163_15Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase163-16", "Phase 163-16: validation for video sidecar and codec review fixes", Phase163_16Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase163-17", "Phase 163-17: validation for point-cloud, LaserScan, and geometry payload fixes", Phase163_17Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase163-18", "Phase 163-18: validation for virtual LiDAR, IMU, and sensor simulation fixes", Phase163_18Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase163-20", "Phase 163-20: validation for ROS2 Bridge and R2FU boundary review fixes", Phase163_20Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase163-22", "Phase 163-22: validation for Terun emitter model and descriptor contracts", Phase163_22Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase163-23", "Phase 163-23: validation for source generator and analyzer behavior", Phase163_23Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase163-24", "Phase 163-24: validation for schema evidence and build tooling guards", Phase163_24Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase163-25", "Phase 163-25: validation for Inspector UI lifecycle and state guards", Phase163_25Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase163-26", "Phase 163-26: validation for editor native helper, certificate,", Phase163_26Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Structural),
            Ci("--phase163-32", "Phase 163-32: validation for Lyrical runtime selection and Zenoh package hardening", Phase163_32Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Structural),
            Ci("--phase163-35", "Phase 163-35: validation for demo sensor and manual smoke review boundaries", Phase163_35Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Structural),
            Ci("--phase163-38", "Phase 163-38: source constraints on replay cursor HTTP endpoint, tick handling and Foxglove extension wiring", Phase163_38Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Structural),
            Ci("--phase163-46", "Phase 163-46: phase163-46 mid protocol and session validation review closure", Phase163_46Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Structural),
            Ci("--phase163-54", "Phase 163-54: review follow-up guard for Phase 138 sensor validations", Phase163_54Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Structural),
            Ci("--phase164-4", "Phase 164-4: source constraints on asset, parameter, graph and service allocations", Phase164_4Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Structural),
            Ci("--phase164-6", "Phase 164-6: service encoding caches and frame encoder wire format", Phase164_6Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase164-8", "Phase 164-8: source constraints on cursor endpoint and replay engine buffer reuse", Phase164_8Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Structural),
            Ci("--phase164-11", "Phase 164-11: source constraints on remote manifest, replay context and engine caches", Phase164_11Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Structural),
            Ci("--phase164-12", "Phase 164-12: source constraints on Protobuf descriptor caching and ordering", Phase164_12Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Structural),
            Ci("--phase164-13", "Phase 164-13: protocol hot paths, ROS1 service encoding and time utility caches", Phase164_13Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase164-14", "Phase 164-14: Terun hub topic metadata, rate resolution and warning dedup caches", Phase164_14Validation.Validate, includeInDefault: true, evidence: ValidationEvidence.Behavior),
            Ci("--phase164-15", "Phase 164-15: source constraints on camera capture, readback and JPEG buffer ownership", Phase164_15Validation.Validate,
                evidence: ValidationEvidence.Structural),
            Ci("--phase164-16", "Phase 164-16: source constraints on H.264 packetizers, Media Foundation queues and sidecar diagnostics", Phase164_16Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Structural),
            Ci("--phase164-17", "Phase 164-17: source constraints on LaserScan JSON, PointCloud layout and QoS sampling", Phase164_17Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Structural),
            Ci("--phase164-18", "Phase 164-18: source constraints on LiDAR scan precomputation, rigid transforms and virtual IMU caches", Phase164_18Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase164-22", "Phase 164-22: source constraints on Terun generation model ordering, writes and hashing", Phase164_22Validation.Validate, evidence: ValidationEvidence.Structural),
            Ci("--phase164-23", "Phase 164-23: source constraints on source generator scans and freshness checks", Phase164_23Validation.Validate, evidence: ValidationEvidence.Structural),
            Ci("--phase164-24", "Phase 164-24: source constraints on build preprocess, manifest writers and PlayMode refresh", Phase164_24Validation.Validate, evidence: ValidationEvidence.Structural),
            Ci("--phase164-28", "Phase 164-28: source constraints on R2FU executor, frame name and snapshot caches", Phase164_28Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Structural),
            Ci("--phase164-34", "Phase 164-34: source constraints on maze sample, camera and transform publisher reuse", Phase164_34Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Structural),
            Ci("--phase164-35", "Phase 164-35: source constraints on IMU and LiDAR sensor caches and smoke harness state handling", Phase164_35Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase164-36", "Phase 164-36: source constraints on render pipeline, lighting variants and scene loading", Phase164_36Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Structural),
            Ci("--phase164-38", "Phase 164-38: source constraints on replay cursor endpoint, drain and extension allocations", Phase164_38Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Structural),
            Ci("--phase164-43", "Phase 164-43: source constraints on schema generators skipping identical writes", Phase164_43Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Structural),
            Ci("--phase164-46", "Phase 164-46: source constraints on session and validation helper optimizations", Phase164_46Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Structural),
            Ci("--phase164-47", "Phase 164-47: source constraints on MCAP fixtures, replay scratch state and property cache", Phase164_47Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Structural),
            Ci("--phase164-48", "Phase 164-48: source constraints on WebSocket handshake, admission snapshots and token waits", Phase164_48Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Structural),
            Ci("--phase164-49", "Phase 164-49: source constraints on generation validation, Roslyn caches and schema registry", Phase164_49Validation.Validate, evidence: ValidationEvidence.Structural),
            Ci("--phase164-50", "Phase 164-50: source constraints on build fallback, TerunService and reflection caches", Phase164_50Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Structural),
            Ci("--phase164-55", "Phase 164-55: optimization guards for Phase 139 remote timeline paths", Phase164_55Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Structural),
            Local("--phase138", "Phase 138: Virtual LiDAR Digital Twin validation", Phase138Validation.Validate, evidence: ValidationEvidence.Behavior),
            Local("--phase138b", "Phase 138B: multi-vendor LiDAR middleware validation", Phase138BValidation.Validate, evidence: ValidationEvidence.Behavior),
            Local("--phase138c2", "Phase 138C2: regression checks for shared-channel routing and subscription ids", Phase138C2Validation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase138h", "Phase 138H: validation for shared timeline and streaming LiDAR scan state", Phase138HValidation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase138i", "Phase 138I: validation for full-fidelity OS-2-128 10Hz point-cloud throughput", Phase138IValidation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase138j", "Phase 138J: validation for async JPEG camera budget and payload rules", Phase138JValidation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            // 138K: camera video dimension hardening + diagnostics.
            Ci("--phase138k", "Phase 138K: validation for video camera dimension and diagnostics rules", Phase138KValidation.Validate, includeInDefault: false, evidence: ValidationEvidence.Structural),
            // 138L: standard sensor_msgs PointCloud2 SLAM pipeline.
            Ci("--phase138l", "Phase 138L: validation for SLAM PointCloud2 native pipeline boundaries", Phase138LValidation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            // 138M: cart-mounted camera time sync and standard ROS camera schemas.
            Ci("--phase138m", "Phase 138M: validation for cart-mounted camera time sync and ROS camera schemas", Phase138MValidation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase138p", "Phase 138P: code-review remediation regression coverage", Phase138PValidation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase138t", "Phase 138T: validation for camera raw sensor_msgs/Image native DDS output", Phase138TValidation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase138u", "Phase 138U: validation for LiDAR PointCloud2 visualization deskew contracts", Phase138UValidation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase138s", "Phase 138S: IMU native DDS output contract checks", Phase138SValidation.Validate, includeInDefault: false,
                evidence: ValidationEvidence.Behavior | ValidationEvidence.Structural),
            Ci("--phase139b", "Phase 139B: validation for the official Remote Data Loader HTTP backend contract", Phase139BValidation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase139d", "Phase 139D: validation for the Unity cursor bridge feasibility surface", Phase139DValidation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase140-1", "Phase 140-1: validates Phase 140-1 runtime facade and lifecycle review fixes", Phase140_1Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase140-2", "Phase 140-2: validates Phase 140-2 session protocol and registry review fixes", Phase140_2Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase140-3", "Phase 140-3: validates Phase 140-3 recording/replay controller review fixes", Phase140_3Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase140-4", "Phase 140-4: validates Phase 140-4 publisher base lifecycle review fixes", Phase140_4Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase140-5", "Phase 140-5: validates Phase 140-5 replay object adapter review fixes", Phase140_5Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase140-7", "Phase 140-7: validates Phase 140-7 protocol frame and runtime utility review fixes", Phase140_7Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase140-8", "Phase 140-8: validates Phase 140-8 MCAP writer and recording pipeline review fixes", Phase140_8Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase140-9", "Phase 140-9: validates Phase 140-9 MCAP reader and indexing review fixes", Phase140_9Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase140-11", "Phase 140-11: validates Phase 140-11 MCAP DataLoader and remote-file review fixes", Phase140_11Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase140-12", "Phase 140-12: validates Phase 140-12 schema registry and message definition review fixes", Phase140_12Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase140-13", "Phase 140-13: validates Phase 140-13 protobuf builder and typed publisher review fixes", Phase140_13Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase140-14", "Phase 140-14: validates Phase 140-14 camera publisher and async pipeline review fixes", Phase140_14Validation.Validate,
                evidence: ValidationEvidence.Behavior | ValidationEvidence.Structural),
            Ci("--phase140-15", "Phase 140-15: regression coverage for video encoding sidecar review fixes", Phase140_15Validation.Validate,
                evidence: ValidationEvidence.Behavior | ValidationEvidence.Structural),
            Ci("--phase140-16", "Phase 140-16: regression coverage for point-cloud, LaserScan, and Draco review fixes", Phase140_16Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase140-17", "Phase 140-17: regression coverage for virtual LiDAR and IMU sensor lifecycle fixes", Phase140_17Validation.Validate, includeInDefault: false,
                evidence: ValidationEvidence.Behavior | ValidationEvidence.Structural),
            Ci("--phase140g", "Phase 140G: IMU covariance and serializer allocation validation", Phase140GValidation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase140h", "Phase 140H: publish cadence diagnostics and fixed-time scheduler boundary validation", Phase140HValidation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase140h2", "Phase 140H2: IMU WebSocket visualization burst boundary validation", Phase140H2Validation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase140j", "Phase 140J: replay enable-failure diagnostics and cursor gate validation", Phase140JValidation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase141a", "Terun conditional publish gates", TerunConditionalPublishGateValidation.Validate, evidence: ValidationEvidence.Behavior),
            Ci("--phase141b", "TerunService declarative RPC", TerunServiceDeclarativeRpcValidation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase141c", "TerunService DTO serialization analyzer", TerunServiceDtoSerializationAnalyzerValidation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase141e", "TerunService editor schema polish", TerunServiceEditorSchemaPolishValidation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
            Ci("--phase141f", "TerunService DTO graph walker convergence", TerunServiceDtoGraphWalkerConvergenceValidation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),
        });
        static PhaseValidationRegistry()
        {
            var flagIndex = new Dictionary<string, PhaseValidationCase>(StringComparer.Ordinal);
            foreach (var item in All)
            {
                foreach (var flag in item.AllFlags())
                {
                    if (!flagIndex.TryAdd(flag, item))
                        throw new InvalidOperationException("Duplicate validation flag registered: " + flag);
                }
            }
            FlagIndex = flagIndex;
            var duplicateName = All
                .GroupBy(item => item.Name, StringComparer.Ordinal)
                .FirstOrDefault(group => group.Count() > 1);
            if (duplicateName != null)
                throw new InvalidOperationException("Duplicate validation name registered: " + duplicateName.Key);
            var phaseOnlyName = All.FirstOrDefault(item =>
                PhaseOnlyNamePattern.IsMatch(item.Name)
                && !LegacyPhaseOnlyNames.Contains(item.Name));
            if (phaseOnlyName != null)
                throw new InvalidOperationException(
                    "Validation name must be descriptive, not just a phase number: " + phaseOnlyName.Name);

            var unclassified = All.FirstOrDefault(item => item.Evidence == ValidationEvidence.None);
            if (unclassified != null)
                throw new InvalidOperationException("Validation evidence classification is required: " + unclassified.Name);
        }

        /// <summary>
        /// Returns the default validation set for the current runtime.
        /// </summary>
}
}
