using ParkingRealm.Booking;

namespace ParkingRealm.Tests;

[Trait("UseCase", "UC08")]
public class UC08BookingCriteriaTests
{
    // UC08: A valid future interval is converted from local time with an offset to UTC.
    [Fact]
    public void Valid_interval_is_converted_to_utc()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);
        const string start = "2026-01-01T13:00:00+01:00";
        const string end = "2026-01-01T14:00:00+01:00";

        // Act
        var errors = BookingInterval.Validate(start, end, now, requireFuture: true, out var interval);

        // Assert
        Assert.Empty(errors);
        Assert.True(interval.Start.EqualsExact(now.AddHours(2)));
        Assert.True(interval.End.EqualsExact(now.AddHours(3)));
    }

    // UC08: A booking cannot end before it starts.
    [Fact]
    public void End_before_start_is_rejected()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);
        const string start = "2026-01-01T13:00:00Z";
        const string end = "2026-01-01T12:00:00Z";

        // Act
        var errors = BookingInterval.Validate(start, end, now, requireFuture: true, out _);

        // Assert
        Assert.Contains("end", errors.Keys);
    }
}
