bool is_lower_ascii_letter(char value)
{
  return value >= 'a' && value <= 'z';
}

bool is_upper_ascii_letter(char value)
{
  return value >= 'A' && value <= 'Z';
}

bool is_ascii_digit(char value)
{
  return value >= '0' && value <= '9';
}

bool is_valid_ros2_package_name(const std::string & value)
{
  if (
    value.size() < 2 || value.size() > 255 ||
    !is_lower_ascii_letter(value.front()) || value.back() == '_')
  {
    return false;
  }

  auto previous_was_separator = false;
  for (auto character : value) {
    if (
      !is_lower_ascii_letter(character) &&
      !is_ascii_digit(character) &&
      character != '_')
    {
      return false;
    }
    if (character == '_' && previous_was_separator) {
      return false;
    }
    previous_was_separator = character == '_';
  }
  return true;
}

bool is_valid_ros2_message_name(const std::string & value)
{
  if (value.empty() || value.size() > 255 || !is_upper_ascii_letter(value.front())) {
    return false;
  }

  return std::all_of(
    value.begin() + 1,
    value.end(),
    [](char character) {
      return
        is_lower_ascii_letter(character) ||
        is_upper_ascii_letter(character) ||
        is_ascii_digit(character);
    });
}

bool is_valid_ros2_message_type(const std::string & value)
{
  const auto package_separator = value.find('/');
  if (package_separator == std::string::npos) {
    return false;
  }

  constexpr const char * kMessageNamespace = "/msg/";
  constexpr size_t kMessageNamespaceLength = 5;
  if (
    value.compare(package_separator, kMessageNamespaceLength, kMessageNamespace) != 0)
  {
    return false;
  }

  const auto package_name = value.substr(0, package_separator);
  const auto message_name = value.substr(package_separator + kMessageNamespaceLength);
  return
    is_valid_ros2_package_name(package_name) &&
    is_valid_ros2_message_name(message_name);
}

bool contains_newline(const std::string & value)
{
  return value.find('\n') != std::string::npos || value.find('\r') != std::string::npos;
}

bool is_valid_ros2_topic_name(const std::string & value)
{
  if (value.empty() || value.front() != '/') {
    return false;
  }

  bool token_has_characters = false;
  for (size_t i = 1; i < value.size(); ++i) {
    const unsigned char ch = static_cast<unsigned char>(value[i]);
    if (ch == '/') {
      if (!token_has_characters) {
        return false;
      }
      token_has_characters = false;
      continue;
    }

    if (ch != '_' && std::isalnum(ch) == 0) {
      return false;
    }
    if (!token_has_characters && std::isdigit(ch) != 0) {
      return false;
    }
    token_has_characters = true;
  }

  return token_has_characters;
}

std::string qos_signature(const BridgeFrame & frame)
{
  auto append_field = [](std::string & signature, const std::string & value) {
      signature += std::to_string(value.size());
      signature.push_back(':');
      signature += value;
      signature.push_back('|');
    };

  std::string signature;
  append_field(signature, frame.schema_name);
  append_field(signature, frame.profile);
  append_field(signature, frame.reliability);
  append_field(signature, frame.durability);
  append_field(signature, frame.history);
  append_field(signature, std::to_string(frame.depth));
  return signature;
}

enum class PublisherContractDisposition
{
  CreatePublisher,
  ReusePublisher
};

class PublisherContractConflictException : public std::runtime_error
{
public:
  explicit PublisherContractConflictException(const std::string & message)
  : std::runtime_error(message)
  {
  }
};

class PublisherContractRegistry
{
public:
  PublisherContractDisposition register_or_validate(const BridgeFrame & frame)
  {
    const auto signature = qos_signature(frame);
    const auto registered = topic_signatures_.find(frame.topic);
    if (registered != topic_signatures_.end()) {
      if (registered->second != signature) {
        throw PublisherContractConflictException(
                "reject frame: topic '" + frame.topic +
                "' reused with different schemaName or QoS: was [" +
                registered->second + "] got [" + signature + "]");
      }
      return PublisherContractDisposition::ReusePublisher;
    }

    topic_signatures_.emplace(frame.topic, signature);
    return PublisherContractDisposition::CreatePublisher;
  }

  void rollback_create(const std::string & topic)
  {
    const auto registered = topic_signatures_.find(topic);
    if (registered != topic_signatures_.end()) {
      topic_signatures_.erase(registered);
    }
  }

private:
  std::unordered_map<std::string, std::string> topic_signatures_;
};

