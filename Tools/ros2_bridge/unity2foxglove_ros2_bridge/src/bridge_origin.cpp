// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tools/ros2_bridge
// Purpose: Bounded process-owned ROS 2 publisher-origin classification.

#include "unity2foxglove_ros2_bridge/bridge_origin.hpp"

#include <algorithm>
#include <stdexcept>

namespace unity2foxglove::ros2_bridge::runtime
{
struct BridgeOriginRegistry::OverflowObserverState final
{
  std::mutex mutex;
  uint64_t next_id{0U};
  std::vector<std::pair<uint64_t, BridgeOriginRegistry::OverflowCallback>>
  observers;
};

BridgeOriginRegistry::BridgeOriginRegistry(uint64_t maximum_publishers)
: maximum_publishers_(maximum_publishers),
  observer_state_(std::make_shared<OverflowObserverState>())
{
  if (maximum_publishers_ == 0) {
    throw std::invalid_argument(
            "Bridge origin publisher capacity must be positive");
  }
  local_publishers_.reserve(static_cast<size_t>(maximum_publishers_));
  retired_publishers_.reserve(static_cast<size_t>(maximum_publishers_));
}

BridgeOriginRegistry::~BridgeOriginRegistry() noexcept = default;

bool BridgeOriginRegistry::TryRead(
  const rmw_gid_t & publisher_gid,
  GidBytes & bytes)
{
  if (
    publisher_gid.implementation_identifier == nullptr ||
    publisher_gid.implementation_identifier[0] == '\0')
  {
    return false;
  }
  std::copy(
    std::begin(publisher_gid.data),
    std::end(publisher_gid.data),
    bytes.begin());
  return std::any_of(
    bytes.begin(),
    bytes.end(),
    [](uint8_t value) {return value != 0U;});
}

void BridgeOriginRegistry::register_local(
  const rmw_gid_t & publisher_gid)
{
  GidBytes bytes{};
  if (!TryRead(publisher_gid, bytes)) {
    throw std::runtime_error(
            "the process-owned ROS publisher returned no usable GID");
  }
  std::lock_guard<std::mutex> lock(mutex_);
  if (
    static_cast<uint64_t>(local_publishers_.size()) >=
    maximum_publishers_)
  {
    throw std::runtime_error(
            "Bridge origin publisher capacity is exhausted");
  }
  local_publishers_.push_back(bytes);
}

void BridgeOriginRegistry::retire_local(
  const rmw_gid_t & publisher_gid) noexcept
{
  GidBytes bytes{};
  if (!TryRead(publisher_gid, bytes)) {
    return;
  }
  bool triggered_overflow = false;
  {
    std::lock_guard<std::mutex> lock(mutex_);
    const auto publisher = std::find(
      local_publishers_.begin(),
      local_publishers_.end(),
      bytes);
    if (publisher == local_publishers_.end()) {
      return;
    }
    local_publishers_.erase(publisher);
    if (
      static_cast<uint64_t>(retired_publishers_.size()) >=
      maximum_publishers_)
    {
      retired_publishers_.erase(retired_publishers_.begin());
      if (active_subscriptions_ > 0U) {
        triggered_overflow = !retired_overflowed_.exchange(
          true,
          std::memory_order_seq_cst);
      }
    }
    retired_publishers_.push_back(bytes);
  }
  if (triggered_overflow) {
    notify_overflow_observers();
  }
}

void BridgeOriginRegistry::acquire_subscription() noexcept
{
  std::lock_guard<std::mutex> lock(mutex_);
  ++active_subscriptions_;
}

void BridgeOriginRegistry::release_subscription() noexcept
{
  std::lock_guard<std::mutex> lock(mutex_);
  if (active_subscriptions_ == 0U) {
    return;
  }
  --active_subscriptions_;
  if (active_subscriptions_ == 0U) {
    retired_publishers_.clear();
    retired_overflowed_.store(false, std::memory_order_seq_cst);
  }
}

std::shared_ptr<void> BridgeOriginRegistry::add_overflow_observer(
  OverflowCallback callback)
{
  if (!callback) {
    throw std::invalid_argument("Bridge origin overflow callback is required");
  }
  uint64_t observer_id = 0U;
  {
    std::lock_guard<std::mutex> lock(observer_state_->mutex);
    observer_id = ++observer_state_->next_id;
    observer_state_->observers.emplace_back(observer_id, callback);
  }
  if (retired_overflowed_.load(std::memory_order_seq_cst)) {
    try {
      callback();
    } catch (...) {
    }
  }
  std::weak_ptr<OverflowObserverState> weak_state(observer_state_);
  return std::shared_ptr<void>(
    nullptr,
    [weak_state = std::move(weak_state), observer_id](void *) noexcept {
      if (const auto state = weak_state.lock()) {
        std::lock_guard<std::mutex> lock(state->mutex);
        auto & observers = state->observers;
        observers.erase(
          std::remove_if(
            observers.begin(),
            observers.end(),
            [observer_id](const auto & entry) {
              return entry.first == observer_id;
            }),
          observers.end());
      }
    });
}

bool BridgeOriginRegistry::retired_overflowed() const noexcept
{
  return retired_overflowed_.load(std::memory_order_acquire);
}

void BridgeOriginRegistry::notify_overflow_observers() noexcept
{
  std::vector<OverflowCallback> callbacks;
  try {
    std::lock_guard<std::mutex> lock(observer_state_->mutex);
    callbacks.reserve(observer_state_->observers.size());
    for (const auto & entry : observer_state_->observers) {
      callbacks.push_back(entry.second);
    }
  } catch (...) {
    return;
  }
  for (const auto & callback : callbacks) {
    try {
      callback();
    } catch (...) {
    }
  }
}

BridgeSampleOrigin BridgeOriginRegistry::classify(
  const rmw_gid_t & publisher_gid) const
{
  GidBytes bytes{};
  if (!TryRead(publisher_gid, bytes)) {
    return BridgeSampleOrigin::missing;
  }
  std::lock_guard<std::mutex> lock(mutex_);
  const auto matches = static_cast<uint64_t>(std::count(
      local_publishers_.begin(),
      local_publishers_.end(),
      bytes));
  if (matches == 0U) {
    const auto retired = std::find(
      retired_publishers_.begin(),
      retired_publishers_.end(),
      bytes);
    if (retired != retired_publishers_.end()) {
      return BridgeSampleOrigin::local;
    }
    return
      retired_overflowed_.load(std::memory_order_acquire)
      ? BridgeSampleOrigin::ambiguous
      : BridgeSampleOrigin::external;
  }
  return
    matches == 1U
    ? BridgeSampleOrigin::local
    : BridgeSampleOrigin::ambiguous;
}

uint64_t BridgeOriginRegistry::size() const
{
  std::lock_guard<std::mutex> lock(mutex_);
  return static_cast<uint64_t>(local_publishers_.size());
}
}  // namespace unity2foxglove::ros2_bridge::runtime
