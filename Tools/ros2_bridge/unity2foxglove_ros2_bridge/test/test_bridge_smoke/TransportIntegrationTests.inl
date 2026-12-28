TEST(Unity2FoxgloveRos2BridgeProtocol, PublisherReuseSignatureCapturesSchemaAndEveryQosField)
{
  const auto baseline = parse_publish_frame(MakePublishRawFrame());
  const auto baseline_signature = qos_signature(baseline);

  auto changed = baseline;
  changed.schema_name = "foxglove_msgs/msg/CompressedImage";
  EXPECT_NE(baseline_signature, qos_signature(changed));

  changed = baseline;
  changed.profile = "sensor_data";
  EXPECT_NE(baseline_signature, qos_signature(changed));

  changed = baseline;
  changed.reliability = "best_effort";
  EXPECT_NE(baseline_signature, qos_signature(changed));

  changed = baseline;
  changed.durability = "transient_local";
  EXPECT_NE(baseline_signature, qos_signature(changed));

  const auto keep_all = parse_publish_frame(
    MakePublishRawFrame(
      "/unity/tf",
      "foxglove_msgs/msg/FrameTransform",
      WireQosContract{"default", "reliable", "volatile", "keep_all", 0}));
  const auto system_default_history = parse_publish_frame(
    MakePublishRawFrame(
      "/unity/tf",
      "foxglove_msgs/msg/FrameTransform",
      WireQosContract{"default", "reliable", "volatile", "system_default", 0}));
  EXPECT_EQ(keep_all.topic, system_default_history.topic);
  EXPECT_EQ(keep_all.schema_name, system_default_history.schema_name);
  EXPECT_NE(qos_signature(keep_all), qos_signature(system_default_history));

  changed = baseline;
  changed.depth = 37;
  EXPECT_NE(baseline_signature, qos_signature(changed));
}

TEST(Unity2FoxgloveRos2BridgeProtocol, PublisherContractRegistryReusesIdenticalContract)
{
  PublisherContractRegistry registry;
  const auto first = parse_publish_frame(MakePublishRawFrame());
  auto repeated_raw = MakePublishRawFrame();
  repeated_raw.header["logTimeNs"] = 5678;
  repeated_raw.header["sequence"] = 8;
  repeated_raw.payload = {0x00, 0x01, 0x00, 0x00, 0x30, 0x40};
  const auto repeated = parse_publish_frame(repeated_raw);

  EXPECT_EQ(
    PublisherContractDisposition::CreatePublisher,
    registry.register_or_validate(first));
  EXPECT_EQ(
    PublisherContractDisposition::ReusePublisher,
    registry.register_or_validate(repeated));
}

TEST(Unity2FoxgloveRos2BridgeProtocol, PublisherContractRegistryKeepsTopicsIndependent)
{
  PublisherContractRegistry registry;
  const auto topic_a = parse_publish_frame(MakePublishRawFrame("/unity/topic_a"));
  const auto topic_b = parse_publish_frame(
    MakePublishRawFrame(
      "/unity/topic_b",
      "foxglove_msgs/msg/FrameTransform",
      WireQosContract{"sensor_data", "best_effort", "volatile", "keep_last", 5}));

  EXPECT_EQ(
    PublisherContractDisposition::CreatePublisher,
    registry.register_or_validate(topic_a));
  EXPECT_EQ(
    PublisherContractDisposition::CreatePublisher,
    registry.register_or_validate(topic_b));
  EXPECT_EQ(
    PublisherContractDisposition::ReusePublisher,
    registry.register_or_validate(topic_a));
  EXPECT_EQ(
    PublisherContractDisposition::ReusePublisher,
    registry.register_or_validate(topic_b));
}

