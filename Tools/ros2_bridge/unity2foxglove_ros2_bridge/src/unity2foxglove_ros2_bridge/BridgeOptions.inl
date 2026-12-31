std::string resolve_loopback_ipv4(const std::string & host)
{
  if (host == "localhost") {
    return "127.0.0.1";
  }

  in_addr addr {};
  if (inet_pton(AF_INET, host.c_str(), &addr) != 1) {
    throw std::runtime_error("reject non-loopback host '" + host + "': bridge accepts only IPv4 loopback hosts");
  }

  const uint32_t host_order = ntohl(addr.s_addr);
  if ((host_order >> 24) != 127U) {
    throw std::runtime_error("reject non-loopback host '" + host + "': do not bind 0.0.0.0, LAN, or public interfaces");
  }

  return host;
}

PayloadFormat parse_payload_format(const std::string & value)
{
  if (value == "cdr-with-encapsulation") {
    return PayloadFormat::CdrWithEncapsulation;
  }
  if (value == "cdr-body-only") {
    return PayloadFormat::CdrBodyOnly;
  }
  throw std::runtime_error("unsupported --payload-format: " + value);
}

void append_allowed_topics(const std::string & raw, std::vector<std::string> & out)
{
  size_t start = 0;
  while (start <= raw.size()) {
    const auto comma = raw.find(',', start);
    const auto token = raw.substr(
      start,
      comma == std::string::npos ? raw.size() - start : comma - start);
    const auto first = token.find_first_not_of(" \t\r\n");
    const auto last = token.find_last_not_of(" \t\r\n");
    if (first == std::string::npos) {
      throw std::runtime_error("allowed-topic contains an empty entry");
    }
    const auto topic = token.substr(first, last - first + 1);
    if (std::find(out.begin(), out.end(), topic) == out.end()) {
      out.push_back(topic);
    }
    if (comma == std::string::npos) {
      break;
    }
    start = comma + 1;
  }
}

Options parse_args(const std::vector<std::string> & args)
{
  Options options;
  if (const char * env_token = std::getenv("UNITY2FOXGLOVE_U2R2_AUTH_TOKEN")) {
    options.auth_token = env_token;
  }
  if (const char * env_topics = std::getenv("UNITY2FOXGLOVE_U2R2_ALLOWED_TOPICS")) {
    append_allowed_topics(env_topics, options.allowed_topics);
  }
  for (size_t i = 1; i < args.size(); ++i) {
    const std::string & arg = args[i];
    if (arg == "--host" && i + 1 < args.size()) {
      options.host = args[++i];
    } else if (arg == "--port" && i + 1 < args.size()) {
      try {
        options.port = std::stoi(args[++i]);
      } catch (const std::exception &) {
        throw std::runtime_error("--port must be an integer in 1..65535");
      }
    } else if (arg == "--payload-format" && i + 1 < args.size()) {
      options.payload_format = parse_payload_format(args[++i]);
    } else if (arg == "--auth-token" && i + 1 < args.size()) {
      options.auth_token = args[++i];
    } else if (arg == "--allowed-topic" && i + 1 < args.size()) {
      append_allowed_topics(args[++i], options.allowed_topics);
    } else if (
      arg == "--host" || arg == "--port" || arg == "--payload-format" ||
      arg == "--auth-token" || arg == "--allowed-topic")
    {
      throw std::runtime_error("missing value for " + arg);
    } else {
      throw std::runtime_error(
              "usage: unity2foxglove_ros2_bridge --host 127.0.0.1 --port 8767 "
              "--payload-format cdr-with-encapsulation|cdr-body-only "
              "[--auth-token <token>] [--allowed-topic <topic[,topic...]>]");
    }
  }

  options.host = resolve_loopback_ipv4(options.host);
  if (options.port <= 0 || options.port > 65535) {
    throw std::runtime_error("--port must be in 1..65535");
  }
  return options;
}

SocketHandle create_listen_socket(
  const std::string & host,
  int port,
  const rclcpp::Logger & logger)
{
  const auto resolved = resolve_loopback_ipv4(host);
  const SocketHandle fd = ::socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
  if (fd == kInvalidSocket) {
    throw std::runtime_error(
            "socket() failed: " + socket_error_text(last_socket_error()));
  }

  int opt = 1;
#ifdef _WIN32
  if (set_socket_option(
      fd,
      SOL_SOCKET,
      SO_EXCLUSIVEADDRUSE,
      &opt,
      static_cast<SocketLength>(sizeof(opt))) != 0)
  {
    const auto error = last_socket_error();
    RCLCPP_WARN(
      logger,
      "[unity2foxglove_ros2_bridge] SO_EXCLUSIVEADDRUSE failed: %s",
      socket_error_text(error).c_str());
  }
#else
  if (set_socket_option(
      fd,
      SOL_SOCKET,
      SO_REUSEADDR,
      &opt,
      static_cast<SocketLength>(sizeof(opt))) != 0)
  {
    const auto error = last_socket_error();
    RCLCPP_WARN(
      logger,
      "[unity2foxglove_ros2_bridge] SO_REUSEADDR failed, rapid restart may fail: %s",
      socket_error_text(error).c_str());
  }
#endif

  sockaddr_in address {};
  address.sin_family = AF_INET;
  address.sin_port = htons(static_cast<uint16_t>(port));
  if (inet_pton(AF_INET, resolved.c_str(), &address.sin_addr) != 1) {
    close_socket(fd);
    throw std::runtime_error("failed to parse loopback bind address");
  }

  if (::bind(fd, reinterpret_cast<sockaddr *>(&address), sizeof(address)) != 0) {
    const auto error = last_socket_error();
    close_socket(fd);
    throw std::runtime_error("bind() failed: " + socket_error_text(error));
  }
  if (::listen(fd, 4) != 0) {
    const auto error = last_socket_error();
    close_socket(fd);
    throw std::runtime_error("listen() failed: " + socket_error_text(error));
  }
  return fd;
}
