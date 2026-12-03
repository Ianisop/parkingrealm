namespace ParkingRealm.Data;

public enum LoginAttemptOutcome
{
    InProgress,
    Succeeded,
    Failed,
    LockedOut,
    RateLimited,
    InvalidRequest,
    Unavailable
}

public class LoginAttempt
{
    public long Id { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public required string IpAddress { get; set; }
    public string? UserId { get; set; }
    public LoginAttemptOutcome Outcome { get; set; }
}