TEST(
  Unity2FoxgloveRos2BridgeProtocol,
  PublisherContractRegistryRejectsSchemaAndEveryQosConflictWithoutMutation)
{
  const auto baseline = parse_publish_frame(MakePublishRawFrame());

  auto changed_schema = baseline;
  changed_schema.schema_name = "foxglove_msgs/msg/CompressedImage";
  ExpectPublisherContractConflictRejectedWithoutMutation(baseline, changed_schema);

  const auto changed_profile = parse_publish_frame(
    MakePublishRawFrame(
      "/unity/tf",
      "foxglove_msgs/msg/FrameTransform",
      WireQosContract{"sensor_data", "reliable", "volatile", "keep_last", 10}));
  ExpectPublisherContractConflictRejectedWithoutMutation(baseline, changed_profile);

  const auto changed_reliability = parse_publish_frame(
    MakePublishRawFrame(
      "/unity/tf",
      "foxglove_msgs/msg/FrameTransform",
      WireQosContract{"default", "best_effort", "volatile", "keep_last", 10}));
  ExpectPublisherContractConflictRejectedWithoutMutation(baseline, changed_reliability);

  const auto changed_durability = parse_publish_frame(
    MakePublishRawFrame(
      "/unity/tf",
      "foxglove_msgs/msg/FrameTransform",
      WireQosContract{"default", "reliable", "transient_local", "keep_last", 10}));
  ExpectPublisherContractConflictRejectedWithoutMutation(baseline, changed_durability);

  const auto keep_all = parse_publish_frame(
    MakePublishRawFrame(
      "/unity/tf",
      "foxglove_msgs/msg/FrameTransform",
      WireQosContract{"default", "reliable", "volatile", "keep_all", 0}));
  const auto system_default_history = parse_publish_frame(
    MakePublishRawFrame(
      "/unity/tf",
      "foxglove_msgs/msg/FrameTransform",
      WireQosContract{"default", "reliable", "volatile", "system_default", 0}));
  ExpectPublisherContractConflictRejectedWithoutMutation(keep_all, system_default_history);

  const auto changed_depth = parse_publish_frame(
    MakePublishRawFrame(
      "/unity/tf",
      "foxglove_msgs/msg/FrameTransform",
      WireQosContract{"default", "reliable", "volatile", "keep_last", 37}));
  ExpectPublisherContractConflictRejectedWithoutMutation(baseline, changed_depth);
}

TEST(
  Unity2FoxgloveRos2BridgeProtocol,
  IndependentBridgeNodeSessionsAcceptReplacementQosForTheSameTopic)
{
  const auto first = parse_publish_frame(MakePublishRawFrame());
  const auto replacement = parse_publish_frame(
    MakePublishRawFrame(
      "/unity/tf",
      "foxglove_msgs/msg/FrameTransform",
      WireQosContract{"sensor_data", "best_effort", "volatile", "keep_last", 5}));
  size_t first_create_count = 0;
  size_t first_publish_count = 0;
  size_t replacement_create_count = 0;
  size_t replacement_publish_count = 0;

  {
    GenericPublisherFactory factory =
      [&](const std::string &, const std::string &, const rclcpp::QoS &) {
        ++first_create_count;
        return [&](const rclcpp::SerializedMessage &) {
            ++first_publish_count;
          };
      };
    BridgeNode first_client(PayloadFormat::CdrWithEncapsulation, std::move(factory));
    EXPECT_NO_THROW(first_client.publish(first));
    EXPECT_THROW(
      first_client.publish(replacement),
      std::runtime_error);
  }

  {
    GenericPublisherFactory factory =
      [&](const std::string &, const std::string &, const rclcpp::QoS &) {
        ++replacement_create_count;
        return [&](const rclcpp::SerializedMessage &) {
            ++replacement_publish_count;
          };
      };
    BridgeNode replacement_client(PayloadFormat::CdrWithEncapsulation, std::move(factory));
    EXPECT_NO_THROW(replacement_client.publish(replacement));
  }

  EXPECT_EQ(1U, first_create_count);
  EXPECT_EQ(1U, first_publish_count);
  EXPECT_EQ(1U, replacement_create_count);
  EXPECT_EQ(1U, replacement_publish_count);
}

TEST(Unity2FoxgloveRos2BridgeProtocol, MakesCanonicalDefaultQos)
{
  const auto qos = MakeRmwQosProfile(WireQosContract{});

  EXPECT_EQ(RMW_QOS_POLICY_RELIABILITY_RELIABLE, qos.reliability);
  EXPECT_EQ(RMW_QOS_POLICY_DURABILITY_VOLATILE, qos.durability);
  EXPECT_EQ(RMW_QOS_POLICY_HISTORY_KEEP_LAST, qos.history);
  EXPECT_EQ(10U, qos.depth);
}

TEST(Unity2FoxgloveRos2BridgeProtocol, MakesSensorDataQos)
{
  const auto qos = MakeRmwQosProfile(
    WireQosContract{"sensor_data", "best_effort", "volatile", "keep_last", 5});

  EXPECT_EQ(RMW_QOS_POLICY_RELIABILITY_BEST_EFFORT, qos.reliability);
  EXPECT_EQ(RMW_QOS_POLICY_DURABILITY_VOLATILE, qos.durability);
  EXPECT_EQ(RMW_QOS_POLICY_HISTORY_KEEP_LAST, qos.history);
  EXPECT_EQ(5U, qos.depth);
}

