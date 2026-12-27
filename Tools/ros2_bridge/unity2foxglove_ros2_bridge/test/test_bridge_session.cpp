// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tools/ros2_bridge
// Purpose: RED-first first-frame, v2 identity, and replay integration tests.

#include <cstdint>
#include <string>
#include <vector>

#include <gtest/gtest.h>
#include <nlohmann/json.hpp>

#include "unity2foxglove_ros2_bridge/bridge_lifecycle.hpp"
#include "unity2foxglove_ros2_bridge/bridge_session.hpp"

namespace
{
namespace runtime = unity2foxglove::ros2_bridge::runtime;
namespace u2r2 = unity2foxglove::ros2_bridge::u2r2;

std::vector<uint8_t> Encode(const nlohmann::json & header)
{
  return u2r2::encode_frame(header, {});
}

std::vector<uint8_t> Hello(
  uint64_t request_id = 1,
  nlohmann::json capabilities = nlohmann::json::array({"publish"}))
{
  return Encode({
      {"op", "hello"},
      {"protocolVersion", 2},
      {"requestId", request_id},
      {"clientName", "phase186c-test"},
      {"capabilities", std::move(capabilities)},
    });
}

std::vector<uint8_t> LegacyHealth(const std::string & request_id = "health-1")
{
  return Encode({
      {"op", "health_ping"},
      {"protocolVersion", 1},
      {"requestId", request_id},
    });
}

std::vector<uint8_t> LegacyPrepare(const std::string & request_id = "prepare-1")
{
  return Encode({
      {"op", "prepare_publisher"},
      {"protocolVersion", 1},
      {"requestId", request_id},
      {"topic", "/phase186/v1/state"},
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
}

nlohmann::json SessionHeader(
  const runtime::BridgeSessionProtocol & session,
  const char * operation,
  uint64_t request_id)
{
  return {
    {"op", operation},
    {"protocolVersion", 2},
    {"requestId", request_id},
    {"sessionId", session.session_id()},
    {"connectionGeneration", session.connection_generation()},
  };
}

std::vector<uint8_t> V2Prepare(
  const runtime::BridgeSessionProtocol & session,
  uint64_t request_id,
  const std::string & topic = "/phase186/v2/state")
{
  auto header = SessionHeader(session, "prepare_publisher", request_id);
  header["topic"] = topic;
  header["schemaName"] = "std_msgs/msg/String";
  header["encoding"] = "cdr";
  header["qos"] = {
    {"profile", "default"},
    {"reliability", "reliable"},
    {"durability", "volatile"},
    {"history", "keep_last"},
    {"depth", 10},
  };
  return Encode(header);
}

std::vector<uint8_t> V2Publish(
  const runtime::BridgeSessionProtocol & session,
  uint64_t request_id,
  uint64_t message_id,
  const std::string & topic = "/phase186/v2/state",
  const std::vector<uint8_t> & payload = {0x00, 0x01, 0x00, 0x00, 0x01})
{
  auto header = SessionHeader(session, "publish", request_id);
  header["messageId"] = message_id;
  header["topic"] = topic;
  header["schemaName"] = "std_msgs/msg/String";
  header["encoding"] = "cdr";
  header["logTimeNs"] = 186;
  header["sequence"] = message_id;
  header["qos"] = {
    {"profile", "default"},
    {"reliability", "reliable"},
    {"durability", "volatile"},
    {"history", "keep_last"},
    {"depth", 10},
  };
  return u2r2::encode_frame(header, payload);
}

std::vector<uint8_t> V2Register(
  const runtime::BridgeSessionProtocol & session,
  uint64_t request_id,
  uint64_t contract_id = 41,
  const std::string & topic = "/phase186/v2/input")
{
  auto header = SessionHeader(session, "register_subscription", request_id);
  header["contractId"] = contract_id;
  header["topic"] = topic;
  header["schemaName"] = "std_msgs/msg/String";
  header["encoding"] = "cdr";
  header["qos"] = {
    {"profile", "default"},
    {"reliability", "reliable"},
    {"durability", "volatile"},
    {"history", "keep_last"},
    {"depth", 10},
  };
  return Encode(header);
}

std::vector<uint8_t> V2Unregister(
  const runtime::BridgeSessionProtocol & session,
  uint64_t request_id,
  uint64_t contract_id = 41)
{
  auto header = SessionHeader(session, "unregister_subscription", request_id);
  header["contractId"] = contract_id;
  return Encode(header);
}

runtime::BridgeSessionProtocol ActiveV2Session(
  runtime::ProcessConnectionAuthority & process,
  const u2r2::ProtocolLimits & limits = u2r2::ProtocolLimits::defaults(),
  nlohmann::json capabilities = nlohmann::json::array({"publish"}))
{
  runtime::BridgeSessionProtocol session(limits);
  const auto first =
    session.accept_first_frame(Hello(1, std::move(capabilities)));
  EXPECT_EQ(runtime::FirstFrameRole::data_session, first.role);
  session.bind_v2_identity(process.allocate_session_identity());
  auto hello_ack = session.try_begin_write();
  EXPECT_TRUE(hello_ack.has_value());
  if (hello_ack) {
    hello_ack->release();
  }
  return session;
}

TEST(BridgeFirstFrame, ClassifiesOneShotV1ProbeAndSharedDataRoles)
{
  runtime::BridgeSessionProtocol health(u2r2::ProtocolLimits::defaults());
  const auto probe = health.accept_first_frame(LegacyHealth());
  EXPECT_EQ(u2r2::Dialect::V1, probe.dialect);
  EXPECT_EQ(runtime::FirstFrameRole::probe, probe.role);
  EXPECT_TRUE(probe.one_shot);

  runtime::BridgeSessionProtocol legacy_data(u2r2::ProtocolLimits::defaults());
  const auto prepare = legacy_data.accept_first_frame(LegacyPrepare());
  EXPECT_EQ(u2r2::Dialect::V1, prepare.dialect);
  EXPECT_EQ(runtime::FirstFrameRole::data_session, prepare.role);
  EXPECT_FALSE(prepare.one_shot);

  runtime::BridgeSessionProtocol v2(u2r2::ProtocolLimits::defaults());
  const auto hello = v2.accept_first_frame(Hello());
  EXPECT_EQ(u2r2::Dialect::V2, hello.dialect);
  EXPECT_EQ(runtime::FirstFrameRole::data_session, hello.role);
  EXPECT_FALSE(hello.one_shot);
}

TEST(BridgeFirstFrame, V1AndV2ContendForTheSameDataLease)
{
  runtime::ProcessConnectionAuthority process(
    u2r2::ProtocolLimits::defaults());
  runtime::BridgeSessionProtocol legacy(u2r2::ProtocolLimits::defaults());
  runtime::BridgeSessionProtocol v2(u2r2::ProtocolLimits::defaults());
  ASSERT_EQ(
    runtime::FirstFrameRole::data_session,
    legacy.accept_first_frame(LegacyPrepare()).role);
  ASSERT_EQ(
    runtime::FirstFrameRole::data_session,
    v2.accept_first_frame(Hello()).role);

  auto legacy_lease =
    process.try_acquire_role(u2r2::ConnectionRole::data_session);
  ASSERT_TRUE(legacy_lease.has_value());
  EXPECT_FALSE(
    process.try_acquire_role(u2r2::ConnectionRole::data_session).has_value());
  legacy_lease->release();
  EXPECT_TRUE(
    process.try_acquire_role(u2r2::ConnectionRole::data_session).has_value());
}

TEST(BridgeV2Session, HelloAckFreezesSidecarIdentityAndPublishCapability)
{
  runtime::ProcessConnectionAuthority process(
    u2r2::ProtocolLimits::defaults());
  runtime::BridgeSessionProtocol session(u2r2::ProtocolLimits::defaults());
  const auto hello = session.accept_first_frame(Hello(11));
  ASSERT_EQ(runtime::FirstFrameRole::data_session, hello.role);
  session.bind_v2_identity(process.allocate_session_identity());

  auto write = session.try_begin_write();
  ASSERT_TRUE(write.has_value());
  const auto response = u2r2::parse_v2(
    u2r2::decode_frame(write->frame().bytes()));
  EXPECT_EQ(u2r2::Operation::HelloAck, response.operation);
  EXPECT_EQ(11U, response.request_id);
  EXPECT_EQ(session.session_id(), response.session_id);
  EXPECT_EQ(
    session.connection_generation(),
    response.connection_generation);
  ASSERT_EQ(1U, response.capabilities.size());
  EXPECT_EQ(u2r2::Capability::Publish, response.capabilities[0]);
  write->release();
}

TEST(BridgeV2Session, HelloAckNegotiatesSubscribeOnlyAndDuplexCapabilities)
{
  runtime::ProcessConnectionAuthority process(
    u2r2::ProtocolLimits::defaults());
  const std::vector<nlohmann::json> offers{
    nlohmann::json::array({"subscribe"}),
    nlohmann::json::array({"subscribe", "publish"}),
  };
  const std::vector<std::vector<u2r2::Capability>> expected{
    {u2r2::Capability::Subscribe},
    {u2r2::Capability::Publish, u2r2::Capability::Subscribe},
  };

  for (size_t index = 0; index < offers.size(); ++index) {
    runtime::BridgeSessionProtocol session(u2r2::ProtocolLimits::defaults());
    ASSERT_EQ(
      runtime::FirstFrameRole::data_session,
      session.accept_first_frame(Hello(index + 20U, offers[index])).role);
    session.bind_v2_identity(process.allocate_session_identity());

    auto write = session.try_begin_write();
    ASSERT_TRUE(write.has_value());
    const auto response = u2r2::parse_v2(
      u2r2::decode_frame(write->frame().bytes()));
    EXPECT_EQ(expected[index], response.capabilities);
    write->release();
  }
}

TEST(BridgeV2Session, ClockCapabilityGetsItsOwnRoleAndIsConfirmed)
{
  runtime::ProcessConnectionAuthority process(
    u2r2::ProtocolLimits::defaults());
  runtime::BridgeSessionProtocol session(u2r2::ProtocolLimits::defaults());
  EXPECT_EQ(
    runtime::FirstFrameRole::clock_session,
    session.accept_first_frame(
      Hello(24, nlohmann::json::array({"publish", "clock"}))).role);
  session.bind_v2_identity(process.allocate_session_identity());

  auto write = session.try_begin_write();
  ASSERT_TRUE(write.has_value());
  const std::vector<u2r2::Capability> expected{
    u2r2::Capability::Publish, u2r2::Capability::Clock};
  EXPECT_EQ(
    expected,
    u2r2::parse_v2(u2r2::decode_frame(write->frame().bytes())).capabilities);
  write->release();
}

TEST(BridgeV2Session, ClockCapabilityNeedsPublishAndExcludesSubscribe)
{
  const std::vector<nlohmann::json> offers{
    nlohmann::json::array({"clock"}),
    nlohmann::json::array({"clock", "subscribe"}),
    nlohmann::json::array({"publish", "subscribe", "clock"}),
  };
  for (const auto & offer : offers) {
    SCOPED_TRACE(offer.dump());
    runtime::BridgeSessionProtocol session(u2r2::ProtocolLimits::defaults());
    try {
      (void)session.accept_first_frame(Hello(1, offer));
      ADD_FAILURE() << "the capabilities were accepted";
    } catch (const u2r2::ProtocolError & error) {
      EXPECT_EQ("invalid_frame", error.code());
      EXPECT_STREQ(
        "the clock capability needs publish and excludes subscribe",
        error.what());
    }
  }
}

TEST(BridgeV2Session, SubscribeOnlySessionRejectsPublishOperations)
{
  runtime::ProcessConnectionAuthority process(
    u2r2::ProtocolLimits::defaults());
  auto session = ActiveV2Session(
    process,
    u2r2::ProtocolLimits::defaults(),
    nlohmann::json::array({"subscribe"}));

  EXPECT_EQ(
    u2r2::Operation::RegisterSubscription,
    session.parse_v2_request(V2Register(session, 2)).operation);
  try {
    (void)session.parse_v2_request(V2Prepare(session, 3));
    FAIL() << "a subscribe-only session accepted a publish operation";
  } catch (const u2r2::ProtocolError & error) {
    EXPECT_EQ("missing_capability", error.code());
    EXPECT_TRUE(error.terminal());
  }
}

TEST(BridgeV2Session, PublishOnlySessionRejectsSubscriptionOperations)
{
  runtime::ProcessConnectionAuthority process(
    u2r2::ProtocolLimits::defaults());
  auto session = ActiveV2Session(process);

  EXPECT_EQ(
    u2r2::Operation::PreparePublisher,
    session.parse_v2_request(V2Prepare(session, 2)).operation);
  try {
    (void)session.parse_v2_request(V2Register(session, 3));
    FAIL() << "a publish-only session accepted a subscription operation";
  } catch (const u2r2::ProtocolError & error) {
    EXPECT_EQ("missing_capability", error.code());
    EXPECT_TRUE(error.terminal());
  }
}

TEST(BridgeV2Session, DuplexSessionAcceptsBothDirectionalOperations)
{
  runtime::ProcessConnectionAuthority process(
    u2r2::ProtocolLimits::defaults());
  auto session = ActiveV2Session(
    process,
    u2r2::ProtocolLimits::defaults(),
    nlohmann::json::array({"publish", "subscribe"}));

  EXPECT_EQ(
    u2r2::Operation::PreparePublisher,
    session.parse_v2_request(V2Prepare(session, 2)).operation);
  EXPECT_EQ(
    u2r2::Operation::RegisterSubscription,
    session.parse_v2_request(V2Register(session, 3)).operation);
}

TEST(BridgeV2Session, RegistrationReadyReplayMessageAndRemovalAreOneTransaction)
{
  runtime::ProcessConnectionAuthority process(
    u2r2::ProtocolLimits::defaults());
  auto session = ActiveV2Session(
    process,
    u2r2::ProtocolLimits::defaults(),
    nlohmann::json::array({"subscribe"}));
  const auto registration_wire = V2Register(session, 2);
  const auto registration =
    session.parse_v2_request(registration_wire);
  runtime::BridgeSerializedCallback callback;
  int factory_calls = 0;
  int entity_destructions = 0;

  const auto disposition = session.register_subscription(
    registration_wire,
    registration,
    4096U,
    [&](const u2r2::ContractIdentity & identity,
      runtime::BridgeSerializedCallback admitted) {
      ++factory_calls;
      EXPECT_EQ(41U, identity.key.contract_id);
      callback = std::move(admitted);
      EXPECT_EQ(
        runtime::BridgeSerializedAdmission::inactive,
        callback(
          reinterpret_cast<const uint8_t *>("\x00\x01\x00\x00"),
          4U,
          1U,
          runtime::BridgeSampleOrigin::external));
      return std::shared_ptr<void>(
        new int(1),
        [&](void * pointer) {
          delete static_cast<int *>(pointer);
          ++entity_destructions;
        });
    });
  EXPECT_EQ(
    runtime::BridgeSubscriptionCommand::applied,
    disposition);
  ASSERT_EQ(1, factory_calls);

  auto ready = session.try_begin_write();
  ASSERT_TRUE(ready.has_value());
  const auto ready_bytes = ready->frame().bytes();
  const auto ready_message =
    u2r2::parse_v2(u2r2::decode_frame(ready_bytes));
  EXPECT_EQ(u2r2::Operation::SubscriptionReady, ready_message.operation);
  EXPECT_EQ("ok", ready_message.status);
  EXPECT_EQ(41U, ready_message.contract_id);
  ready->release();

  const std::vector<uint8_t> payload{
    0x00U, 0x01U, 0x00U, 0x00U, 0x02U, 0x00U, 0x00U, 0x00U,
    0x41U, 0x00U};
  ASSERT_TRUE(callback);
  EXPECT_EQ(
    runtime::BridgeSerializedAdmission::accepted,
    callback(
      payload.data(),
      payload.size(),
      186U,
      runtime::BridgeSampleOrigin::external));
  auto outbound = session.try_begin_write();
  ASSERT_TRUE(outbound.has_value());
  const auto message = u2r2::parse_v2(
    u2r2::decode_frame(outbound->frame().bytes()));
  EXPECT_EQ(u2r2::Operation::Message, message.operation);
  EXPECT_EQ(1U, message.sequence);
  EXPECT_EQ(payload, u2r2::decode_frame(outbound->frame().bytes()).payload);
  outbound->release();

  EXPECT_EQ(
    runtime::BridgeSubscriptionCommand::replayed,
    session.register_subscription(
      registration_wire,
      registration,
      4096U,
      [&](const u2r2::ContractIdentity &,
        runtime::BridgeSerializedCallback) -> std::shared_ptr<void> {
        ++factory_calls;
        return {};
      }));
  EXPECT_EQ(1, factory_calls);
  auto replayed_ready = session.try_begin_write();
  ASSERT_TRUE(replayed_ready.has_value());
  EXPECT_EQ(ready_bytes, replayed_ready->frame().bytes());
  replayed_ready->release();

  const auto removal_wire = V2Unregister(session, 3);
  const auto removal = session.parse_v2_request(removal_wire);
  EXPECT_EQ(
    runtime::BridgeSubscriptionCommand::applied,
    session.unregister_subscription(
      removal_wire,
      removal,
      4096U));
  EXPECT_EQ(1, entity_destructions);
  EXPECT_EQ(
    runtime::BridgeSerializedAdmission::inactive,
    callback(
      payload.data(),
      payload.size(),
      187U,
      runtime::BridgeSampleOrigin::external));
  auto removed = session.try_begin_write();
  ASSERT_TRUE(removed.has_value());
  const auto removed_bytes = removed->frame().bytes();
  const auto removed_message =
    u2r2::parse_v2(u2r2::decode_frame(removed_bytes));
  EXPECT_EQ(u2r2::Operation::SubscriptionRemoved, removed_message.operation);
  EXPECT_EQ("ok", removed_message.status);
  EXPECT_EQ(41U, removed_message.contract_id);
  removed->release();

  EXPECT_EQ(
    runtime::BridgeSubscriptionCommand::replayed,
    session.unregister_subscription(
      removal_wire,
      removal,
      4096U));
  auto replayed_removed = session.try_begin_write();
  ASSERT_TRUE(replayed_removed.has_value());
  EXPECT_EQ(removed_bytes, replayed_removed->frame().bytes());
  replayed_removed->release();
  EXPECT_EQ(1, entity_destructions);
}

TEST(BridgeV2Session, MaximumInboundParseReservationLeavesReverseDataProgress)
{
  const auto limits = u2r2::ProtocolLimits::defaults();
  runtime::ProcessConnectionAuthority process(limits);
  auto session = ActiveV2Session(
    process,
    limits,
    nlohmann::json::array({"subscribe"}));
  const auto registration_wire = V2Register(session, 2);
  const auto registration = session.parse_v2_request(registration_wire);
  runtime::BridgeSerializedCallback callback;

  ASSERT_EQ(
    runtime::BridgeSubscriptionCommand::applied,
    session.register_subscription(
      registration_wire,
      registration,
      4096U,
      [&](const u2r2::ContractIdentity &,
        runtime::BridgeSerializedCallback admitted) {
        callback = std::move(admitted);
        return std::make_shared<int>(1);
      }));
  auto ready = session.try_begin_write();
  ASSERT_TRUE(ready.has_value());
  ready->release();

  const auto maximum_frame = u2r2::FrameSize::create(
    limits,
    limits.max_header_bytes(),
    limits.max_payload_bytes()).total_bytes();
  auto inbound_wire = session.try_begin_read(maximum_frame);
  auto inbound_parse = session.try_reserve_transient(maximum_frame);
  ASSERT_TRUE(inbound_wire.has_value());
  ASSERT_TRUE(inbound_parse.has_value());
  EXPECT_EQ(maximum_frame, session.in_flight_bytes());
  EXPECT_EQ(maximum_frame, session.transient_bytes());

  const std::vector<uint8_t> payload{
    0x00U, 0x01U, 0x00U, 0x00U, 0x02U, 0x00U, 0x00U, 0x00U,
    0x41U, 0x00U};
  ASSERT_TRUE(callback);
  EXPECT_EQ(
    runtime::BridgeSerializedAdmission::accepted,
    callback(
      payload.data(),
      payload.size(),
      187U,
      runtime::BridgeSampleOrigin::external));
  EXPECT_EQ(maximum_frame, session.transient_bytes());

  auto message = session.try_begin_write();
  ASSERT_TRUE(message.has_value());
  EXPECT_EQ(
    u2r2::Operation::Message,
    u2r2::parse_v2(u2r2::decode_frame(message->frame().bytes())).operation);
  EXPECT_GT(session.in_flight_bytes(), maximum_frame);
  message->release();
  EXPECT_EQ(maximum_frame, session.in_flight_bytes());
  inbound_wire->release();
  inbound_parse->release();
  EXPECT_EQ(0U, session.in_flight_bytes());
  EXPECT_EQ(0U, session.transient_bytes());
}

TEST(BridgeV2Session, SubscriptionCreationFailureIsCorrelatedAndSessionRemainsUsable)
{
  runtime::ProcessConnectionAuthority process(
    u2r2::ProtocolLimits::defaults());
  auto session = ActiveV2Session(
    process,
    u2r2::ProtocolLimits::defaults(),
    nlohmann::json::array({"subscribe"}));
  const auto failed_wire =
    V2Register(session, 2, 50U, "/phase186/v2/unavailable");
  const auto failed = session.parse_v2_request(failed_wire);
  EXPECT_EQ(
    runtime::BridgeSubscriptionCommand::rejected,
    session.register_subscription(
      failed_wire,
      failed,
      4096U,
      [](const u2r2::ContractIdentity &,
        runtime::BridgeSerializedCallback) -> std::shared_ptr<void> {
        throw std::runtime_error(std::string(5000U, 'x'));
      }));
  auto error = session.try_begin_write();
  ASSERT_TRUE(error.has_value());
  const auto response = u2r2::parse_v2(
    u2r2::decode_frame(error->frame().bytes()));
  EXPECT_EQ(u2r2::Operation::SubscriptionReady, response.operation);
  EXPECT_EQ("error", response.status);
  EXPECT_EQ("invalid_contract", response.error_code);
  EXPECT_FALSE(response.terminal);
  EXPECT_LE(response.error_message.size(), 512U);
  error->release();

  const auto healthy_wire =
    V2Register(session, 3, 51U, "/phase186/v2/healthy");
  const auto healthy = session.parse_v2_request(healthy_wire);
  EXPECT_EQ(
    runtime::BridgeSubscriptionCommand::applied,
    session.register_subscription(
      healthy_wire,
      healthy,
      4096U,
      [](const u2r2::ContractIdentity &,
        runtime::BridgeSerializedCallback) {
        return std::static_pointer_cast<void>(std::make_shared<int>(1));
      }));
  auto ready = session.try_begin_write();
  ASSERT_TRUE(ready.has_value());
  EXPECT_EQ(
    "ok",
    u2r2::parse_v2(
      u2r2::decode_frame(ready->frame().bytes())).status);
  ready->release();
}

TEST(BridgeV2Session, HelloRequestIdIsTheInitialSessionHighWaterMark)
{
  runtime::ProcessConnectionAuthority process(
    u2r2::ProtocolLimits::defaults());
  runtime::BridgeSessionProtocol session(u2r2::ProtocolLimits::defaults());
  ASSERT_EQ(
    runtime::FirstFrameRole::data_session,
    session.accept_first_frame(Hello(9)).role);
  session.bind_v2_identity(process.allocate_session_identity());
  auto hello_ack = session.try_begin_write();
  ASSERT_TRUE(hello_ack.has_value());
  hello_ack->release();

  try {
    (void)session.parse_v2_request(V2Prepare(session, 9));
    FAIL() << "a request reused the hello request ID";
  } catch (const u2r2::ProtocolError & error) {
    EXPECT_EQ("request_id_conflict", error.code());
    EXPECT_TRUE(error.terminal());
  }

  try {
    (void)session.parse_v2_request(V2Prepare(session, 8));
    FAIL() << "a request fell below the hello request ID";
  } catch (const u2r2::ProtocolError & error) {
    EXPECT_EQ("stale_request", error.code());
    EXPECT_FALSE(error.terminal());
  }

  EXPECT_NO_THROW(
    (void)session.parse_v2_request(V2Prepare(session, 10)));
}

TEST(BridgeV2Session, WrongSessionIdentityIsTerminalBeforeDispatch)
{
  runtime::ProcessConnectionAuthority process(
    u2r2::ProtocolLimits::defaults());
  auto session = ActiveV2Session(process);
  auto wrong = SessionHeader(session, "prepare_publisher", 2);
  wrong["sessionId"] = "wrong-session";
  wrong["topic"] = "/phase186/v2/state";
  wrong["schemaName"] = "std_msgs/msg/String";
  wrong["encoding"] = "cdr";
  wrong["qos"] = {
    {"profile", "default"},
    {"reliability", "reliable"},
    {"durability", "volatile"},
    {"history", "keep_last"},
    {"depth", 10},
  };

  try {
    (void)session.parse_v2_request(Encode(wrong));
    FAIL() << "wrong session identity was accepted";
  } catch (const u2r2::ProtocolError & error) {
    EXPECT_EQ("invalid_frame", error.code());
    EXPECT_TRUE(error.terminal());
  }
}

TEST(BridgeV2Session, PublisherMustBePreparedBeforePublish)
{
  runtime::ProcessConnectionAuthority process(
    u2r2::ProtocolLimits::defaults());
  auto session = ActiveV2Session(process);
  const auto preparation = session.parse_v2_request(V2Prepare(session, 2));
  const auto publish = session.parse_v2_request(V2Publish(session, 3, 1));

  EXPECT_THROW(session.require_publisher_ready(publish), u2r2::ProtocolError);
  session.mark_publisher_ready(preparation);
  EXPECT_NO_THROW(session.require_publisher_ready(publish));

  const auto other_topic =
    session.parse_v2_request(V2Publish(session, 4, 2, "/phase186/v2/other"));
  EXPECT_THROW(
    session.require_publisher_ready(other_topic),
    u2r2::ProtocolError);
}

TEST(BridgeV2Session, PublisherCapacityFailsBeforeAnotherContractCanMutate)
{
  const auto limits = u2r2::ProtocolLimits::defaults().with({
    {"maxContracts", 1},
  });
  runtime::ProcessConnectionAuthority process(limits);
  auto session = ActiveV2Session(process, limits);
  const auto first =
    session.parse_v2_request(V2Prepare(session, 2));
  session.require_publisher_capacity(first);
  session.mark_publisher_ready(first);

  const auto second = session.parse_v2_request(
    V2Prepare(session, 3, "/phase186/v2/second"));
  try {
    session.require_publisher_capacity(second);
    FAIL() << "a second publisher exceeded the frozen contract capacity";
  } catch (const u2r2::ProtocolError & error) {
    EXPECT_EQ("capacity_exceeded", error.code());
    EXPECT_FALSE(error.terminal());
  }
}

TEST(BridgeV2Session, ReplayReservationOccursBeforeMutationAndDuplicatesDoNotMutate)
{
  runtime::ProcessConnectionAuthority process(
    u2r2::ProtocolLimits::defaults());
  auto session = ActiveV2Session(process);
  const auto request_wire = V2Prepare(session, 2);
  const auto request = session.parse_v2_request(request_wire);
  std::size_t mutations = 0;
  const auto response = u2r2::encode_frame(
    {
      {"op", "publisher_ready"},
      {"protocolVersion", 2},
      {"requestId", 2},
      {"status", "ok"},
      {"sessionId", session.session_id()},
      {"connectionGeneration", session.connection_generation()},
    },
    {});

  const auto first = session.execute_replayable(
    u2r2::decode_frame(request_wire),
    request,
    65552,
    [&](std::vector<uint8_t>) {
      ++mutations;
      return runtime::ReplayMutationResult::success(response);
    });
  EXPECT_EQ(u2r2::ReplayDecision::begin_mutation, first);
  auto first_write = session.try_begin_write();
  ASSERT_TRUE(first_write.has_value());
  EXPECT_EQ(response, first_write->frame().bytes());
  first_write->release();

  const auto duplicate = session.execute_replayable(
    u2r2::decode_frame(request_wire),
    request,
    65552,
    [&](std::vector<uint8_t>) {
      ++mutations;
      return runtime::ReplayMutationResult::success(response);
    });
  EXPECT_EQ(u2r2::ReplayDecision::replay_cached, duplicate);
  EXPECT_EQ(1U, mutations);
  auto replay_write = session.try_begin_write();
  ASSERT_TRUE(replay_write.has_value());
  EXPECT_EQ(response, replay_write->frame().bytes());
  replay_write->release();

  auto conflicting_wire = V2Prepare(session, 2, "/phase186/v2/conflict");
  const auto conflicting = session.parse_v2_request(conflicting_wire);
  EXPECT_THROW(
    session.execute_replayable(
      u2r2::decode_frame(conflicting_wire),
      conflicting,
      65552,
      [&](std::vector<uint8_t>) {
        ++mutations;
        return runtime::ReplayMutationResult::success(response);
      }),
    u2r2::ProtocolError);
  EXPECT_EQ(1U, mutations);
}

TEST(BridgeV2Session, PublishesOfTheMaximumSizeAreAcceptedAndReplayed)
{
  const auto limits = u2r2::ProtocolLimits::defaults();
  runtime::ProcessConnectionAuthority process(limits);
  auto session = ActiveV2Session(process);
  const std::vector<uint8_t> payload(limits.max_payload_bytes(), 0x5A);
  const auto maximum_response_bytes =
    limits.fixed_frame_bytes() + limits.max_header_bytes();
  uint64_t mutations = 0;

  const auto publish = [&](uint64_t message_id, uint64_t response_bytes) {
      auto header = u2r2::decode_frame(
        V2Publish(session, message_id + 1, message_id)).header;
      header["padding"] = "";
      header["padding"] =
        std::string(limits.max_header_bytes() - header.dump().size(), 'x');
      const auto wire = u2r2::encode_frame(header, payload);
      EXPECT_EQ(
        maximum_response_bytes + limits.max_payload_bytes(), wire.size());
      auto response_header =
        SessionHeader(session, "publish_result", message_id + 1);
      response_header["messageId"] = message_id;
      response_header["status"] = "ok";
      return session.execute_replayable(
        u2r2::decode_frame(wire),
        session.parse_v2_request(wire),
        response_bytes,
        [&](std::vector<uint8_t> published) {
          EXPECT_TRUE(published == payload);
          ++mutations;
          return runtime::ReplayMutationResult::success(
            Encode(response_header));
        });
    };
  const auto publish_error = [&](uint64_t message_id, uint64_t response_bytes) {
      try {
        (void)publish(message_id, response_bytes);
      } catch (const u2r2::ProtocolError & error) {
        return error.code();
      }
      return std::string("no error");
    };

  std::vector<uint8_t> last_response;
  for (uint64_t message_id = 1; message_id <= 2; ++message_id) {
    EXPECT_EQ(
      u2r2::ReplayDecision::begin_mutation,
      publish(message_id, maximum_response_bytes));
    auto response = session.try_begin_write();
    ASSERT_TRUE(response.has_value());
    last_response = response->frame().bytes();
    response->release();
  }

  // The second message replaced the first one in the replay cache.
  EXPECT_EQ(
    u2r2::ReplayDecision::replay_cached,
    publish(2, maximum_response_bytes));
  auto replayed = session.try_begin_write();
  ASSERT_TRUE(replayed.has_value());
  EXPECT_EQ(last_response, replayed->frame().bytes());
  replayed->release();
  EXPECT_EQ("stale_request", publish_error(1, maximum_response_bytes));

  EXPECT_EQ("capacity_exceeded", publish_error(3, maximum_response_bytes + 1));
  EXPECT_EQ(2U, mutations);
}

TEST(BridgeV2Session, ExhaustedControlCapacityPreventsMutation)
{
  runtime::ProcessConnectionAuthority process(
    u2r2::ProtocolLimits::defaults());
  auto session = ActiveV2Session(process);
  auto held = session.try_reserve_control(
    u2r2::ProtocolLimits::defaults().reserved_control_queue_bytes());
  ASSERT_TRUE(held.has_value());

  const auto request_wire = V2Prepare(session, 2);
  const auto request = session.parse_v2_request(request_wire);
  std::size_t mutations = 0;
  try {
    (void)session.execute_replayable(
      u2r2::decode_frame(request_wire),
      request,
      1,
      [&](std::vector<uint8_t>) {
        ++mutations;
        return runtime::ReplayMutationResult::success({});
      });
    FAIL() << "request was admitted without response capacity";
  } catch (const u2r2::ProtocolError & error) {
    EXPECT_EQ("capacity_exceeded", error.code());
    EXPECT_FALSE(error.terminal());
  }
  EXPECT_EQ(0U, mutations);
}
}  // namespace
