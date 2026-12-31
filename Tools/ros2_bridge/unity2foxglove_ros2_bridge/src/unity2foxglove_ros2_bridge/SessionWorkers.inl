void verify_session_auth_token(
  const std::vector<uint8_t> & wire_bytes,
  const std::string & required_auth_token,
  const u2r2::ProtocolLimits & limits)
{
  if (required_auth_token.empty()) {
    return;
  }
  const auto decoded = u2r2::decode_frame(wire_bytes, limits);
  const auto & header = decoded.header;
  if (!header.is_object() ||
    !header.contains("auth_token") ||
    !header.at("auth_token").is_string() ||
    !constant_time_token_equals(
      required_auth_token,
      header.at("auth_token").get<std::string>()))
  {
    throw std::runtime_error("reject frame: unauthorized client session token");
  }
}

/// Creates the BridgeNode of each session. The sessions share the origin registry,
/// so none of them returns what another one published to Unity.
BridgeGenerationFactory make_generation_factory(
  bridge_runtime::ProcessRosOwner & ros_owner,
  const u2r2::ProtocolLimits & limits,
  PayloadFormat payload_format,
  std::vector<std::string> allowed_topics,
  BridgeAdmissionDiagnosticSink admission_diagnostic_sink = {})
{
  // One data session, and one clock session with a single publisher.
  auto origin_registry = std::make_shared<bridge_runtime::BridgeOriginRegistry>(
    limits.max_contracts() + 1U);
  return
    [&ros_owner,
    payload_format,
    maximum_publishers = limits.max_contracts(),
    allowed_topics = std::move(allowed_topics),
    admission_diagnostic_sink = std::move(admission_diagnostic_sink),
    origin_registry = std::move(origin_registry)]() {
      return std::make_unique<BridgeNode>(
        ros_owner.require_node(),
        payload_format,
        maximum_publishers,
        admission_diagnostic_sink,
        BridgePublisherLifecycleObserver {},
        allowed_topics,
        origin_registry);
    };
}

void process_owned_client(
  SocketHandle client_fd,
  bridge_runtime::ProcessConnectionAuthority & authority,
  const BridgeGenerationFactory & generation_factory,
  const rclcpp::Logger & logger,
  const RosContextOk & context_ok,
  const std::string & required_auth_token = {})
{
  if (!generation_factory) {
    throw std::invalid_argument("bridge generation factory is required");
  }
  if (!context_ok) {
    throw std::invalid_argument("ROS context predicate is required");
  }

  bridge_runtime::BridgeSessionProtocol protocol(authority.limits());
  std::optional<AccountedWireFrame> first_wire(
    read_accounted_wire_frame(
      client_fd,
      protocol,
      context_ok,
      u2r2::TimeoutKind::handshake));
  verify_session_auth_token(
    first_wire->bytes,
    required_auth_token,
    authority.limits());
  const auto first =
    protocol.accept_first_frame(first_wire->bytes);

  if (first.role == bridge_runtime::FirstFrameRole::probe) {
    auto probe_lease =
      authority.try_acquire_role(u2r2::ConnectionRole::probe);
    if (!probe_lease) {
      RCLCPP_WARN(
        logger,
        "[unity2foxglove_ros2_bridge] busy: legacy v1 probe capacity exhausted");
      return;
    }
    schedule_legacy_health_response(first, protocol);
    drain_session_writer(client_fd, protocol);
    probe_lease->release();
    return;
  }

  auto data_lease = authority.try_acquire_role(
    first.role == bridge_runtime::FirstFrameRole::clock_session
    ? u2r2::ConnectionRole::clock_session
    : u2r2::ConnectionRole::data_session);
  if (!data_lease) {
    if (first.dialect == u2r2::Dialect::V2) {
      protocol.enqueue_control(
        "v2-busy",
        bridge_runtime::make_v2_busy_response(
          first.v2_message->request_id,
          protocol.limits()));
      drain_session_writer(client_fd, protocol);
    } else if (first.legacy_message->operation == "prepare_publisher") {
      protocol.enqueue_control(
        "v1-busy:" + first.legacy_message->request_id,
        u2r2::encode_frame(
          publisher_ready_error(
            first.legacy_message->request_id,
            "publisher_unavailable",
            "data session already leased"),
          {},
          protocol.limits()));
      drain_session_writer(client_fd, protocol);
    } else {
      RCLCPP_WARN(
        logger,
        "[unity2foxglove_ros2_bridge] %s",
        bridge_runtime::kLegacyPublishBusyLog);
    }
    return;
  }

  bridge_runtime::GenerationOwnership generation(std::move(*data_lease));
  BridgeNode * bridge = nullptr;
  const auto require_bridge =
    [&]() -> BridgeNode & {
      if (!bridge) {
        bridge =
          &generation.adopt_entities(generation_factory());
      }
      return *bridge;
    };

  try {
    if (first.dialect == u2r2::Dialect::V2) {
      first_wire.reset();
      run_owned_v2_data_session(
        client_fd,
        authority,
        protocol,
        require_bridge,
        context_ok);
    } else {
      dispatch_owned_legacy_data_frame(
        first_wire->bytes,
        protocol,
        require_bridge,
        logger);
      drain_session_writer(client_fd, protocol);
      first_wire.reset();
      run_owned_legacy_data_session(
        client_fd,
        protocol,
        require_bridge,
        logger,
        context_ok);
    }
  } catch (...) {
    generation.release();
    throw;
  }
  generation.release();
}