TEST(Unity2FoxgloveRos2BridgeProtocol, MakesSystemDefaultQosWithoutDowngrade)
{
  const auto qos = MakeRmwQosProfile(
    WireQosContract{
      "system_default", "system_default", "system_default", "system_default", 0});

  EXPECT_EQ(RMW_QOS_POLICY_RELIABILITY_SYSTEM_DEFAULT, qos.reliability);
  EXPECT_EQ(RMW_QOS_POLICY_DURABILITY_SYSTEM_DEFAULT, qos.durability);
  EXPECT_EQ(RMW_QOS_POLICY_HISTORY_SYSTEM_DEFAULT, qos.history);
  EXPECT_EQ(0U, qos.depth);
}

TEST(Unity2FoxgloveRos2BridgeProtocol, MakesDefaultProfileWithSystemDefaultOverrides)
{
  const auto qos = MakeRmwQosProfile(
    WireQosContract{
      "default", "system_default", "system_default", "system_default", 0});

  EXPECT_EQ(RMW_QOS_POLICY_RELIABILITY_SYSTEM_DEFAULT, qos.reliability);
  EXPECT_EQ(RMW_QOS_POLICY_DURABILITY_SYSTEM_DEFAULT, qos.durability);
  EXPECT_EQ(RMW_QOS_POLICY_HISTORY_SYSTEM_DEFAULT, qos.history);
  EXPECT_EQ(0U, qos.depth);
}

TEST(Unity2FoxgloveRos2BridgeProtocol, MakesSystemDefaultProfileWithExplicitOverrides)
{
  const auto qos = MakeRmwQosProfile(
    WireQosContract{
      "system_default", "reliable", "transient_local", "keep_last", 37});

  EXPECT_EQ(RMW_QOS_POLICY_RELIABILITY_RELIABLE, qos.reliability);
  EXPECT_EQ(RMW_QOS_POLICY_DURABILITY_TRANSIENT_LOCAL, qos.durability);
  EXPECT_EQ(RMW_QOS_POLICY_HISTORY_KEEP_LAST, qos.history);
  EXPECT_EQ(37U, qos.depth);
}

TEST(Unity2FoxgloveRos2BridgeProtocol, MakesKeepAllQosWithoutSynthesizingDepth)
{
  const auto qos = MakeRmwQosProfile(
    WireQosContract{"default", "reliable", "transient_local", "keep_all", 0});

  EXPECT_EQ(RMW_QOS_POLICY_RELIABILITY_RELIABLE, qos.reliability);
  EXPECT_EQ(RMW_QOS_POLICY_DURABILITY_TRANSIENT_LOCAL, qos.durability);
  EXPECT_EQ(RMW_QOS_POLICY_HISTORY_KEEP_ALL, qos.history);
  EXPECT_EQ(0U, qos.depth);
}

TEST(Unity2FoxgloveRos2BridgeProtocol, MakesKeepLastQosWithNonDefaultDepth)
{
  const auto qos = MakeRmwQosProfile(
    WireQosContract{"default", "best_effort", "volatile", "keep_last", 37});

  EXPECT_EQ(RMW_QOS_POLICY_RELIABILITY_BEST_EFFORT, qos.reliability);
  EXPECT_EQ(RMW_QOS_POLICY_DURABILITY_VOLATILE, qos.durability);
  EXPECT_EQ(RMW_QOS_POLICY_HISTORY_KEEP_LAST, qos.history);
  EXPECT_EQ(37U, qos.depth);
}

