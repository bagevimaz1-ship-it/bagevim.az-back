namespace Bagevim.Api.Models;

public class UserAccount
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string PhoneNormalized { get; set; } = string.Empty; // +994501234567
    public string PhoneFormatted { get; set; } = string.Empty;  // +994 (50) 123-45-67
    public string PasswordHash { get; set; } = string.Empty;
    public string PasswordSalt { get; set; } = string.Empty;
    public string Role { get; set; } = "Customer"; // "Customer" | "Host" | "Admin"
    public bool IsEmailVerified { get; set; }
    public string? EmailVerificationCode { get; set; }
    public DateTime? EmailVerificationExpiresAtUtc { get; set; }
    public string? PasswordResetCode { get; set; }
    public DateTime? PasswordResetExpiresAtUtc { get; set; }
    public int FailedLoginAttempts { get; set; }
    public DateTime? LockedUntilUtc { get; set; }
    public int FailedEmailOtpAttempts { get; set; }
    public int FailedResetOtpAttempts { get; set; }
    public List<string> FavoriteVillaIds { get; set; } = new();
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginAtUtc { get; set; }
}

public class UserProfileDto
{
    public string Id { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string PhoneFormatted { get; set; } = string.Empty;
    public string Role { get; set; } = "Customer";
    public bool IsEmailVerified { get; set; }
    public List<string> FavoriteVillaIds { get; set; } = new();
    public DateTime CreatedAtUtc { get; set; }
}

public class RegisterRequestDto
{
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    // "Customer" (Müştəri) or "Host" (Ev sahibi / Evini kirayə qoyan)
    public string Role { get; set; } = "Customer";
}

public class LoginRequestDto
{
    // Supports login via Email or Azerbaijani Phone Number
    public string EmailOrPhone { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    // Optional expected role filter ("Customer" | "Host" | "Admin")
    public string? ExpectedRole { get; set; }
}

public class VerifyEmailRequestDto
{
    public string Email { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
}

public class ResendCodeRequestDto
{
    public string Email { get; set; } = string.Empty;
}

public class ForgotPasswordRequestDto
{
    public string Email { get; set; } = string.Empty;
}

public class ResetPasswordRequestDto
{
    public string Email { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string NewPassword { get; set; } = string.Empty;
}

public class ChangePasswordRequestDto
{
    public string? CurrentPassword { get; set; }
    public string? OtpCode { get; set; }
    public string NewPassword { get; set; } = string.Empty;
}

public class AuthResponseDto
{
    public string Token { get; set; } = string.Empty;
    public DateTime ExpiresAtUtc { get; set; }
    public UserProfileDto User { get; set; } = new();
    public string Message { get; set; } = string.Empty;
    public bool RequiresEmailVerification { get; set; }
    // Included when SMTP is in dev/sandbox mode so user can test verification immediately before bagevim.az mail is connected
    public string? DevVerificationCodePreview { get; set; }
    public string EmailSenderAddress { get; set; } = "bagevim.az1@gmail.com";
}
