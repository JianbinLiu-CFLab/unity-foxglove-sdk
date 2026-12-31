std::vector<uint8_t> encode_v2_ok_response(
  const bridge_runtime::BridgeSessionProtocol & protocol,
  const u2r2::Message & request,
  const char * operation)
{
  nlohmann::json header = {
    {"op", operation},
    {"protocolVersion", 2},
    {"requestId", request.request_id},
    {"status", "ok"},
    {"sessionId", protocol.session_id()},
    {"connectionGeneration", protocol.connection_generation()},
  };
  if (request.operation == u2r2::Operation::Publish) {
    header["messageId"] = request.message_id;
  }
  return u2r2::encode_frame(header, {}, protocol.limits());
}

std::vector<uint8_t> encode_v2_error_response(
  const bridge_runtime::BridgeSessionProtocol & protocol,
  const u2r2::Message & request,
  const char * operation,
  const char * error_code,
  const std::string & message)
{
  bool terminal = false;
  if (!u2r2::try_get_stable_error_terminal(error_code, terminal)) {
    throw std::invalid_argument("v2 response requires a stable error code");
  }
  return u2r2::encode_frame(
    {
      {"op", operation},
      {"protocolVersion", 2},
      {"requestId", request.request_id},
      {"status", "error"},
      {"sessionId", protocol.session_id()},
      {"connectionGeneration", protocol.connection_generation()},
      {"errorCode", error_code},
      {"message", bounded_response_message(message)},
      {"terminal", terminal},
    },
    {},
    protocol.limits());
}

struct V2ErrorResponseRoute final
{
  u2r2::Operation operation;
  const char * name;
};

std::optional<V2ErrorResponseRoute> v2_error_response_route(
  u2r2::Operation request_operation,
  const std::string & error_code)
{
  std::optional<V2ErrorResponseRoute> route;
  switch (request_operation) {
    case u2r2::Operation::HealthPing:
      route = V2ErrorResponseRoute{
        u2r2::Operation::HealthPong,
        "health_pong"};
      break;
    case u2r2::Operation::PreparePublisher:
      route = V2ErrorResponseRoute{
        u2r2::Operation::PublisherReady,
        "publisher_ready"};
      break;
    case u2r2::Operation::Publish:
      route = V2ErrorResponseRoute{
        u2r2::Operation::PublishResult,
        "publish_result"};
      break;
    case u2r2::Operation::RegisterSubscription:
      route = V2ErrorResponseRoute{
        u2r2::Operation::SubscriptionReady,
        "subscription_ready"};
      break;
    case u2r2::Operation::UnregisterSubscription:
      route = V2ErrorResponseRoute{
        u2r2::Operation::SubscriptionRemoved,
        "subscription_removed"};
      break;
    default:
      break;
  }
  if (
    route &&
    u2r2::is_stable_error_allowed_for_response(
      error_code,
      route->operation))
  {
    return route;
  }
  if (u2r2::is_stable_error_allowed_for_response(
      error_code,
      u2r2::Operation::Fault))
  {
    return V2ErrorResponseRoute{u2r2::Operation::Fault, "fault"};
  }
  return std::nullopt;
}

bool schedule_v2_protocol_error(
  const std::vector<uint8_t> & request_wire,
  const u2r2::ProtocolError & error,
  bridge_runtime::BridgeSessionProtocol & protocol,
  const RosContextOk & context_ok)
{
  u2r2::Message request;
  try {
    request = u2r2::parse_v2(
      u2r2::decode_frame(request_wire, protocol.limits()));
  } catch (...) {
    return false;
  }
  if (!request.is_request) {
    return false;
  }
  const auto route = v2_error_response_route(
    request.operation,
    error.code());
  if (!route) {
    return false;
  }

  const auto response = encode_v2_error_response(
    protocol,
    request,
    route->name,
    error.code().c_str(),
    error.what());
  const auto deadline =
    std::chrono::steady_clock::now() +
    std::chrono::milliseconds(protocol.limits().join_timeout_ms());
  while (context_ok()) {
    try {
      protocol.enqueue_control(
        "protocol-error:" + std::to_string(request.request_id),
        response);
      return true;
    } catch (const u2r2::ProtocolError & enqueue_error) {
      if (
        enqueue_error.code() != "capacity_exceeded" ||
        enqueue_error.terminal() ||
        std::chrono::steady_clock::now() >= deadline)
      {
        return false;
      }
    }
    std::this_thread::sleep_for(std::chrono::milliseconds(1));
  }
  return false;
}

