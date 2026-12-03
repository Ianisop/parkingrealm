using System.ComponentModel.DataAnnotations;

namespace ParkingRealm.Authentication;

public class LoginSecurityOptions
{
    public const string SectionName = "LoginSecurity";

    [Range(1, 100)]
    public int AccountMaxFailedAttempts { get; set; } = 5;

    [Range(1, 1440)]
    public int AccountLockoutMinutes { get; set; } = 15;

    [Range(1, 1000)]
    public int IpMaxFailedAttempts { get; set; } = 10;

    [Range(1, 1440)]
    public int IpFailureWindowMinutes { get; set; } = 15;
}