uint32_t parse_qos_depth(const nlohmann::json & value)
{
  if (value.is_number_unsigned()) {
    const auto depth = value.get<uint64_t>();
    if (depth > static_cast<uint64_t>(std::numeric_limits<uint32_t>::max())) {
      throw std::runtime_error(
              "qos.depth is outside the supported unsigned 32-bit range");
    }
    return static_cast<uint32_t>(depth);
  }

  if (value.is_number_integer()) {
    const auto depth = value.get<int64_t>();
    if (
      depth < 0 ||
      static_cast<uint64_t>(depth) >
      static_cast<uint64_t>(std::numeric_limits<uint32_t>::max()))
    {
      throw std::runtime_error(
              "qos.depth is outside the supported unsigned 32-bit range");
    }
    return static_cast<uint32_t>(depth);
  }

  throw std::runtime_error("qos.depth must be an integer");
}

void validate_qos_contract(const BridgeFrame & frame)
{
  if (
    frame.profile != "default" &&
    frame.profile != "sensor_data" &&
    frame.profile != "system_default")
  {
    throw std::runtime_error(
            "reject frame: qos.profile must be default, sensor_data, or system_default");
  }
  if (
    frame.reliability != "system_default" &&
    frame.reliability != "reliable" &&
    frame.reliability != "best_effort")
  {
    throw std::runtime_error(
            "reject frame: qos.reliability must be system_default, reliable, or best_effort");
  }
  if (
    frame.durability != "system_default" &&
    frame.durability != "volatile" &&
    frame.durability != "transient_local")
  {
    throw std::runtime_error(
            "reject frame: qos.durability must be system_default, volatile, or transient_local");
  }
  if (
    frame.history != "system_default" &&
    frame.history != "keep_last" &&
    frame.history != "keep_all")
  {
    throw std::runtime_error(
            "reject frame: qos.history must be system_default, keep_last, or keep_all");
  }
  if (frame.history == "keep_last") {
    if (frame.depth < 1U) {
      throw std::runtime_error("reject frame: qos.depth must be >= 1 for keep_last");
    }
  } else if (frame.depth != 0) {
    throw std::runtime_error(
            "reject frame: qos.depth must be 0 unless qos.history is keep_last");
  }
}

rmw_qos_profile_t qos_profile_for(const BridgeFrame & frame)
{
  if (frame.profile == "default") {
    return rmw_qos_profile_default;
  }
  if (frame.profile == "sensor_data") {
    return rmw_qos_profile_sensor_data;
  }
  if (frame.profile == "system_default") {
    return rmw_qos_profile_system_default;
  }
  throw std::runtime_error("reject frame: unsupported qos.profile");
}

rmw_qos_reliability_policy_t qos_reliability_for(const BridgeFrame & frame)
{
  if (frame.reliability == "system_default") {
    return RMW_QOS_POLICY_RELIABILITY_SYSTEM_DEFAULT;
  }
  if (frame.reliability == "reliable") {
    return RMW_QOS_POLICY_RELIABILITY_RELIABLE;
  }
  if (frame.reliability == "best_effort") {
    return RMW_QOS_POLICY_RELIABILITY_BEST_EFFORT;
  }
  throw std::runtime_error("reject frame: unsupported qos.reliability");
}

rmw_qos_durability_policy_t qos_durability_for(const BridgeFrame & frame)
{
  if (frame.durability == "system_default") {
    return RMW_QOS_POLICY_DURABILITY_SYSTEM_DEFAULT;
  }
  if (frame.durability == "volatile") {
    return RMW_QOS_POLICY_DURABILITY_VOLATILE;
  }
  if (frame.durability == "transient_local") {
    return RMW_QOS_POLICY_DURABILITY_TRANSIENT_LOCAL;
  }
  throw std::runtime_error("reject frame: unsupported qos.durability");
}

rmw_qos_history_policy_t qos_history_for(const BridgeFrame & frame)
{
  if (frame.history == "system_default") {
    return RMW_QOS_POLICY_HISTORY_SYSTEM_DEFAULT;
  }
  if (frame.history == "keep_last") {
    return RMW_QOS_POLICY_HISTORY_KEEP_LAST;
  }
  if (frame.history == "keep_all") {
    return RMW_QOS_POLICY_HISTORY_KEEP_ALL;
  }
  throw std::runtime_error("reject frame: unsupported qos.history");
}

rclcpp::QoS make_qos(const BridgeFrame & frame)
{
  validate_qos_contract(frame);

  const auto base_profile = qos_profile_for(frame);
  auto qos = rclcpp::QoS(
    rclcpp::QoSInitialization::from_rmw(base_profile),
    base_profile);
  auto & rmw_profile = qos.get_rmw_qos_profile();
  rmw_profile.reliability = qos_reliability_for(frame);
  rmw_profile.durability = qos_durability_for(frame);
  rmw_profile.history = qos_history_for(frame);
  rmw_profile.depth = static_cast<size_t>(frame.depth);
  return qos;
}