TEST(
  Unity2FoxgloveRos2BridgeProtocol,
  GenericSubscriptionReceivesExactExternalSerializedCdr)
{
  auto context = std::make_shared<rclcpp::Context>();
  context->init(0, nullptr);
  bridge_runtime::ProcessRosOwner ros_owner(
    "phase186_d_sidecar_subscription_probe",
    context);
  BridgeNode bridge(
    ros_owner.require_node(),
    PayloadFormat::CdrWithEncapsulation);
  const u2r2::ContractIdentity identity(
    u2r2::ContractKey(41U, 7U),
    u2r2::ContractDirection::subscribe,
    "/phase186/d/external",
    "std_msgs/msg/String",
    u2r2::Qos{
      "default", "reliable", "volatile", "keep_last", 10U});

  std::mutex received_mutex;
  std::condition_variable received_changed;
  std::vector<uint8_t> received;
  uint64_t receive_time_ns = 0;
  auto subscription = bridge.subscribe(
    identity,
    [&](const uint8_t * data,
      size_t size,
      uint64_t time_ns,
      bridge_runtime::BridgeSampleOrigin origin) {
      EXPECT_EQ(bridge_runtime::BridgeSampleOrigin::external, origin);
      {
        std::lock_guard<std::mutex> lock(received_mutex);
        received.assign(data, data + size);
        receive_time_ns = time_ns;
      }
      received_changed.notify_all();
      return bridge_runtime::BridgeSerializedAdmission::accepted;
    });

  rclcpp::NodeOptions options;
  options.context(context);
  auto external = std::make_shared<rclcpp::Node>(
    "phase186_d_external_publisher_probe",
    options);
  auto publisher = external->create_generic_publisher(
    identity.topic,
    identity.schema_name,
    rclcpp::QoS(10));
  const auto discovery_deadline =
    std::chrono::steady_clock::now() + std::chrono::seconds(5);
  while (
    publisher->get_subscription_count() == 0 &&
    std::chrono::steady_clock::now() < discovery_deadline)
  {
    std::this_thread::sleep_for(std::chrono::milliseconds(10));
  }
  ASSERT_GT(publisher->get_subscription_count(), 0U);

  const std::vector<uint8_t> payload{
    0x00U, 0x01U, 0x00U, 0x00U, 0x02U, 0x00U, 0x00U, 0x00U,
    0x41U, 0x00U};
  rclcpp::SerializedMessage serialized(payload.size());
  auto & raw = serialized.get_rcl_serialized_message();
  ASSERT_GE(raw.buffer_capacity, payload.size());
  std::memcpy(raw.buffer, payload.data(), payload.size());
  raw.buffer_length = payload.size();
  publisher->publish(serialized);

  {
    std::unique_lock<std::mutex> lock(received_mutex);
    ASSERT_TRUE(received_changed.wait_for(
        lock,
        std::chrono::seconds(5),
        [&]() {return !received.empty();}));
  }
  EXPECT_EQ(payload, received);
  EXPECT_GT(receive_time_ns, 0U);

  subscription.reset();
  publisher.reset();
  external.reset();
  EXPECT_TRUE(ros_owner.stop());
  context->shutdown("Phase186-D external subscription probe complete");
}