// The payload can be large, so the caller moves it into the result when it publishes.
BridgeFrame bridge_frame_from_v2_header(
  const nlohmann::json & header,
  u2r2::Operation operation)
{
  RawFrame raw{header, {0}};
  if (operation == u2r2::Operation::PreparePublisher) {
    raw.header["logTimeNs"] = 0;
    raw.header["sequence"] = 0;
  }
  return parse_publish_frame(raw);
}

void schedule_legacy_health_response(
  const bridge_runtime::FirstFrameClassification & first,
  bridge_runtime::BridgeSessionProtocol & protocol)
{
  const auto & request = *first.legacy_message;
  protocol.enqueue_control(
    "v1-health:" + request.request_id,
    u2r2::encode_frame(
      {
        {"op", "health_pong"},
        {"requestId", request.request_id},
        {"protocolVersion", kHealthProtocolVersion},
        {"status", "ok"},
        {"sidecarName", kSidecarName},
        {"sidecarVersion", kSidecarVersion},
      },
      {},
      protocol.limits()));
}

void schedule_legacy_preparation(
  const std::vector<uint8_t> & wire,
  bridge_runtime::BridgeSessionProtocol & protocol,
  const std::function<BridgeNode &()> & require_bridge)
{
  auto reservation =
    protocol.try_reserve_control(kControlResponseReservationBytes);
  if (!reservation) {
    throw u2r2::ProtocolError(
            "capacity_exceeded",
            "no response capacity remains for legacy publisher preparation",
            false);
  }

  auto raw = raw_frame_from_wire(wire, protocol.limits());
  const auto request_id = publisher_request_id(raw);
  nlohmann::json response;
  try {
    const auto request = parse_prepare_publisher_frame(raw);
    try {
      require_bridge().prepare(request.frame);
      response = publisher_ready_ok(request.request_id);
    } catch (const PublisherContractConflictException & ex) {
      response = publisher_ready_error(
        request.request_id,
        "publisher_contract_conflict",
        bounded_response_message(ex.what()));
    } catch (const std::exception & ex) {
      response = publisher_ready_error(
        request.request_id,
        "publisher_unavailable",
        bounded_response_message(ex.what()));
    }
  } catch (const std::exception & ex) {
    response = publisher_ready_error(
      request_id,
      "invalid_contract",
      bounded_response_message(ex.what()));
  }

  auto exact = u2r2::encode_frame(response, {}, protocol.limits());
  reservation->commit(
    u2r2::OutboundFrame::control(
      "v1-prepare:" + request_id,
      std::move(exact)));
}

void dispatch_owned_legacy_data_frame(
  const std::vector<uint8_t> & wire,
  bridge_runtime::BridgeSessionProtocol & protocol,
  const std::function<BridgeNode &()> & require_bridge,
  const rclcpp::Logger & logger)
{
  const auto legacy = u2r2::parse_legacy_v1_first_frame(wire);
  if (legacy.operation == "health_ping") {
    throw u2r2::ProtocolError(
            "invalid_frame",
            "legacy health probes require a dedicated one-shot connection",
            true);
  }
  if (legacy.operation == "prepare_publisher") {
    schedule_legacy_preparation(wire, protocol, require_bridge);
    return;
  }

  try {
    const auto frame =
      parse_publish_frame(raw_frame_from_wire(wire, protocol.limits()));
    require_bridge().publish(frame);
  } catch (const std::exception & ex) {
    RCLCPP_WARN(
      logger,
      "[unity2foxglove_ros2_bridge] dropped legacy publish frame: %s",
      ex.what());
  }
}

