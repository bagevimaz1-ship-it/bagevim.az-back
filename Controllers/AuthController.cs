using System.Net.Mail;
using Bagevim.Api.Data;
using Bagevim.Api.Models;
using Bagevim.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Bagevim.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly VillaRepository _repository;
    private readonly JwtTokenService _jwtService;
    private readonly EmailService _emailService;

    public AuthController(
        VillaRepository repository,
        JwtTokenService jwtService,
        EmailService emailService)
    {
        _repository = repository;
        _jwtService = jwtService;
        _emailService = emailService;
    }

    [HttpPost("register")]
    public async Task<ActionResult<AuthResponseDto>> Register([FromBody] RegisterRequestDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.FullName) || dto.FullName.Trim().Length < 2 || dto.FullName.Trim().Length > 100)
        {
            return BadRequest(new { message = "Ad və soyad 2-100 simvol arası olmalıdır." });
        }

        if (dto.Email?.Length > 150 || !IsValidEmail(dto.Email ?? string.Empty, out var normalizedEmail))
        {
            return BadRequest(new { message = "Düzgün e-poçt ünvanı daxil edin (məs: ad@mail.az)." });
        }

        if (!AzerbaijaniPhoneValidator.TryNormalize(dto.Phone, out var normalizedPhone, out var formattedPhone, out var phoneError))
        {
            return BadRequest(new { message = phoneError });
        }

        if (string.IsNullOrWhiteSpace(dto.Password) || dto.Password.Length < 6 || dto.Password.Length > 128)
        {
            return BadRequest(new { message = "Şifrə 6-128 simvol arası olmalıdır." });
        }

        if (_repository.GetUserByEmail(normalizedEmail) != null)
        {
            return Conflict(new { message = "Bu e-poçt ünvanı ilə artıq hesab mövcuddur." });
        }

        if (_repository.GetUserByPhone(normalizedPhone) != null)
        {
            return Conflict(new { message = "Bu Azərbaycan mobil nömrəsi ilə artıq hesab qeydiyyatdan keçib." });
        }

        // Strict role whitelist: NEVER allow self-registration as Admin
        var requestedRole = string.Equals(dto.Role?.Trim(), "Host", StringComparison.OrdinalIgnoreCase)
            ? "Host"
            : "Customer";
        var user = _repository.CreateUser(dto.FullName.Trim(), normalizedEmail, normalizedPhone, formattedPhone, dto.Password, requestedRole);

        // Send 6-digit OTP verification code from official bagevim.az email (noreply@bagevim.az)
        var emailLog = await _emailService.SendVerificationCodeAsync(
            user.Email,
            user.FullName,
            user.EmailVerificationCode!,
            "Hesab Təsdiqi");

        var (token, expiresAt) = _jwtService.GenerateToken(user);

        return Created("/api/auth/me", new AuthResponseDto
        {
            Token = token,
            ExpiresAtUtc = expiresAt,
            User = VillaRepository.ToUserProfileDto(user),
            RequiresEmailVerification = !user.IsEmailVerified,
            EmailSenderAddress = _emailService.SenderEmail,
            DevVerificationCodePreview = emailLog.SentViaSmtp ? null : user.EmailVerificationCode,
            Message = $"Qeydiyyat tamamlandı! {_emailService.SenderEmail} ünvanından {user.Email} poçtuna 6 rəqəmli təsdiq kodu göndərildi."
        });
    }

    [HttpPost("login")]
    public ActionResult<AuthResponseDto> Login([FromBody] LoginRequestDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.EmailOrPhone) || string.IsNullOrWhiteSpace(dto.Password))
        {
            return BadRequest(new { message = "E-poçt (və ya mobil nömrə) və şifrə daxil edilməlidir." });
        }

        var identifier = dto.EmailOrPhone.Trim();
        UserAccount? user = null;

        if (identifier.Contains('@'))
        {
            var lowerEmail = identifier.ToLowerInvariant();
            user = _repository.GetUserByEmail(lowerEmail);
            if (user == null && (lowerEmail == "bagevim.az1@gmail.com" || lowerEmail == "admin@bagevim.az"))
            {
                user = _repository.GetUserByEmail("bagevim.az1@gmail.com")
                    ?? _repository.GetUserByEmail("admin@bagevim.az")
                    ?? _repository.GetUserByPhone("+994502220000");
            }
        }
        else if (AzerbaijaniPhoneValidator.TryNormalize(identifier, out var normPhone, out _, out _))
        {
            user = _repository.GetUserByPhone(normPhone);
        }
        else
        {
            user = _repository.GetUserByEmail(identifier);
        }

        if (user == null)
        {
            return Unauthorized(new { message = "E-poçt/nömrə və ya şifrə yanlışdır." });
        }

        // Account brute-force lockout check
        if (user.LockedUntilUtc.HasValue && DateTime.UtcNow < user.LockedUntilUtc.Value)
        {
            var minutesLeft = Math.Max(1, (int)Math.Ceiling((user.LockedUntilUtc.Value - DateTime.UtcNow).TotalMinutes));
            return StatusCode(429, new
            {
                message = $"Çox sayda yanlış şifrə cəhdi səbəbindən hesab müvəqqəti bloklanıb. {minutesLeft} dəqiqə sonra yenidən cəhd edin."
            });
        }

        if (!JwtTokenService.VerifyPassword(dto.Password, user.PasswordHash, user.PasswordSalt))
        {
            user.FailedLoginAttempts += 1;
            if (user.FailedLoginAttempts >= 5)
            {
                user.LockedUntilUtc = DateTime.UtcNow.AddMinutes(15);
                user.FailedLoginAttempts = 0;
            }
            _repository.UpdateUser(user);
            return Unauthorized(new { message = "E-poçt/nömrə və ya şifrə yanlışdır." });
        }

        // Successful password verification resets lockout counters
        user.FailedLoginAttempts = 0;
        user.LockedUntilUtc = null;

        if (!string.IsNullOrWhiteSpace(dto.ExpectedRole))
        {
            var exp = dto.ExpectedRole.Trim();
            // Admin can log into any mode, otherwise check if role matches (or if Host/Admin is expected)
            if (!user.Role.Equals("Admin", StringComparison.OrdinalIgnoreCase) &&
                !user.Role.Equals(exp, StringComparison.OrdinalIgnoreCase))
            {
                var roleLabel = exp.Equals("Host", StringComparison.OrdinalIgnoreCase)
                    ? "Ev Sahibi (Kirayəçi)"
                    : (exp.Equals("Admin", StringComparison.OrdinalIgnoreCase) ? "Admin" : "Müştəri");
                return Unauthorized(new { message = $"Bu hesab '{roleLabel}' kateqoriyasına aid deyil. Zəhmət olmasa düzgün giriş bölməsini seçin." });
            }
        }

        user.LastLoginAtUtc = DateTime.UtcNow;
        _repository.UpdateUser(user);

        var (token, expiresAt) = _jwtService.GenerateToken(user);

        return Ok(new AuthResponseDto
        {
            Token = token,
            ExpiresAtUtc = expiresAt,
            User = VillaRepository.ToUserProfileDto(user),
            RequiresEmailVerification = !user.IsEmailVerified,
            EmailSenderAddress = _emailService.SenderEmail,
            DevVerificationCodePreview = (!user.IsEmailVerified && !_emailService.IsLiveSmtpConfigured)
                ? user.EmailVerificationCode
                : null,
            Message = user.IsEmailVerified
                ? $"Xoş gəldiniz, {user.FullName}!"
                : $"Xoş gəldiniz! Hesabınızı tam aktivləşdirmək üçün {user.Email} ünvanına göndərilən 6 rəqəmli kodu təsdiqləyin."
        });
    }

    [HttpPost("verify-email")]
    public ActionResult<AuthResponseDto> VerifyEmail([FromBody] VerifyEmailRequestDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Email) || string.IsNullOrWhiteSpace(dto.Code))
        {
            return BadRequest(new { message = "E-poçt və 6 rəqəmli təsdiq kodu daxil edilməlidir." });
        }

        var user = _repository.GetUserByEmail(dto.Email.Trim().ToLowerInvariant());
        if (user == null)
        {
            return NotFound(new { message = "Bu e-poçt ünvanına aid istifadəçi tapılmadı." });
        }

        if (user.IsEmailVerified)
        {
            // NEVER issue a JWT token here without password/OTP authentication (prevents account takeover)
            return BadRequest(new { message = "E-poçt ünvanınız artıq təsdiqlənib. Zəhmət olmasa şifrənizlə daxil olun." });
        }

        if (user.EmailVerificationExpiresAtUtc.HasValue && DateTime.UtcNow > user.EmailVerificationExpiresAtUtc.Value)
        {
            return BadRequest(new { message = "Təsdiq kodunun vaxtı bitib. Zəhmət olmasa yeni kod göndərin." });
        }

        var cleanCode = dto.Code.Trim();
        if (string.IsNullOrWhiteSpace(user.EmailVerificationCode) ||
            !JwtTokenService.FixedTimeEqualsString(user.EmailVerificationCode, cleanCode))
        {
            user.FailedEmailOtpAttempts += 1;
            if (user.FailedEmailOtpAttempts >= 5)
            {
                user.EmailVerificationCode = null;
                user.EmailVerificationExpiresAtUtc = null;
                user.FailedEmailOtpAttempts = 0;
                _repository.UpdateUser(user);
                return BadRequest(new { message = "Çox sayda yanlış kod daxil edildi. Təhlükəsizlik üçün kod ləğv olundu — yeni kod göndərin." });
            }
            _repository.UpdateUser(user);
            return BadRequest(new { message = "Daxil edilən 6 rəqəmli təsdiq kodu yanlışdır." });
        }

        user.IsEmailVerified = true;
        user.EmailVerificationCode = null;
        user.EmailVerificationExpiresAtUtc = null;
        user.FailedEmailOtpAttempts = 0;
        _repository.UpdateUser(user);

        var (token, expiresAt) = _jwtService.GenerateToken(user);

        return Ok(new AuthResponseDto
        {
            Token = token,
            ExpiresAtUtc = expiresAt,
            User = VillaRepository.ToUserProfileDto(user),
            RequiresEmailVerification = false,
            EmailSenderAddress = _emailService.SenderEmail,
            Message = "E-poçt ünvanınız uğurla təsdiqləndi!"
        });
    }

    [HttpPost("resend-code")]
    public async Task<ActionResult> ResendVerificationCode([FromBody] ResendCodeRequestDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Email))
        {
            return BadRequest(new { message = "E-poçt ünvanı daxil edilməlidir." });
        }

        var user = _repository.GetUserByEmail(dto.Email.Trim().ToLowerInvariant());
        if (user == null)
        {
            return NotFound(new { message = "Bu e-poçt ünvanına aid istifadəçi tapılmadı." });
        }

        if (user.IsEmailVerified)
        {
            return BadRequest(new { message = "Bu e-poçt ünvanı artıq təsdiqlənib." });
        }

        user.EmailVerificationCode = VillaRepository.GenerateSixDigitOtpCode();
        user.EmailVerificationExpiresAtUtc = DateTime.UtcNow.AddMinutes(15);
        user.FailedEmailOtpAttempts = 0;
        _repository.UpdateUser(user);

        var emailLog = await _emailService.SendVerificationCodeAsync(
            user.Email,
            user.FullName,
            user.EmailVerificationCode,
            "Hesab Təsdiqi (Yeni Kod)");

        return Ok(new
        {
            message = $"Yeni 6 rəqəmli təsdiq kodu {_emailService.SenderEmail} ünvanından {user.Email} poçtuna göndərildi.",
            emailSenderAddress = _emailService.SenderEmail,
            devVerificationCodePreview = emailLog.SentViaSmtp ? null : user.EmailVerificationCode
        });
    }

    [HttpPost("forgot-password")]
    public async Task<ActionResult> ForgotPassword([FromBody] ForgotPasswordRequestDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Email))
        {
            return BadRequest(new { message = "E-poçt ünvanı daxil edilməlidir." });
        }

        var user = _repository.GetUserByEmail(dto.Email.Trim().ToLowerInvariant());
        if (user == null)
        {
            return NotFound(new { message = "Bu e-poçt ünvanına aid hesab tapılmadı." });
        }

        user.PasswordResetCode = VillaRepository.GenerateSixDigitOtpCode();
        user.PasswordResetExpiresAtUtc = DateTime.UtcNow.AddMinutes(15);
        user.FailedResetOtpAttempts = 0;
        _repository.UpdateUser(user);

        var emailLog = await _emailService.SendVerificationCodeAsync(
            user.Email,
            user.FullName,
            user.PasswordResetCode,
            "Şifrə Bərpası");

        return Ok(new
        {
            message = $"Şifrə bərpa kodu {_emailService.SenderEmail} ünvanından {user.Email} poçtuna göndərildi.",
            emailSenderAddress = _emailService.SenderEmail,
            devVerificationCodePreview = emailLog.SentViaSmtp ? null : user.PasswordResetCode
        });
    }

    [HttpPost("reset-password")]
    public ActionResult<AuthResponseDto> ResetPassword([FromBody] ResetPasswordRequestDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Email) ||
            string.IsNullOrWhiteSpace(dto.Code) ||
            string.IsNullOrWhiteSpace(dto.NewPassword))
        {
            return BadRequest(new { message = "E-poçt, bərpa kodu və yeni şifrə daxil edilməlidir." });
        }

        if (dto.NewPassword.Length < 6 || dto.NewPassword.Length > 128)
        {
            return BadRequest(new { message = "Yeni şifrə 6-128 simvol arası olmalıdır." });
        }

        var user = _repository.GetUserByEmail(dto.Email.Trim().ToLowerInvariant());
        if (user == null)
        {
            return NotFound(new { message = "Bu e-poçt ünvanına aid hesab tapılmadı." });
        }

        if (user.PasswordResetExpiresAtUtc.HasValue && DateTime.UtcNow > user.PasswordResetExpiresAtUtc.Value)
        {
            return BadRequest(new { message = "Bərpa kodunun vaxtı bitib. Yenidən sorğu göndərin." });
        }

        if (string.IsNullOrWhiteSpace(user.PasswordResetCode) ||
            !JwtTokenService.FixedTimeEqualsString(user.PasswordResetCode, dto.Code.Trim()))
        {
            user.FailedResetOtpAttempts += 1;
            if (user.FailedResetOtpAttempts >= 5)
            {
                user.PasswordResetCode = null;
                user.PasswordResetExpiresAtUtc = null;
                user.FailedResetOtpAttempts = 0;
                _repository.UpdateUser(user);
                return BadRequest(new { message = "Çox sayda yanlış kod daxil edildi. Bərpa kodu ləğv olundu — yenidən sorğu göndərin." });
            }
            _repository.UpdateUser(user);
            return BadRequest(new { message = "Şifrə bərpa kodu yanlışdır." });
        }

        var (hash, salt) = JwtTokenService.HashPassword(dto.NewPassword);
        user.PasswordHash = hash;
        user.PasswordSalt = salt;
        user.PasswordResetCode = null;
        user.PasswordResetExpiresAtUtc = null;
        user.FailedResetOtpAttempts = 0;
        user.FailedLoginAttempts = 0;
        user.LockedUntilUtc = null;
        user.IsEmailVerified = true; // Verified via email OTP
        _repository.UpdateUser(user);

        var (token, expiresAt) = _jwtService.GenerateToken(user);

        return Ok(new AuthResponseDto
        {
            Token = token,
            ExpiresAtUtc = expiresAt,
            User = VillaRepository.ToUserProfileDto(user),
            RequiresEmailVerification = false,
            EmailSenderAddress = _emailService.SenderEmail,
            Message = "Şifrəniz uğurla yeniləndi!"
        });
    }

    [HttpPost("change-password")]
    public ActionResult<AuthResponseDto> ChangePassword([FromBody] ChangePasswordRequestDto dto)
    {
        var authHeader = Request.Headers.Authorization.ToString();
        var userId = _jwtService.ValidateTokenAndGetUserId(authHeader);
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Unauthorized(new { message = "Şifrəni yeniləmək üçün hesabınıza daxil olun." });
        }

        var user = _repository.GetUserById(userId);
        if (user == null)
        {
            return Unauthorized(new { message = "İstifadəçi tapılmadı." });
        }

        if (string.IsNullOrWhiteSpace(dto.NewPassword) || dto.NewPassword.Length < 6)
        {
            return BadRequest(new { message = "Yeni şifrə ən azı 6 simvoldan ibarət olmalıdır." });
        }

        // Verify either via 6-digit Gmail/Email OTP code OR current password
        var verifiedByOtp = !string.IsNullOrWhiteSpace(dto.OtpCode) &&
                            !string.IsNullOrWhiteSpace(user.PasswordResetCode) &&
                            user.PasswordResetCode.Equals(dto.OtpCode.Trim(), StringComparison.OrdinalIgnoreCase) &&
                            (!user.PasswordResetExpiresAtUtc.HasValue || DateTime.UtcNow <= user.PasswordResetExpiresAtUtc.Value);

        var verifiedByCurrentPassword = !string.IsNullOrWhiteSpace(dto.CurrentPassword) &&
                                        JwtTokenService.VerifyPassword(dto.CurrentPassword, user.PasswordHash, user.PasswordSalt);

        if (!verifiedByOtp && !verifiedByCurrentPassword)
        {
            return BadRequest(new { message = "Cari şifrə və ya e-poçta (Gmail) göndərilən 6 rəqəmli təsdiq kodu yanlışdır." });
        }

        var (hash, salt) = JwtTokenService.HashPassword(dto.NewPassword);
        user.PasswordHash = hash;
        user.PasswordSalt = salt;
        user.PasswordResetCode = null;
        user.PasswordResetExpiresAtUtc = null;
        user.IsEmailVerified = true;
        _repository.UpdateUser(user);

        var (token, expiresAt) = _jwtService.GenerateToken(user);

        return Ok(new AuthResponseDto
        {
            Token = token,
            ExpiresAtUtc = expiresAt,
            User = VillaRepository.ToUserProfileDto(user),
            RequiresEmailVerification = false,
            EmailSenderAddress = _emailService.SenderEmail,
            Message = "Şifrəniz uğurla yeniləndi!"
        });
    }

    [HttpGet("me")]
    public ActionResult<UserProfileDto> GetCurrentUser()
    {
        var authHeader = Request.Headers.Authorization.ToString();
        var userId = _jwtService.ValidateTokenAndGetUserId(authHeader);
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Unauthorized(new { message = "Sessiya aktiv deyil və ya token vaxtı bitib." });
        }

        var user = _repository.GetUserById(userId);
        if (user == null)
        {
            return Unauthorized(new { message = "İstifadəçi tapılmadı." });
        }

        return Ok(VillaRepository.ToUserProfileDto(user));
    }

    private static bool IsValidEmail(string? email, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(email)) return false;

        try
        {
            var trimmed = email.Trim().ToLowerInvariant();
            var addr = new MailAddress(trimmed);
            if (addr.Address != trimmed || !trimmed.Contains('.')) return false;
            normalized = trimmed;
            return true;
        }
        catch
        {
            return false;
        }
    }
}