TEST(
  Unity2FoxgloveRos2BridgeProtocol,
  OwnedV2SubscriptionStreamsExternalCdrThroughTheSingleSocketWriter)
{
  auto context = std::make_shared<rclcpp::Context>();
  context->init(0, nullptr);
  bridge_runtime::ProcessRosOwner ros_owner(
    "phase186_d_owned_subscription_probe",
    context);
  const auto sockets = MakeConnectedSocketPair();
  ASSERT_NE(kInvalidSocket, sockets[0]);
  ASSERT_NE(kInvalidSocket, sockets[1]);
  ScopedFd client_socket(sockets[0]);
  ScopedFd server_socket(sockets[1]);
  configure_client_timeouts(client_socket.get());
  configure_client_timeouts(server_socket.get());

  bridge_runtime::ProcessConnectionAuthority authority(
    u2r2::ProtocolLimits::defaults());
  std::exception_ptr server_error;
  BridgeGenerationFactory generation_factory =
    [&]() {
      return std::make_unique<BridgeNode>(
        ros_owner.require_node(),
        PayloadFormat::CdrWithEncapsulation);
    };
  std::thread server(
    [&]() {
      try {
        process_owned_client(
          server_socket.get(),
          authority,
          generation_factory,
          rclcpp::get_logger("phase186_d_owned_subscription_test"),
          [context]() {return rclcpp::ok(context);});
      } catch (...) {
        server_error = std::current_exception();
      }
    });

  write_all(
    client_socket.get(),
    u2r2::encode_frame(
      {
        {"op", "hello"},
        {"protocolVersion", 2},
        {"requestId", 1},
        {"clientName", "phase186-d-subscription"},
        {"capabilities", nlohmann::json::array({"subscribe"})},
      },
      {}));
  const auto hello_ack = u2r2::parse_v2(
    u2r2::decode_frame(ReadSocketWireFrame(client_socket.get())));
  ASSERT_EQ(u2r2::Operation::HelloAck, hello_ack.operation);

  const std::string topic = "/phase186/d/owned_external";
  const std::string schema = "std_msgs/msg/String";
  const auto registration = u2r2::encode_frame(
    {
      {"op", "register_subscription"},
      {"protocolVersion", 2},
      {"requestId", 2},
      {"sessionId", hello_ack.session_id},
      {"connectionGeneration", hello_ack.connection_generation},
      {"contractId", 41},
      {"topic", topic},
      {"schemaName", schema},
      {"encoding", "cdr"},
      {"qos", {
          {"profile", "default"},
          {"reliability", "reliable"},
          {"durability", "volatile"},
          {"history", "keep_last"},
          {"depth", 10},
        }},
    },
    {});
  write_all(client_socket.get(), registration);
  const auto ready = u2r2::parse_v2(
    u2r2::decode_frame(ReadSocketWireFrame(client_socket.get())));
  ASSERT_EQ(u2r2::Operation::SubscriptionReady, ready.operation);
  ASSERT_EQ("ok", ready.status);
  ASSERT_EQ(41U, ready.contract_id);

  rclcpp::NodeOptions options;
  options.context(context);
  auto external = std::make_shared<rclcpp::Node>(
    "phase186_d_owned_external_publisher",
    options);
  auto publisher = external->create_generic_publisher(
    topic,
    schema,
    rclcpp::QoS(10));
  const auto discovery_deadline =
    std::chrono::steady_clock::now() + std::chrono::seconds(5);
  while (
    publisher->get_subscription_count() == 0 &&
    std::chrono::steady_clock::now() < discovery_deadline)
  {
    std::this_thread::sleep_for(std::chrono::milliseconds(10));
  }
  ASSERT_GT(publisher->get_subscription_count(), 0U);

  const std::vector<uint8_t> payload{
    0x00U, 0x01U, 0x00U, 0x00U, 0x02U, 0x00U, 0x00U, 0x00U,
    0x41U, 0x00U};
  rclcpp::SerializedMessage serialized(payload.size());
  auto & raw = serialized.get_rcl_serialized_message();
  ASSERT_GE(raw.buffer_capacity, payload.size());
  std::memcpy(raw.buffer, payload.data(), payload.size());
  raw.buffer_length = payload.size();
  publisher->publish(serialized);

  const auto message_wire = ReadSocketWireFrame(client_socket.get());
  const auto message_frame = u2r2::decode_frame(message_wire);
  const auto message = u2r2::parse_v2(message_frame);
  EXPECT_EQ(u2r2::Operation::Message, message.operation);
  EXPECT_EQ(41U, message.contract_id);
  EXPECT_EQ(1U, message.sequence);
  EXPECT_EQ(topic, message.topic);
  EXPECT_EQ(schema, message.schema_name);
  EXPECT_EQ(payload, message_frame.payload);

  write_all(
    client_socket.get(),
    u2r2::encode_frame(
      {
        {"op", "unregister_subscription"},
        {"protocolVersion", 2},
        {"requestId", 3},
        {"sessionId", hello_ack.session_id},
        {"connectionGeneration", hello_ack.connection_generation},
        {"contractId", 41},
      },
      {}));
  const auto removed = u2r2::parse_v2(
    u2r2::decode_frame(ReadSocketWireFrame(client_socket.get())));
  EXPECT_EQ(u2r2::Operation::SubscriptionRemoved, removed.operation);
  EXPECT_EQ("ok", removed.status);
  EXPECT_EQ(41U, removed.contract_id);

  const auto removal_deadline =
    std::chrono::steady_clock::now() + std::chrono::seconds(5);
  while (
    publisher->get_subscription_count() != 0 &&
    std::chrono::steady_clock::now() < removal_deadline)
  {
    std::this_thread::sleep_for(std::chrono::milliseconds(10));
  }
  EXPECT_EQ(0U, publisher->get_subscription_count());

  EXPECT_EQ(0, ShutdownSocketWrite(client_socket.get()));
  server.join();
  ASSERT_EQ(nullptr, server_error);
  EXPECT_EQ(0U, authority.classified_count());

  publisher.reset();
  external.reset();
  EXPECT_TRUE(ros_owner.stop());
  context->shutdown("Phase186-D owned subscription probe complete");
}

// The sessions of one sidecar, connected to a real ROS node.
struct RosSessions
{
  using Admission = bridge_runtime::BridgeSerializedAdmission;

  std::unique_ptr<PublishSession> connect()
  {
    return std::make_unique<PublishSession>(
      PayloadFormat::CdrWithEncapsulation, authority, factory);
  }

  void open_clock()
  {
    clock = connect();
    clock->prepare("/clock", kClockCapabilities);
  }

  void open_data()
  {
    data = connect();
    const auto hello_ack =
      data->hello(nlohmann::json::array({"publish", "subscribe"}));
    ASSERT_EQ(u2r2::Operation::HelloAck, hello_ack.operation);
    const auto ready = data->request(
      {
        {"op", "register_subscription"},
        {"protocolVersion", 2},
        {"requestId", 2},
        {"sessionId", hello_ack.session_id},
        {"connectionGeneration", hello_ack.connection_generation},
        {"contractId", 1},
        {"topic", "/clock"},
        {"schemaName", "std_msgs/msg/String"},
        {"encoding", "cdr"},
        {"qos", {
            {"profile", "default"},
            {"reliability", "reliable"},
            {"durability", "volatile"},
            {"history", "keep_last"},
            {"depth", 10},
          }},
      });
    ASSERT_EQ(u2r2::Operation::SubscriptionReady, ready.operation);
    ASSERT_EQ("ok", ready.status);
  }