void run_owned_legacy_data_session(
  SocketHandle client_fd,
  bridge_runtime::BridgeSessionProtocol & protocol,
  const std::function<BridgeNode &()> & require_bridge,
  const rclcpp::Logger & logger,
  const RosContextOk & context_ok)
{
  while (context_ok()) {
    try {
      const auto wire =
        read_accounted_wire_frame(client_fd, protocol, context_ok);
      dispatch_owned_legacy_data_frame(
        wire.bytes,
        protocol,
        require_bridge,
        logger);
      drain_session_writer(client_fd, protocol);
    } catch (const ClientClosedException &) {
      return;
    }
  }
}

bridge_runtime::ReplayMutationResult dispatch_owned_v2_request(
  const u2r2::Message & request,
  const BridgeFrame * bridge_frame,
  bridge_runtime::BridgeSessionProtocol & protocol,
  const std::function<BridgeNode &()> & require_bridge)
{
  if (request.operation == u2r2::Operation::HealthPing) {
    return bridge_runtime::ReplayMutationResult::success(
      encode_v2_ok_response(protocol, request, "health_pong"));
  }

  if (request.operation == u2r2::Operation::PreparePublisher) {
    if (!bridge_frame) {
      throw std::logic_error("publisher preparation frame is required");
    }
    try {
      protocol.require_publisher_capacity(request);
      require_bridge().prepare(*bridge_frame);
      protocol.mark_publisher_ready(request);
      return bridge_runtime::ReplayMutationResult::success(
        encode_v2_ok_response(protocol, request, "publisher_ready"));
    } catch (const u2r2::ProtocolError & ex) {
      if (!u2r2::is_stable_error_allowed_for_response(
          ex.code(),
          u2r2::Operation::PublisherReady))
      {
        throw;
      }
      return bridge_runtime::ReplayMutationResult::error(
        encode_v2_error_response(
          protocol,
          request,
          "publisher_ready",
          ex.code().c_str(),
          ex.what()));
    } catch (const PublisherContractConflictException & ex) {
      return bridge_runtime::ReplayMutationResult::error(
        encode_v2_error_response(
          protocol,
          request,
          "publisher_ready",
          "invalid_contract",
          ex.what()));
    } catch (const std::exception & ex) {
      return bridge_runtime::ReplayMutationResult::error(
        encode_v2_error_response(
          protocol,
          request,
          "publisher_ready",
          "publisher_unavailable",
          ex.what()));
    }
  }

  if (request.operation == u2r2::Operation::Publish) {
    if (!bridge_frame) {
      throw std::logic_error("publish frame is required");
    }
    protocol.require_publisher_ready(request);
    try {
      require_bridge().publish_prepared(*bridge_frame);
      return bridge_runtime::ReplayMutationResult::success(
        encode_v2_ok_response(protocol, request, "publish_result"));
    } catch (const std::exception & ex) {
      return bridge_runtime::ReplayMutationResult::error(
        encode_v2_error_response(
          protocol,
          request,
          "publish_result",
          "invalid_contract",
          ex.what()));
    }
  }

  throw u2r2::ProtocolError(
          "invalid_frame",
          "the U2R2 operation is not supported by the publish sidecar",
          true);
}

struct DataSessionOverflowGuard final
{
  explicit DataSessionOverflowGuard(SocketHandle socket)
  : fd(socket)
  {
  }

  void trigger() noexcept
  {
    triggered.store(true, std::memory_order_release);
    std::lock_guard<std::mutex> lock(mutex);
    if (!closed && !shutdown_requested && fd != kInvalidSocket) {
      shutdown_requested = true;
      shutdown_socket_both(fd);
    }
  }

