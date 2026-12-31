TEST(
  Unity2FoxgloveRos2BridgeProtocol,
  ParseArgsAndVerifySessionAuthTokenEnforceConfiguredTokenAndAllowlist)
{
  const std::vector<std::string> args = {
    "unity2foxglove_ros2_bridge",
    "--host", "127.0.0.1",
    "--port", "8767",
    "--auth-token", "u2r2-secret-token",
    "--allowed-topic", "/unity/tf,/unity/scan",
    "--allowed-topic", "/unity/point_cloud"
  };
  const auto options = parse_args(args);
  EXPECT_EQ("u2r2-secret-token", options.auth_token);
  ASSERT_EQ(3U, options.allowed_topics.size());
  EXPECT_EQ("/unity/tf", options.allowed_topics[0]);
  EXPECT_EQ("/unity/scan", options.allowed_topics[1]);
  EXPECT_EQ("/unity/point_cloud", options.allowed_topics[2]);

  const auto limits = u2r2::ProtocolLimits::defaults();
  const auto unauth_wire = u2r2::encode_frame(
    {
      {"op", "health_ping"},
      {"protocolVersion", 1},
    },
    {},
    limits);
  EXPECT_NO_THROW(verify_session_auth_token(unauth_wire, "", limits));
  EXPECT_THROW(
    verify_session_auth_token(unauth_wire, "u2r2-secret-token", limits),
    std::runtime_error);

  const auto wrong_wire = u2r2::encode_frame(
    {
      {"op", "health_ping"},
      {"protocolVersion", 1},
      {"auth_token", "wrong-token"},
    },
    {},
    limits);
  EXPECT_THROW(
    verify_session_auth_token(wrong_wire, "u2r2-secret-token", limits),
    std::runtime_error);

  const auto valid_wire = u2r2::encode_frame(
    {
      {"op", "health_ping"},
      {"protocolVersion", 1},
      {"auth_token", "u2r2-secret-token"},
    },
    {},
    limits);
  EXPECT_NO_THROW(
    verify_session_auth_token(valid_wire, "u2r2-secret-token", limits));
}

TEST(
  Unity2FoxgloveRos2BridgeProtocol,
  BridgeNodeAllowedTopicsRejectsDisallowedTopicAndAcceptsAllowlistedTopic)
{
  GenericPublisherFactory publisher_factory =
    [](const std::string &, const std::string &, const rclcpp::QoS &) {
      return [](const rclcpp::SerializedMessage &) {};
    };
  BridgeNode bridge(
    PayloadFormat::CdrWithEncapsulation,
    std::move(publisher_factory));
  bridge.set_allowed_topics({"/unity/tf"});

  BridgeFrame disallowed;
  disallowed.topic = "/cmd_vel";
  disallowed.schema_name = "std_msgs/msg/String";
  disallowed.encoding = "cdr";
  EXPECT_THROW((void)bridge.prepare(disallowed), std::runtime_error);

  BridgeFrame allowed = disallowed;
  allowed.topic = "/unity/tf";
  EXPECT_EQ(
    PublisherContractDisposition::CreatePublisher,
    bridge.prepare(allowed));
}

TEST(
  Unity2FoxgloveRos2BridgeProtocol,
  AllowedTopicsNormalizeAndDeduplicate)
{
  std::vector<std::string> topics;
  append_allowed_topics("/unity/tf, /unity/scan", topics);
  append_allowed_topics("/unity/scan", topics);
  ASSERT_EQ(2U, topics.size());
  EXPECT_EQ("/unity/tf", topics[0]);
  EXPECT_EQ("/unity/scan", topics[1]);
}

TEST(
  Unity2FoxgloveRos2BridgeProtocol,
  AllowedTopicsRejectInvalidConfiguration)
{
  std::vector<std::string> topics;
  EXPECT_THROW(append_allowed_topics("", topics), std::runtime_error);
  EXPECT_THROW(append_allowed_topics("/unity/tf,", topics), std::runtime_error);
}