  // Ends more /clock publishers than the sidecar can remember.
  void reconnect_clock_until_publishers_are_forgotten()
  {
    const auto maximum = u2r2::ProtocolLimits::defaults().max_contracts();
    for (uint64_t index = 0U; index < maximum + 2U; ++index) {
      SCOPED_TRACE(index);
      ASSERT_NO_FATAL_FAILURE(open_clock());
      ASSERT_NO_FATAL_FAILURE(
        clock->publish_next({0, 1, 0, 0, 2, 0, 0, 0, 'A', 0}));
      ASSERT_EQ("", clock->finish());
    }
  }

  void publish_clock_until_suppressed()
  {
    const auto before = suppressed.load();
    const auto deadline =
      std::chrono::steady_clock::now() + std::chrono::seconds(5);
    while (suppressed.load() == before) {
      ASSERT_LT(std::chrono::steady_clock::now(), deadline)
        << "the data session did not recognize /clock as local";
      ASSERT_NO_FATAL_FAILURE(clock->publish_next({0, 1, 0, 0, 2, 0, 0, 0, 'A', 0}));
      std::this_thread::sleep_for(std::chrono::milliseconds(5));
    }
  }

  std::shared_ptr<rclcpp::Context> context = []() {
      auto result = std::make_shared<rclcpp::Context>();
      result->init(0, nullptr);
      return result;
    }();
  bridge_runtime::ProcessRosOwner ros_owner{"cross_session_origin_test", context};
  std::atomic<uint64_t> suppressed{0U};
  std::shared_ptr<PublishSession::Authority> authority =
    std::make_shared<PublishSession::Authority>(u2r2::ProtocolLimits::defaults());
  BridgeGenerationFactory factory = make_generation_factory(
    ros_owner,
    u2r2::ProtocolLimits::defaults(),
    PayloadFormat::CdrWithEncapsulation,
    {},
    [this](const std::string &, Admission admission, uint64_t) {
      if (admission == Admission::suppressed_local) {
        ++suppressed;
      }
    });
  std::unique_ptr<PublishSession> data;
  std::unique_ptr<PublishSession> clock;
};

TEST(
  Unity2FoxgloveRos2BridgeProtocol,
  DataSessionGetsClockOnlyFromPublishersOutsideTheSidecar)
{
  RosSessions sessions;
  ASSERT_NO_FATAL_FAILURE(sessions.open_data());
  ASSERT_NO_FATAL_FAILURE(sessions.open_clock());
  ASSERT_NO_FATAL_FAILURE(sessions.publish_clock_until_suppressed());

  EXPECT_EQ("", sessions.data->finish());
  ASSERT_NO_FATAL_FAILURE(sessions.open_data());
  ASSERT_NO_FATAL_FAILURE(sessions.publish_clock_until_suppressed());

  EXPECT_EQ("", sessions.clock->finish());
  ASSERT_NO_FATAL_FAILURE(sessions.open_clock());
  ASSERT_NO_FATAL_FAILURE(sessions.publish_clock_until_suppressed());

  rclcpp::NodeOptions options;
  options.context(sessions.context);
  const auto external = std::make_shared<rclcpp::Node>("external_clock", options);
  const auto publisher = external->create_generic_publisher(
    "/clock", "std_msgs/msg/String", rclcpp::QoS(10));
  const auto deadline =
    std::chrono::steady_clock::now() + std::chrono::seconds(5);
  while (publisher->get_subscription_count() == 0U) {
    ASSERT_LT(std::chrono::steady_clock::now(), deadline);
    std::this_thread::sleep_for(std::chrono::milliseconds(5));
  }
  const std::vector<uint8_t> payload{0, 1, 0, 0, 2, 0, 0, 0, 'B', 0};
  rclcpp::SerializedMessage serialized(payload.size());
  auto & raw = serialized.get_rcl_serialized_message();
  std::memcpy(raw.buffer, payload.data(), payload.size());
  raw.buffer_length = payload.size();
  publisher->publish(serialized);

  EXPECT_EQ(
    payload,
    u2r2::decode_frame(ReadSocketWireFrame(sessions.data->client.get())).payload);
  EXPECT_EQ("", sessions.data->finish());
  EXPECT_EQ("", sessions.clock->finish());
}

