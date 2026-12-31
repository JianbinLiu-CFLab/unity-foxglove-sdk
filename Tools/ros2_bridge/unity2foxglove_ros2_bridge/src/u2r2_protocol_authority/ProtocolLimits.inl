
ProtocolLimits::ProtocolLimits(std::map<std::string, uint64_t> values)
: values_(std::move(values))
{
  ValidateLimits(values_);
}

ProtocolLimits ProtocolLimits::defaults()
{
  constexpr uint64_t fixed = 16;
  constexpr uint64_t header = 64U * 1024U;
  constexpr uint64_t payload = 64U * 1024U * 1024U;
  constexpr uint64_t maximum_frame = fixed + header + payload;
  return ProtocolLimits({{
    {"maxConnections", 9},
    {"maxDataSessions", 1},
    {"maxProbes", 8},
    {"maxContracts", 64},
    {"maxOutstandingRequests", 8},
    {"maxReplayEntries", 16},
    {"maxReplayBytes", maximum_frame + fixed + header},
    {"maxTombstones", 32},
    {"fixedFrameBytes", fixed},
    {"maxHeaderBytes", header},
    {"maxPayloadBytes", payload},
    {"maxTransientBytes", maximum_frame * 2U},
    {"maxInFlightBytes", maximum_frame * 2U},
    {"maxQueuedBytes", maximum_frame * 4U},
    {"maxTotalQueueDepth", 128},
    {"maxPerContractQueueDepth", 8},
    {"maxPerContractQueueBytes", maximum_frame * 2U},
    {"reservedControlQueueDepth", 8},
    {"reservedControlQueueBytes", 1024U * 1024U},
    {"controlBurstLimit", 2},
    {"handshakeTimeoutMs", 5000},
    {"partialFrameTimeoutMs", 2000},
    {"readTimeoutMs", 5000},
    {"writeTimeoutMs", 5000},
    {"joinTimeoutMs", 5000},
    {"shutdownTimeoutMs", 10000},
    {"maxJsonDepth", 64},
  }});
}

ProtocolLimits ProtocolLimits::from_diagnostic_snapshot(
  const std::map<std::string, uint64_t> & values)
{
  return ProtocolLimits(values);
}

ProtocolLimits ProtocolLimits::with(
  std::initializer_list<std::pair<const std::string, uint64_t>> overrides) const
{
  auto values = values_;
  for (const auto & [name, value] : overrides) {
    if (values.find(name) == values.end()) {
      InvalidConfiguration("unknown U2R2 limit: " + name);
    }
    values[name] = value;
  }
  return ProtocolLimits(std::move(values));
}

std::map<std::string, uint64_t> ProtocolLimits::to_diagnostic_snapshot() const
{
  return values_;
}

uint64_t ProtocolLimits::value(const std::string & name) const
{
  return values_.at(name);
}

#define U2R2_LIMIT_ACCESSOR(method, name) \
  uint64_t ProtocolLimits::method() const {return value(name);}
U2R2_LIMIT_ACCESSOR(max_connections, "maxConnections")
U2R2_LIMIT_ACCESSOR(max_data_sessions, "maxDataSessions")
U2R2_LIMIT_ACCESSOR(max_probes, "maxProbes")
U2R2_LIMIT_ACCESSOR(max_contracts, "maxContracts")
U2R2_LIMIT_ACCESSOR(max_outstanding_requests, "maxOutstandingRequests")
U2R2_LIMIT_ACCESSOR(max_replay_entries, "maxReplayEntries")
U2R2_LIMIT_ACCESSOR(max_replay_bytes, "maxReplayBytes")
U2R2_LIMIT_ACCESSOR(max_tombstones, "maxTombstones")
U2R2_LIMIT_ACCESSOR(fixed_frame_bytes, "fixedFrameBytes")
U2R2_LIMIT_ACCESSOR(max_header_bytes, "maxHeaderBytes")
U2R2_LIMIT_ACCESSOR(max_payload_bytes, "maxPayloadBytes")
U2R2_LIMIT_ACCESSOR(max_transient_bytes, "maxTransientBytes")
U2R2_LIMIT_ACCESSOR(max_in_flight_bytes, "maxInFlightBytes")
U2R2_LIMIT_ACCESSOR(max_queued_bytes, "maxQueuedBytes")
U2R2_LIMIT_ACCESSOR(max_total_queue_depth, "maxTotalQueueDepth")
U2R2_LIMIT_ACCESSOR(max_per_contract_queue_depth, "maxPerContractQueueDepth")
U2R2_LIMIT_ACCESSOR(max_per_contract_queue_bytes, "maxPerContractQueueBytes")
U2R2_LIMIT_ACCESSOR(reserved_control_queue_depth, "reservedControlQueueDepth")
U2R2_LIMIT_ACCESSOR(reserved_control_queue_bytes, "reservedControlQueueBytes")
U2R2_LIMIT_ACCESSOR(control_burst_limit, "controlBurstLimit")
U2R2_LIMIT_ACCESSOR(handshake_timeout_ms, "handshakeTimeoutMs")
U2R2_LIMIT_ACCESSOR(partial_frame_timeout_ms, "partialFrameTimeoutMs")
U2R2_LIMIT_ACCESSOR(read_timeout_ms, "readTimeoutMs")
U2R2_LIMIT_ACCESSOR(write_timeout_ms, "writeTimeoutMs")
U2R2_LIMIT_ACCESSOR(join_timeout_ms, "joinTimeoutMs")
U2R2_LIMIT_ACCESSOR(shutdown_timeout_ms, "shutdownTimeoutMs")
U2R2_LIMIT_ACCESSOR(max_json_depth, "maxJsonDepth")
#undef U2R2_LIMIT_ACCESSOR