  void disarm() noexcept
  {
    std::lock_guard<std::mutex> lock(mutex);
    closed = true;
  }

  std::mutex mutex;
  bool closed{false};
  bool shutdown_requested{false};
  SocketHandle fd{kInvalidSocket};
  std::atomic<bool> triggered{false};
};

void run_owned_v2_data_session(
  SocketHandle client_fd,
  bridge_runtime::ProcessConnectionAuthority & authority,
  bridge_runtime::BridgeSessionProtocol & protocol,
  const std::function<BridgeNode &()> & require_bridge,
  const RosContextOk & context_ok)
{
  protocol.bind_v2_identity(authority.allocate_session_identity());
  auto overflow_guard = std::make_shared<DataSessionOverflowGuard>(client_fd);
  std::shared_ptr<void> overflow_observer;
  struct OverflowGuardScope final
  {
    std::shared_ptr<DataSessionOverflowGuard> guard;
    std::shared_ptr<void> & observer;
    ~OverflowGuardScope()
    {
      observer.reset();
      guard->disarm();
    }
  } overflow_scope{overflow_guard, overflow_observer};

  const RosContextOk session_ok =
    [&context_ok, overflow_guard]() {
      return context_ok() &&
             !overflow_guard->triggered.load(std::memory_order_acquire);
    };

  SessionSocketWriter writer(client_fd, protocol);
  try {
    while (session_ok()) {
      const auto wire =
        read_accounted_wire_frame(client_fd, protocol, session_ok);
      try {
        auto frame = u2r2::decode_frame(wire.bytes, protocol.limits());
        const auto request = protocol.parse_v2_request(frame);
        if (request.operation == u2r2::Operation::RegisterSubscription) {
          if (!overflow_observer) {
            if (const auto origins = require_bridge().origin_registry()) {
              overflow_observer = origins->add_overflow_observer(
                [overflow_guard]() noexcept {
                  overflow_guard->trigger();
                });
            }
          }
          (void)protocol.register_subscription(
            wire.bytes,
            request,
            kControlResponseReservationBytes,
            [&](const u2r2::ContractIdentity & identity,
              bridge_runtime::BridgeSerializedCallback callback) {
              return require_bridge().subscribe(
                identity,
                std::move(callback));
            });
          continue;
        }
        if (request.operation == u2r2::Operation::UnregisterSubscription) {
          (void)protocol.unregister_subscription(
            wire.bytes,
            request,
            kControlResponseReservationBytes);
          continue;
        }
        std::optional<BridgeFrame> bridge_frame;
        if (
          request.operation == u2r2::Operation::PreparePublisher ||
          request.operation == u2r2::Operation::Publish)
        {
          bridge_frame.emplace(bridge_frame_from_v2_header(
              frame.header,
              request.operation));
        }
        (void)protocol.execute_replayable(
          std::move(frame),
          request,
          kControlResponseReservationBytes,
          [&](std::vector<uint8_t> payload) {
            if (request.operation == u2r2::Operation::Publish) {
              bridge_frame->payload = std::move(payload);
            }
            return dispatch_owned_v2_request(
              request,
              bridge_frame ? &*bridge_frame : nullptr,
              protocol,
              require_bridge);
          });
      } catch (const u2r2::ProtocolError & error) {
        const auto responded = schedule_v2_protocol_error(
          wire.bytes,
          error,
          protocol,
          session_ok);
        if (!responded || error.terminal()) {
          throw;
        }
      }
    }
  } catch (const ClientClosedException &) {
  } catch (...) {
    writer.stop_and_join();
    if (overflow_guard->triggered.load(std::memory_order_acquire)) {
      return;
    }
    throw;
  }
  writer.stop_and_join();
  if (!overflow_guard->triggered.load(std::memory_order_acquire)) {
    writer.rethrow_failure();
  }
}