void process_client(
  SocketHandle client_fd,
  BridgeNode & bridge,
  const rclcpp::Node::SharedPtr & node)
{
  if (!node) {
    throw std::invalid_argument("bridge session node is required");
  }

  const auto context = node->get_node_base_interface()->get_context();
  while (rclcpp::ok(context)) {
    try {
      const auto raw = read_raw_frame(client_fd, node);
      if (!raw.header.contains("op") || !raw.header["op"].is_string()) {
        throw std::runtime_error("reject frame: missing or invalid op");
      }
      const auto op = raw.header.at("op").get<std::string>();
      if (op == "health_ping") {
        handle_health_ping(client_fd, raw);
      } else if (op == "prepare_publisher") {
        const auto response = handle_prepare_publisher_frame(raw, bridge);
        write_u2r2_frame(client_fd, response, {});
      } else if (op == "publish") {
        const auto frame = parse_publish_frame(raw);
        try {
          bridge.publish(frame);
        } catch (const std::exception & ex) {
          RCLCPP_WARN(
            node->get_logger(),
            "[unity2foxglove_ros2_bridge] dropped publish frame for topic '%s': %s",
            frame.topic.c_str(),
            ex.what());
          continue;
        }
      } else {
        throw std::runtime_error("reject frame: unsupported op '" + op + "'");
      }
      rclcpp::spin_some(node);
    } catch (const ClientClosedException &) {
      break;
    } catch (const ClientReadTimeoutException & ex) {
      RCLCPP_WARN(node->get_logger(), "[unity2foxglove_ros2_bridge] %s", ex.what());
      break;
    } catch (const std::exception & ex) {
      RCLCPP_WARN(node->get_logger(), "[unity2foxglove_ros2_bridge] %s", ex.what());
      break;
    } catch (...) {
      RCLCPP_WARN(
        node->get_logger(),
        "[unity2foxglove_ros2_bridge] client session failed with an unknown exception");
      break;
    }
  }
}

void process_client(
  SocketHandle client_fd,
  const rclcpp::Node::SharedPtr & node,
  PayloadFormat payload_format)
{
  BridgeNode bridge(node, payload_format);
  process_client(client_fd, bridge, node);
}

class ConnectionWorkerSet final
{
public:
  explicit ConnectionWorkerSet(uint64_t maximum_workers)
  {
    workers_.reserve(static_cast<size_t>(maximum_workers));
  }

  ~ConnectionWorkerSet()
  {
    stop_and_join_all();
  }

  ConnectionWorkerSet(const ConnectionWorkerSet &) = delete;
  ConnectionWorkerSet & operator=(const ConnectionWorkerSet &) = delete;

  template<typename Work>
  void start(std::shared_ptr<ScopedFd> socket, Work work)
  {
    auto done = std::make_shared<std::atomic<bool>>(false);
    workers_.push_back(Worker{socket, done, std::thread {}});
    try {
      workers_.back().thread = std::thread(
        [socket = std::move(socket),
        done,
        work = std::move(work)]() mutable {
          try {
            work();
          } catch (...) {
          }
          done->store(true);
        });
    } catch (...) {
      workers_.pop_back();
      throw;
    }
  }

  void reap_completed()
  {
    auto worker = workers_.begin();
    while (worker != workers_.end()) {
      if (!worker->done->load()) {
        ++worker;
        continue;
      }
      if (worker->thread.joinable()) {
        worker->thread.join();
      }
      worker = workers_.erase(worker);
    }
  }

  void stop_and_join_all()
  {
    for (const auto & worker : workers_) {
      shutdown_socket_both(worker.socket->get());
    }
    for (auto & worker : workers_) {
      if (worker.thread.joinable()) {
        worker.thread.join();
      }
    }
    workers_.clear();
  }

private:
  struct Worker
  {
    std::shared_ptr<ScopedFd> socket;
    std::shared_ptr<std::atomic<bool>> done;
    std::thread thread;
  };

  std::vector<Worker> workers_;
};