TEST(
  Unity2FoxgloveRos2BridgeProtocol,
  ClockSessionCanReconnectMoreOftenThanTheSidecarHasPublishers)
{
  RosSessions sessions;
  ASSERT_NO_FATAL_FAILURE(sessions.open_data());
  ASSERT_NO_FATAL_FAILURE(
    sessions.reconnect_clock_until_publishers_are_forgotten());

  // Overflow while subscriptions are active closes the data session so it
  // rebuilds cleanly instead of dropping external samples indefinitely.
  uint8_t eof_byte = 0;
  std::ptrdiff_t eof_read = -1;
  const auto close_deadline =
    std::chrono::steady_clock::now() + std::chrono::seconds(5);
  while (std::chrono::steady_clock::now() < close_deadline) {
    eof_read = receive_socket(sessions.data->client.get(), &eof_byte, 1);
    if (eof_read >= 0) {
      break;
    }
    const auto error = last_socket_error();
    if (!socket_error_is_interrupted(error) &&
      !socket_error_is_retryable_timeout(error))
    {
      break;
    }
  }
  EXPECT_EQ(0, eof_read);
  EXPECT_EQ("", sessions.data->finish());

  ASSERT_NO_FATAL_FAILURE(sessions.open_data());
  ASSERT_NO_FATAL_FAILURE(sessions.open_clock());
  ASSERT_NO_FATAL_FAILURE(sessions.publish_clock_until_suppressed());

  rclcpp::NodeOptions options;
  options.context(sessions.context);
  const auto external =
    std::make_shared<rclcpp::Node>("external_clock_after_overflow", options);
  const auto publisher = external->create_generic_publisher(
    "/clock", "std_msgs/msg/String", rclcpp::QoS(10));
  const auto deadline =
    std::chrono::steady_clock::now() + std::chrono::seconds(5);
  while (publisher->get_subscription_count() == 0U) {
    ASSERT_LT(std::chrono::steady_clock::now(), deadline);
    std::this_thread::sleep_for(std::chrono::milliseconds(5));
  }
  const std::vector<uint8_t> payload{0, 1, 0, 0, 2, 0, 0, 0, 'C', 0};
  rclcpp::SerializedMessage serialized(payload.size());
  auto & raw = serialized.get_rcl_serialized_message();
  std::memcpy(raw.buffer, payload.data(), payload.size());
  raw.buffer_length = payload.size();
  publisher->publish(serialized);

  EXPECT_EQ(
    payload,
    u2r2::decode_frame(ReadSocketWireFrame(sessions.data->client.get())).payload);
  EXPECT_EQ("", sessions.data->finish());
  EXPECT_EQ("", sessions.clock->finish());
}

TEST(
  Unity2FoxgloveRos2BridgeProtocol,
  ClockReconnectsDoNotEndADataSessionWithoutSubscriptions)
{
  RosSessions sessions;
  sessions.data = sessions.connect();
  ASSERT_NO_FATAL_FAILURE(
    sessions.data->prepare(
      "/cloud", nlohmann::json::array({"publish", "subscribe"})));

  ASSERT_NO_FATAL_FAILURE(
    sessions.reconnect_clock_until_publishers_are_forgotten());

  EXPECT_NO_FATAL_FAILURE(
    sessions.data->publish_next({0, 1, 0, 0, 2, 0, 0, 0, 'D', 0}));
  EXPECT_EQ("", sessions.data->finish());
}

TEST(
  Unity2FoxgloveRos2BridgeProtocol,
  AnOverflowClosesOnlyTheSocketOfASessionThatStillRuns)
{
  const auto sockets = MakeConnectedSocketPair();
  ASSERT_NE(kInvalidSocket, sockets[0]);
  ScopedFd peer(sockets[0]);
  ScopedFd session(sockets[1]);
  uint8_t byte = 1U;

  DataSessionOverflowGuard ended(session.get());
  ended.disarm();
  ended.trigger();
  ASSERT_EQ(1, send_socket(session.get(), &byte, 1));
  ASSERT_EQ(1, receive_socket(peer.get(), &byte, 1));

  DataSessionOverflowGuard running(session.get());
  running.trigger();
  EXPECT_EQ(0, receive_socket(peer.get(), &byte, 1));
}

#ifdef TCP_QUICKACK
// The other tests use Unix sockets, which have no acknowledgements.
struct TcpPair
{
  std::array<SocketHandle, 2> sockets = MakeConnectedTcpPair();
  ScopedFd sender{sockets[0]};
  ScopedFd reader{sockets[1]};

  void acknowledge_immediately(int enabled)
  {
    EXPECT_EQ(
      0,
      set_socket_option(
        reader.get(),
        IPPROTO_TCP,
        TCP_QUICKACK,
        &enabled,
        sizeof(enabled)));
  }
};

