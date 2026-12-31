ReplayAdmission::ReplayAdmission(
  std::shared_ptr<void> owner,
  uint64_t request_id,
  ReplayDecision decision,
  std::vector<uint8_t> cached_response,
  std::shared_ptr<void> rollback,
  std::shared_ptr<void> scheduler_identity,
  std::optional<ContractIdentity> bound_identity,
  std::optional<Operation> bound_operation)
: owner_(std::move(owner)),
  request_id_(request_id),
  decision_(decision),
  cached_response_(std::move(cached_response)),
  rollback_(std::move(rollback)),
  scheduler_identity_(std::move(scheduler_identity)),
  bound_identity_(std::move(bound_identity)),
  bound_operation_(std::move(bound_operation))
{
}

ReplayAdmission::~ReplayAdmission() = default;

ReplayDecision ReplayAdmission::decision() const noexcept
{
  return decision_;
}

uint64_t ReplayAdmission::request_id() const noexcept
{
  return request_id_;
}

const std::vector<uint8_t> & ReplayAdmission::cached_response() const noexcept
{
  return cached_response_;
}
