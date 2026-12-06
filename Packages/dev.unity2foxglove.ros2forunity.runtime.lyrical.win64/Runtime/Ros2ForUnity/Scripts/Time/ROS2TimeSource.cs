// Copyright 2022 Robotec.ai.
// Modifications Copyright (c) 2026 Jianbin Liu.
//
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//     http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.

using System;
using System.Threading;
using UnityEngine;

namespace ROS2
{

/// <summary>
/// ROS 2 clock time source that uses ROS system time.
/// </summary>
/// <remarks>
/// This source requires an initialized ros2cs context. It lazily creates the underlying ROS 2 clock on
/// first use and disposes it with the time source. Simulated time is not supported.
/// </remarks>
public class ROS2TimeSource : ITimeSource, IDisposable
{
  private readonly object clockMutex = new object();
  private ROS2.Clock clock;
  private volatile bool clockDisposed;
  private int unavailableWarning;

  /// <summary>
  /// Acquires the current ROS 2 clock value.
  /// </summary>
  /// <returns>False when ROS 2 is not initialized or has already shut down; otherwise true.</returns>
  public bool GetTime(out int seconds, out uint nanoseconds)
  {
    seconds = 0;
    nanoseconds = 0;
    if (clockDisposed)
      return false;
    if (!ROS2.Ros2cs.Ok())
    {
      if (Interlocked.Exchange(ref unavailableWarning, 1) == 0)
        Debug.LogWarning("Cannot acquire valid ros time, ros either not initialized or shut down already");
      return false;
    }
    if (Volatile.Read(ref unavailableWarning) != 0)
      Interlocked.Exchange(ref unavailableWarning, 0);

    RosTime now;
    lock (clockMutex)
    {
      if (clockDisposed)
        return false;
      if (clock == null)
      { // Create a clock which uses system time.
        clock = new ROS2.Clock();
      }
      now = clock.Now;
    }

    seconds = now.sec;
    nanoseconds = now.nanosec;
    return true;
  }

  /// <summary>
  /// Releases the lazily-created ros2cs clock, if one was created.
  /// </summary>
  public void Dispose()
  {
    lock (clockMutex)
    {
      clockDisposed = true;
      if (clock != null)
      {
        clock.Dispose();
        clock = null;
      }
    }
  }
}

}  // namespace ROS2