TEST(
  Unity2FoxgloveRos2BridgeProtocol,
  ReaderDoesNotKeepASenderWithNagleWaiting)
{
  TcpPair tcp;
  ASSERT_TRUE(tcp.reader.valid());
  uint8_t byte = 0;
  const auto started = std::chrono::steady_clock::now();
  for (int round = 0; round < 10; ++round) {
    // Linux goes into this state by itself when a connection also sends answers.
    tcp.acknowledge_immediately(0);
    // The second byte leaves the sender only after the first one is acknowledged.
    ASSERT_EQ(1, send_socket(tcp.sender.get(), &byte, 1));
    ASSERT_EQ(1, send_socket(tcp.sender.get(), &byte, 1));
    ASSERT_EQ(1, receive_socket(tcp.reader.get(), &byte, 1));
    ASSERT_EQ(1, receive_socket(tcp.reader.get(), &byte, 1));
  }
  // A delayed acknowledgement takes 40 ms, so ten of them take 400 ms.
  EXPECT_LT(elapsed_milliseconds(started), 200U);
}

TEST(
  Unity2FoxgloveRos2BridgeProtocol,
  OnlyTheLast64KiBOfAMessageAreAcknowledgedImmediately)
{
  TcpPair tcp;
  ASSERT_TRUE(tcp.reader.valid());
  std::vector<uint8_t> buffer(4U * 1024U * 1024U);
  for (const auto & [remaining, immediate] : std::vector<std::pair<size_t, bool>>{
      {1U, true}, {65535U, true}, {65536U, true}, {65537U, false}, {buffer.size(), false}})
  {
    ASSERT_EQ(1, send_socket(tcp.sender.get(), buffer.data(), 1));
    ASSERT_EQ(1, ::recv(tcp.reader.get(), buffer.data(), 1, MSG_PEEK));
    // The first call acknowledges the byte, so no timer of Linux changes the state.
    tcp.acknowledge_immediately(1);
    tcp.acknowledge_immediately(0);
    ASSERT_EQ(1, receive_socket(tcp.reader.get(), buffer.data(), remaining));
    int enabled = -1;
    auto length = static_cast<SocketLength>(sizeof(enabled));
    ASSERT_EQ(
      0,
      ::getsockopt(
        tcp.reader.get(), IPPROTO_TCP, TCP_QUICKACK, &enabled, &length));
    EXPECT_EQ(immediate, enabled != 0) << remaining;
  }
}

TEST(
  Unity2FoxgloveRos2BridgeProtocol,
  EndOfALargeMessageDoesNotWaitForADelayedAcknowledgement)
{
  TcpPair tcp;
  ASSERT_TRUE(tcp.reader.valid());
  configure_client_timeouts(tcp.sender.get());
  configure_client_timeouts(tcp.reader.get());
  constexpr int kRounds = 10;
  const std::vector<uint8_t> body(1024U * 1024U, 0x11);
  const std::vector<uint8_t> end(1000U, 0x22);
  std::exception_ptr sender_error;
  std::thread sender(
    [&]() {
      try {
        for (int round = 0; round < kRounds; ++round) {
          // Like the relay, this sends the end of a message in small parts.
          write_all(tcp.sender.get(), body);
          write_all(tcp.sender.get(), end);
          write_all(tcp.sender.get(), end);
          (void)ReadSocketBytes(tcp.sender.get(), 1U);
        }
      } catch (...) {
        sender_error = std::current_exception();
      }
    });
  SocketThreadJoiner sender_joiner(tcp.reader.get(), sender);

  std::vector<uint8_t> message(body.size() + 2U * end.size());
  const auto started = std::chrono::steady_clock::now();
  for (int round = 0; round < kRounds; ++round) {
    tcp.acknowledge_immediately(0);
    AccountedReadClock clock;
    ASSERT_TRUE(
      read_exact_accounted(
        tcp.reader.get(),
        message.data(),
        message.size(),
        []() {return true;},
        u2r2::ProtocolLimits::defaults(),
        u2r2::TimeoutKind::read,
        clock));
    ASSERT_EQ(1, send_socket(tcp.reader.get(), message.data(), 1));
  }
  EXPECT_LT(elapsed_milliseconds(started), 200U);
  sender.join();
  EXPECT_EQ(nullptr, sender_error);
  EXPECT_TRUE(std::equal(body.begin(), body.end(), message.begin()));
  EXPECT_EQ(0x22, message[body.size()]);
  EXPECT_EQ(0x22, message.back());
}
#endif
