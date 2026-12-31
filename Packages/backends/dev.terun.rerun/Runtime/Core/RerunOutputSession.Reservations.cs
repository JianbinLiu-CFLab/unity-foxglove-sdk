// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core
// Purpose: Keeps room in the output queues for rows that are encoded later.

using System;
using System.Linq;
using System.Threading;

namespace Unity.RerunSDK.Core
{
    public sealed partial class RerunOutputSession
    {
        private int _reservedRows;
        private long _reservedBytes;

        /// <summary>The outputs that have room for a small row at the moment.</summary>
        internal RerunOutputs OutputsWithRoom
        {
            get
            {
                const long smallRow = 1024;
                lock (_queueGate)
                    return !_accepting ? RerunOutputs.None
                        : (FileFits(smallRow) ? RerunOutputs.File : RerunOutputs.None)
                        | (_live?.CanAcceptPayloadSize(smallRow) == true ? RerunOutputs.Live : RerunOutputs.None);
            }
        }

        /// <summary>
        /// Room for rows that are encoded later. An output keeps room for all of them or for none, so it is known now which
        /// rows it will have. <see cref="Dispose"/> gives back the room that was not used.
        /// </summary>
        internal sealed class ReservedRows : IDisposable
        {
            private readonly RerunOutputSession _session;
            private readonly long _rowBytes;
            private int _inFile;
            private int _inViewer;

            internal ReservedRows(RerunOutputSession session, int inFile, int inViewer, long rowBytes)
            {
                _session = session;
                _rowBytes = rowBytes;
                _inFile = inFile;
                _inViewer = inViewer;
                Outputs = (inFile > 0 ? RerunOutputs.File : RerunOutputs.None)
                    | (inViewer > 0 ? RerunOutputs.Live : RerunOutputs.None);
            }

            /// <summary>The outputs that keep room for the rows.</summary>
            internal RerunOutputs Outputs { get; }

            /// <summary>Gives back the room of one row, which is then added under the same lock.</summary>
            internal void ReleaseRowLocked(RerunOutputs to)
            {
                if ((to & RerunOutputs.File) != 0 && _inFile > 0) ReleaseLocked(1, 0);
                if ((to & RerunOutputs.Live) != 0 && _inViewer > 0) ReleaseLocked(0, 1);
            }

            public void Dispose()
            {
                lock (_session._queueGate)
                    ReleaseLocked(_inFile, _inViewer);
            }

            private void ReleaseLocked(int inFile, int inViewer)
            {
                _inFile -= inFile;
                _inViewer -= inViewer;
                _session._reservedRows -= inFile;
                _session._reservedBytes -= inFile * _rowBytes;
                if (inViewer > 0) _session._live?.Release(inViewer, _rowBytes);
            }
        }

        /// <summary>The most bytes that a pose can need. A UTF-16 character takes at most three bytes.</summary>
        internal static long PoseBytes(string applicationId, int pathLength, RerunTimelineSnapshot snapshot)
            => 2560 + 3L * (applicationId.Length + pathLength) + snapshot.All().Sum(timeline => 272 + 6L * timeline.Name.Length);

        internal long PoseBytes(int pathLength, RerunTimelineSnapshot snapshot)
            => PoseBytes(_options.ApplicationId, pathLength, snapshot);

        /// <summary>Asks each output to keep room for this many rows of at most this size.</summary>
        internal ReservedRows Reserve(int inFile, int inViewer, long rowBytes)
        {
            lock (_queueGate)
            {
                var live = inViewer > 0 && _accepting && _live?.TryReserve(inViewer, rowBytes) == true;
                for (var i = 0; HasLive && !live && i < inViewer; i++) RejectLive();

                var file = inFile > 0 && _accepting && FileFits(rowBytes, inFile);
                if (file)
                {
                    _reservedRows += inFile;
                    _reservedBytes += inFile * rowBytes;
                }
                else if (HasFile && inFile > 0)
                {
                    Interlocked.Add(ref _dropped, inFile);
                    if (_accepting && !_fileFailed) _lastError = "Rerun output queue capacity was exceeded.";
                }
                return new ReservedRows(this, file ? inFile : 0, live ? inViewer : 0, rowBytes);
            }
        }
    }
}
