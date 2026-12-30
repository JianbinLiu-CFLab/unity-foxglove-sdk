// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Rrd/Replay
// Purpose: Plays a recording: the file is read in the background, and the clock waits for it.

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Unity.RerunSDK.IO.Rrd
{
    /// <summary>
    /// The clock and the values of a replay. One thread calls it, and none of the calls waits for the file.
    /// </summary>
    internal sealed class RrdReplayPlayer : IDisposable
    {
        internal const int RowsPerPart = 2000;
        internal const int MaximumWaitingChanges = 20_000;
        private const double NanosecondsPerSecond = 1e9;
        private const double SecondsReadAhead = 2;

        private readonly Queue<RrdReplayChange> _waiting = new Queue<RrdReplayChange>();
        private readonly CancellationTokenSource _closing = new CancellationTokenSource();
        private Task<Part>? _work;
        private RrdReplayReader? _reader;
        private RrdReplayValues? _values;
        private long _first;
        private long _length;
        private long _position;
        private long _readUntil;
        private long? _target;

        /// <summary>Opens the file in the background and stops at the start.</summary>
        internal RrdReplayPlayer(Func<Stream> open)
            => _work = Task.Run(() =>
            {
                _reader = RrdReplayReader.Open(open());
                return PartAt(0, default);
            });

        private readonly struct Part
        {
            internal Part(long? start, List<RrdReplayChange> changes, long until)
            {
                Start = start;
                Changes = changes;
                Until = until;
            }

            /// <summary>The position whose values these are, or null for the changes that follow.</summary>
            internal long? Start { get; }

            internal List<RrdReplayChange> Changes { get; }
            internal long Until { get; }
        }

        /// <summary>The values at the start can be shown.</summary>
        internal bool IsOpen => _values != null && !HasFailed;

        /// <summary>The file is being opened or read.</summary>
        internal bool IsReading => _work != null || (_target != null && !HasFailed);

        internal bool IsPlaying { get; private set; }

        /// <summary>Why the replay cannot continue, or an empty string.</summary>
        internal string Error { get; private set; } = string.Empty;

        private bool HasFailed => Error.Length > 0;

        /// <summary>Only while the replay is open.</summary>
        internal IReadOnlyList<RrdReplayEntity> Entities => _reader!.Entities;

        /// <summary>Only while the replay is open.</summary>
        internal RrdReplayValues Values => _values!;

        /// <summary>Seconds since the start of the recording. After Seek, the values follow a moment later.</summary>
        internal double Time => (_target ?? _position) / NanosecondsPerSecond;

        /// <summary>In seconds. Zero until the file is open.</summary>
        internal double Length => _length / NanosecondsPerSecond;

        /// <summary>1 is the recorded speed. The replay does not move at 0 or less.</summary>
        internal double Speed { get; set; } = 1;

        internal bool Loop { get; set; }

        /// <summary>At the end, it starts again.</summary>
        internal void Play()
        {
            if (HasFailed) return;
            if (IsOpen && _target == null && _position == _length) Seek(0);
            IsPlaying = true;
        }

        internal void Pause() => IsPlaying = false;

        /// <summary>Goes to a time in seconds since the start. Times outside of the recording lead to its start or end.</summary>
        internal void Seek(double seconds)
        {
            if (HasFailed) return;
            _target = !(seconds > 0) ? 0 : (long)Math.Round(Math.Min(seconds * NanosecondsPerSecond, long.MaxValue / 2));
            if (IsOpen) _target = Math.Min(_target.Value, _length);
        }

        /// <summary>Moves the clock, if the replay is playing, and applies the changes up to the new time.</summary>
        internal void Advance(double seconds)
        {
            TakeFinishedWork();
            if (!IsOpen) return;
            if (IsPlaying && _target == null) MoveClock(seconds * Speed * NanosecondsPerSecond);
            while (_waiting.Count > 0 && _waiting.Peek().Age.Time <= _first + _position) _values!.Apply(_waiting.Dequeue());
            if (_work == null) StartWork();
        }

        public void Dispose()
        {
            _closing.Cancel();
            if (_work == null) _reader?.Dispose();
            else _work.ContinueWith(work =>
            {
                _ = work.Exception;
                _reader?.Dispose();
            }, TaskScheduler.Default);
        }

        private void MoveClock(double step)
        {
            if (_position == _length)
            {
                if (Loop && _length > 0) Seek(0);
                else IsPlaying = false;
                return;
            }
            if (!(step > 0)) return;
            _position += (long)Math.Min(step, Math.Min(_length, _readUntil - _first) - _position);
            if (_position == _length && !Loop) IsPlaying = false;
        }

        private void TakeFinishedWork()
        {
            if (_work == null || !_work.IsCompleted) return;
            var work = _work;
            _work = null;
            if (work.IsFaulted)
            {
                Error = work.Exception!.GetBaseException().Message;
                IsPlaying = false;
                return;
            }

            var part = work.Result;
            if (_values == null)
            {
                _values = new RrdReplayValues(_reader!.Entities);
                _first = _reader.FirstTime;
                _length = _reader.LastTime - _first;
                if (_target != null) _target = Math.Min(_target.Value, _length);
            }

            if (part.Start != null)
            {
                _waiting.Clear();
                _values.Reset();
                // Also shows the values on the way to the last target, for example while the user moves a slider.
                _position = part.Start.Value;
                if (_target == _position) _target = null;
                foreach (var change in part.Changes) _values.Apply(change);
            }
            else foreach (var change in part.Changes) _waiting.Enqueue(change);
            _readUntil = part.Until;
        }

        private void StartWork()
        {
            var token = _closing.Token;
            if (_target != null)
            {
                var target = _target.Value;
                _work = Task.Run(() => PartAt(target, token), token);
                return;
            }
            var now = _first + _position;
            var isReadAhead = _readUntil - now >= SecondsReadAhead * Math.Max(1, Speed) * NanosecondsPerSecond;
            if (_readUntil >= _first + _length || (_readUntil > now && (isReadAhead || _waiting.Count >= MaximumWaitingChanges))) return;
            _work = Task.Run(() =>
            {
                var (changes, until) = _reader!.ReadOn(RowsPerPart, token);
                return new Part(null, changes, Math.Min(until, _reader.LastTime));
            }, token);
        }

        private Part PartAt(long position, CancellationToken token)
        {
            var time = _reader!.FirstTime + position;
            return new Part(position, _reader.SeekTo(time, token), time);
        }
    }
}
