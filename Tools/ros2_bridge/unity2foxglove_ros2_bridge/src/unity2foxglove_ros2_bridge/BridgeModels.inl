struct Options
{
  std::string host = "127.0.0.1";
  int port = 8767;
  PayloadFormat payload_format = PayloadFormat::CdrWithEncapsulation;
  std::string auth_token;
  std::vector<std::string> allowed_topics;
};

bool constant_time_token_equals(const std::string & expected, const std::string & actual)
{
  if (expected.size() != actual.size()) {
    return false;
  }
  uint8_t diff = 0;
  for (size_t i = 0; i < expected.size(); ++i) {
    diff |= static_cast<uint8_t>(expected[i]) ^ static_cast<uint8_t>(actual[i]);
  }
  return diff == 0;
}

struct BridgeFrame
{
  std::string topic;
  std::string schema_name;
  std::string encoding;
  std::string profile_name = "Reliable Default";
  std::string profile = "default";
  std::string reliability = "reliable";
  std::string durability = "volatile";
  std::string history = "keep_last";
  uint32_t depth = 10U;
  uint64_t log_time_ns = 0;
  uint64_t sequence = 0;
  std::vector<uint8_t> payload;
};

struct RawFrame
{
  nlohmann::json header;
  std::vector<uint8_t> payload;
};

struct AccountedWireFrame
{
  std::vector<uint8_t> bytes;
  u2r2::ByteLease transient_lease;
  u2r2::ByteLease read_lease;
};

struct PayloadView
{
  const uint8_t * data = nullptr;
  size_t size = 0;
};

class ScopedFd
{
public:
  explicit ScopedFd(SocketHandle fd = kInvalidSocket) : fd_(fd) {}
  ~ScopedFd()
  {
    reset();
  }

  ScopedFd(const ScopedFd &) = delete;
  ScopedFd & operator=(const ScopedFd &) = delete;

  SocketHandle get() const
  {
    return fd_;
  }

  bool valid() const
  {
    return fd_ != kInvalidSocket;
  }

  SocketHandle release()
  {
    const auto released = fd_;
    fd_ = kInvalidSocket;
    return released;
  }

  void reset(SocketHandle fd = kInvalidSocket)
  {
    if (valid()) {
      close_socket(fd_);
    }
    fd_ = fd;
  }

private:
  SocketHandle fd_;
};

class ScopedNonBlockingSocket final
{
public:
  explicit ScopedNonBlockingSocket(SocketHandle socket)
  : socket_(socket)
  {
#ifdef _WIN32
    u_long enabled = 1;
    if (::ioctlsocket(socket_, FIONBIO, &enabled) != 0) {
      throw std::runtime_error(
              "failed to enter non-blocking U2R2 write mode: " +
              socket_error_text(last_socket_error()));
    }
#else
    original_flags_ = ::fcntl(socket_, F_GETFL, 0);
    if (
      original_flags_ < 0 ||
      ::fcntl(socket_, F_SETFL, original_flags_ | O_NONBLOCK) != 0)
    {
      throw std::runtime_error(
              "failed to enter non-blocking U2R2 write mode: " +
              socket_error_text(last_socket_error()));
    }
#endif
    active_ = true;
  }

  ~ScopedNonBlockingSocket()
  {
    if (!active_) {
      return;
    }
#ifdef _WIN32
    u_long disabled = 0;
    (void)::ioctlsocket(socket_, FIONBIO, &disabled);
#else
    (void)::fcntl(socket_, F_SETFL, original_flags_);
#endif
  }

  ScopedNonBlockingSocket(const ScopedNonBlockingSocket &) = delete;
  ScopedNonBlockingSocket & operator=(const ScopedNonBlockingSocket &) =
    delete;

private:
  SocketHandle socket_;
#ifndef _WIN32
  int original_flags_{0};
#endif
  bool active_{false};
};

class ClientClosedException : public std::runtime_error
{
public:
  ClientClosedException()
  : std::runtime_error("client closed")
  {
  }
};

class ClientReadTimeoutException : public std::runtime_error
{
public:
  explicit ClientReadTimeoutException(size_t expected_bytes)
  : std::runtime_error(
      "bridge client stalled while receiving " + std::to_string(expected_bytes) + " bytes")
  {
  }
};

uint16_t read_u16_le(const uint8_t * data)
{
  return static_cast<uint16_t>(data[0]) |
    static_cast<uint16_t>(static_cast<uint16_t>(data[1]) << 8);
}

uint32_t read_u32_le(const uint8_t * data)
{
  return static_cast<uint32_t>(data[0]) |
    (static_cast<uint32_t>(data[1]) << 8) |
    (static_cast<uint32_t>(data[2]) << 16) |
    (static_cast<uint32_t>(data[3]) << 24);
}

void write_u16_le(std::vector<uint8_t> & bytes, uint16_t value)
{
  bytes.push_back(static_cast<uint8_t>(value & 0xff));
  bytes.push_back(static_cast<uint8_t>((value >> 8) & 0xff));
}

void write_u32_le(std::vector<uint8_t> & bytes, uint32_t value)
{
  bytes.push_back(static_cast<uint8_t>(value & 0xff));
  bytes.push_back(static_cast<uint8_t>((value >> 8) & 0xff));
  bytes.push_back(static_cast<uint8_t>((value >> 16) & 0xff));
  bytes.push_back(static_cast<uint8_t>((value >> 24) & 0xff));
}
