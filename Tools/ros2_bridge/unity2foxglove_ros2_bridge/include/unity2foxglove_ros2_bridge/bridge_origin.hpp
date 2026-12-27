// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tools/ros2_bridge
// Purpose: Bounded process-owned ROS 2 publisher-origin classification.

#pragma once

#include <array>
#include <atomic>
#include <cstddef>
#include <cstdint>
#include <functional>
#include <memory>
#include <mutex>
#include <utility>
#include <vector>

#include <rmw/types.h>

namespace unity2foxglove::ros2_bridge::runtime
{
enum class BridgeSampleOrigin
{
  external = 1,
  local = 2,
  missing = 3,
  ambiguous = 4,
};

class BridgeOriginRegistry final
{
public:
  explicit BridgeOriginRegistry(uint64_t maximum_publishers);
  ~BridgeOriginRegistry() noexcept;
  BridgeOriginRegistry(const BridgeOriginRegistry &) = delete;
  BridgeOriginRegistry & operator=(const BridgeOriginRegistry &) = delete;

  void register_local(const rmw_gid_t & publisher_gid);

  using OverflowCallback = std::function<void()>;

  /**
   * Makes room for another publisher. The last samples of this one can still
   * wait in a subscription, so the newest retired publishers stay local.
   * If a retired publisher must be evicted while subscriptions are active,
   * unknown GIDs fail closed as ambiguous until all subscriptions end, and
   * registered overflow observers are notified so data sessions can rebuild.
   */
  void retire_local(const rmw_gid_t & publisher_gid) noexcept;
  void acquire_subscription() noexcept;
  void release_subscription() noexcept;
  std::shared_ptr<void> add_overflow_observer(OverflowCallback callback);
  bool retired_overflowed() const noexcept;
  BridgeSampleOrigin classify(const rmw_gid_t & publisher_gid) const;
  uint64_t size() const;

private:
  using GidBytes = std::array<uint8_t, RMW_GID_STORAGE_SIZE>;
  struct OverflowObserverState;

  static bool TryRead(
    const rmw_gid_t & publisher_gid,
    GidBytes & bytes);
  void notify_overflow_observers() noexcept;

  const uint64_t maximum_publishers_;
  mutable std::mutex mutex_;
  std::vector<GidBytes> local_publishers_;
  std::vector<GidBytes> retired_publishers_;
  uint64_t active_subscriptions_{0U};
  std::atomic<bool> retired_overflowed_{false};
  std::shared_ptr<OverflowObserverState> observer_state_;
};
}  // namespace unity2foxglove::ros2_bridge::runtime
