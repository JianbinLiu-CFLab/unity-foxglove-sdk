// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Rerun.Tests
// Purpose: Executes Plan 246 rerun.rrd spec vectors against Terun.Rerun public APIs and official comparator.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using Xunit;

namespace Terun.Rerun.Tests
{
    /// <summary>Verifies Plan 246 rerun.rrd container spec vectors using Terun.Rerun public APIs.</summary>
    public sealed class RerunLibrarySpecConformanceTests
    {
        /// <summary>Writes all public-API rerun.rrd spec entries in None and LZ4 modes and verifies exact match via official compare_rrd.py.</summary>
        [OfficialRerunFact]
        public async System.Threading.Tasks.Task PublicRerunRrdSpecSceneMatchesOfficialComparator()
        {
            var repoRoot = OfficialRerunToolchain.LocateRepoRoot();
            var vectorPath = Path.Combine(repoRoot, "spec", "vectors", "rerun.rrd", "container.json");
            Assert.True(File.Exists(vectorPath), $"Missing spec vector: '{vectorPath}'.");

            using var doc = JsonDocument.Parse(File.ReadAllText(vectorPath));
            Assert.Equal("rerun.rrd", doc.RootElement.GetProperty("capability").GetString());

            var tempDir = Path.Combine(Path.GetTempPath(), "terun-rerun-spec-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            try
            {
                var executedVectors = 0;
                foreach (var vector in doc.RootElement.GetProperty("vectors").EnumerateArray())
                {
                    if (vector.TryGetProperty("retired", out var retired) && retired.GetBoolean())
                        continue;

                    var input = vector.GetProperty("input");
                    Assert.Equal("rrd-scene", input.GetProperty("kind").GetString());

                    // 1. Verify official_sample.rrd passes official rerun rrd verify and spec comparator.
                    var officialRrd = Path.Combine(
                        repoRoot,
                        "spec",
                        "vectors",
                        "rerun.rrd",
                        input.GetProperty("officialFile").GetString().Replace('/', Path.DirectorySeparatorChar));
                    Assert.True(File.Exists(officialRrd), $"Missing official sample: '{officialRrd}'.");
                    await OfficialRerunToolchain.VerifyRrdWithOfficialCliAsync(officialRrd);

                    // 2. Write every entry supported by RerunOutputSession public APIs in both None and LZ4 modes.
                    foreach (var compression in new[] { RerunRecordingCompression.None, RerunRecordingCompression.Lz4 })
                    {
                        var outRrd = Path.Combine(tempDir, $"spec_{executedVectors}_{compression}.rrd");
                        var writtenTotal = WritePublicSpecEntries(input, outRrd, compression);
                        Assert.True(writtenTotal > 0);

                        await OfficialRerunToolchain.VerifyRrdWithOfficialCliAsync(outRrd);

                        const string compareScript =
                            "import json, sys\n" +
                            "from pathlib import Path\n" +
                            "sys.path.insert(0, str(Path(sys.argv[1]) / 'spec' / 'tools'))\n" +
                            "import compare_rrd\n" +
                            "vec_doc = json.loads(Path(sys.argv[2]).read_text(encoding='utf-8'))\n" +
                            "vec = [v for v in vec_doc['vectors'] if not v.get('retired')][int(sys.argv[3])]\n" +
                            "official_errors = compare_rrd.compare_rrd_file(Path(sys.argv[5]), vec)\n" +
                            "assert not official_errors, 'official_sample mismatch:\\n' + '\\n'.join(official_errors)\n" +
                            "excluded_entities = {'/world/lines'}\n" +
                            "expected_rows = [\n" +
                            "    r for r in vec['expected']['rows']\n" +
                            "    if r['entityPath'] not in excluded_entities and 'Clear:is_recursive' not in r['components']\n" +
                            "]\n" +
                            "actual = compare_rrd.read_rrd_via_official(Path(sys.argv[4]))\n" +
                            "errors = compare_rrd.compare_rrd_dict(actual, {'rows': expected_rows})\n" +
                            "assert not errors, '\\n'.join(errors)\n" +
                            "print('SPEC_COMPARE_OK', len(expected_rows))\n";

                        var (code, stdout, stderr) = await OfficialRerunToolchain.RunPythonAsync(
                            new[]
                            {
                                "-c",
                                compareScript,
                                repoRoot,
                                vectorPath,
                                executedVectors.ToString(CultureInfo.InvariantCulture),
                                outRrd,
                                officialRrd,
                            });
                        Assert.True(code == 0, $"Spec compare_rrd failed for {compression} ({code}):\n{stderr}\n{stdout}");
                        Assert.Contains($"SPEC_COMPARE_OK {writtenTotal}", stdout, StringComparison.Ordinal);
                    }

                    executedVectors++;
                }

                Assert.True(executedVectors > 0);
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }

        private static int WritePublicSpecEntries(JsonElement input, string outputPath, RerunRecordingCompression compression)
        {
            var appId = input.GetProperty("applicationId").GetString();
            var hasWorldViewCoords = false;
            foreach (var entry in input.GetProperty("entries").EnumerateArray())
            {
                if (string.Equals(entry.GetProperty("archetype").GetString(), "ViewCoordinates", StringComparison.Ordinal)
                    && string.Equals(entry.GetProperty("entityPath").GetString(), "/world", StringComparison.Ordinal))
                {
                    hasWorldViewCoords = true;
                }
            }

            using var session = new RerunOutputSession(new RerunOutputSessionOptions
            {
                OutputMode = RerunOutputMode.FileOnly,
                RrdPath = outputPath,
                ApplicationId = appId,
                RecordingCompression = compression,
                WriteViewCoordinates = hasWorldViewCoords,
                ShutdownTimeoutMilliseconds = 10_000,
            });

            var writtenRows = 0;
            foreach (var entry in input.GetProperty("entries").EnumerateArray())
            {
                var entityPath = entry.GetProperty("entityPath").GetString();
                var isStatic = entry.GetProperty("static").GetBoolean();
                var archetype = entry.GetProperty("archetype").GetString();
                var data = entry.GetProperty("data");
                var snapshot = isStatic ? new RerunTimelineSnapshot() : ParseSnapshot(entry.GetProperty("timelines"));

                switch (archetype)
                {
                    case "ViewCoordinates":
                        // Emitted as opening static message via WriteViewCoordinates = true.
                        break;
                    case "Boxes3D":
                        Assert.True(session.WriteBoxes3D(entityPath, ParseBoxes(data.GetProperty("boxes")), snapshot));
                        writtenRows++;
                        break;
                    case "Scalars":
                        Assert.True(session.WriteScalar(entityPath, data.GetProperty("value").GetDouble(), snapshot));
                        writtenRows++;
                        break;
                    case "TextLog":
                        Assert.True(session.WriteTextLog(
                            entityPath,
                            data.GetProperty("text").GetString(),
                            data.GetProperty("level").GetString(),
                            snapshot));
                        writtenRows++;
                        break;
                    case "Transform3D":
                        var tr = ReadFloatArray(data.GetProperty("translation"));
                        var q = ReadFloatArray(data.GetProperty("rotationXyzw"));
                        Assert.True(session.WriteTransform3D(entityPath, tr[0], tr[1], tr[2], q[0], q[1], q[2], q[3], snapshot));
                        writtenRows++;
                        break;
                    case "Points3D":
                        Assert.True(session.WritePoints3D(entityPath, ParsePoints(data.GetProperty("points")), snapshot));
                        writtenRows++;
                        break;
                    case "EncodedImage":
                        Assert.True(session.WriteEncodedImage(
                            entityPath,
                            Convert.FromHexString(data.GetProperty("blobHex").GetString()),
                            data.GetProperty("mediaType").GetString(),
                            snapshot));
                        writtenRows++;
                        break;
                    case "LineStrips3D":
                        // Public RerunOutputSession enforces >= 2 vertices per strip; verify it rejects the 1-vertex spec strip cleanly.
                        Assert.False(session.WriteLineStrips3D(entityPath, ParseLineStrips(data.GetProperty("strips")), snapshot));
                        break;
                    case "Clear":
                        // WriteClear is internal on RerunOutputSession; covered by Unity.RerunSDK.RrdConformance.
                        break;
                    default:
                        throw new NotSupportedException($"Unsupported rerun.rrd spec archetype '{archetype}'.");
                }
            }

            session.Flush();
            session.Stop();
            Assert.False(session.Diagnostics.IsFaulted, session.Diagnostics.LastError);
            Assert.Equal(writtenRows, session.Diagnostics.Written);
            return writtenRows + (hasWorldViewCoords ? 1 : 0);
        }

        private static RerunTimelineSnapshot ParseSnapshot(JsonElement timelinesEl)
        {
            var entries = new List<RerunTimelineEntry>();
            foreach (var item in timelinesEl.EnumerateArray())
            {
                var name = item.GetProperty("name").GetString();
                var kind = item.GetProperty("kind").GetString() switch
                {
                    "sequence" => RerunTimelineKind.Sequence,
                    "duration_ns" => RerunTimelineKind.DurationNs,
                    "timestamp_ns" => RerunTimelineKind.TimestampNs,
                    var other => throw new NotSupportedException($"Unsupported timeline kind '{other}'."),
                };
                var value = long.Parse(item.GetProperty("valueInt64").GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture);
                entries.Add(new RerunTimelineEntry(name, value, kind));
            }
            return new RerunTimelineSnapshot(entries);
        }

        private static List<RerunBox3D> ParseBoxes(JsonElement array)
        {
            var list = new List<RerunBox3D>();
            foreach (var box in array.EnumerateArray())
            {
                var center = ReadFloatArray(box.GetProperty("center"));
                var half = ReadFloatArray(box.GetProperty("halfSize"));
                var rot = ReadFloatArray(box.GetProperty("rotationXyzw"));
                list.Add(new RerunBox3D(
                    new RerunVec3(center[0], center[1], center[2]),
                    new RerunVec3(half[0], half[1], half[2]),
                    new RerunQuat(rot[0], rot[1], rot[2], rot[3]),
                    box.GetProperty("colorRgba").GetUInt32()));
            }
            return list;
        }

        private static List<RerunPoint3DValue> ParsePoints(JsonElement array)
        {
            var list = new List<RerunPoint3DValue>();
            foreach (var pt in array.EnumerateArray())
            {
                var pos = ReadFloatArray(pt.GetProperty("position"));
                list.Add(new RerunPoint3DValue(
                    pos[0],
                    pos[1],
                    pos[2],
                    pt.GetProperty("colorRgba").GetUInt32(),
                    pt.GetProperty("radius").GetSingle()));
            }
            return list;
        }

        private static List<RerunLineStrip3D> ParseLineStrips(JsonElement array)
        {
            var list = new List<RerunLineStrip3D>();
            foreach (var strip in array.EnumerateArray())
            {
                var pts = new List<RerunVec3>();
                foreach (var pt in strip.GetProperty("points").EnumerateArray())
                {
                    var xyz = ReadFloatArray(pt);
                    pts.Add(new RerunVec3(xyz[0], xyz[1], xyz[2]));
                }
                list.Add(new RerunLineStrip3D(pts, strip.GetProperty("colorRgba").GetUInt32()));
            }
            return list;
        }

        private static float[] ReadFloatArray(JsonElement array)
        {
            var list = new List<float>();
            foreach (var item in array.EnumerateArray())
                list.Add(item.GetSingle());
            return list.ToArray();
        }
    }
}
