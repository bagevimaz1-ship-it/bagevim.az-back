using System.Net;
using System.Net.Mail;
using System.Text.Json;
using Bagevim.Api.Models;

namespace Bagevim.Api.Services;

/// <summary>
/// Handles sending 6-digit OTP verification codes and booking notifications from bagevim.az official email
/// (e.g., noreply@bagevim.az or info@bagevim.az).
/// - When SMTP credentials (SMTP_HOST, SMTP_USER, SMTP_PASS) are configured, sends real emails via SMTP.
/// - When SMTP is not yet configured, stores the outgoing email in App_Data/outbox_emails.json and returns
///   the verification code in sandbox preview mode so everything works 100% end-to-end without failing.
/// </summary>
public class EmailService
{
    private readonly IConfiguration _config;
    private readonly ILogger<EmailService> _logger;
    private readonly string _outboxFilePath;
    private readonly List<OutgoingEmailLog> _outbox = new();
    private readonly object _lock = new();

    public EmailService(IConfiguration config, IWebHostEnvironment env, ILogger<EmailService> logger)
    {
        _config = config;
        _logger = logger;
        var dataDir = Path.Combine(env.ContentRootPath, "App_Data");
        Directory.CreateDirectory(dataDir);
        _outboxFilePath = Path.Combine(dataDir, "outbox_emails.json");
        LoadOutbox();
    }

    public string SenderEmail =>
        Environment.GetEnvironmentVariable("SMTP_FROM_EMAIL")
        ?? _config["EmailSettings:FromEmail"]
        ?? "bagevim.az1@gmail.com";

    public string SenderName =>
        Environment.GetEnvironmentVariable("SMTP_FROM_NAME")
        ?? _config["EmailSettings:FromName"]
        ?? "bagevim.az — Azərbaycanın Bağ Evləri";

    public bool IsLiveSmtpConfigured
    {
        get
        {
            var host = Environment.GetEnvironmentVariable("SMTP_HOST") ?? _config["EmailSettings:SmtpHost"];
            var user = Environment.GetEnvironmentVariable("SMTP_USER") ?? _config["EmailSettings:SmtpUser"];
            var pass = Environment.GetEnvironmentVariable("SMTP_PASS") ?? _config["EmailSettings:SmtpPass"];
            return !string.IsNullOrWhiteSpace(host) &&
                   !string.IsNullOrWhiteSpace(user) &&
                   !string.IsNullOrWhiteSpace(pass);
        }
    }

    public async Task<OutgoingEmailLog> SendVerificationCodeAsync(string toEmail, string fullName, string code, string purpose = "Hesab Təsdiqi")
    {
        var subject = $"bagevim.az — {purpose} Kodunuz: {code}";
        var htmlBody = $@"
<!DOCTYPE html>
<html lang='az'>
<head><meta charset='UTF-8'></head>
<body style='font-family: Arial, sans-serif; background-color: #0a0a0a; color: #f5f5f5; padding: 32px;'>
  <div style='max-width: 520px; margin: 0 auto; background: #171717; border: 1px solid #333; border-radius: 24px; padding: 32px;'>
    <h2 style='color: #fbbf24; margin-top: 0;'>bagevim.az</h2>
    <p>Hörmətli <strong>{WebUtility.HtmlEncode(fullName)}</strong>,</p>
    <p>Sizin <strong>bagevim.az</strong> platformasında {WebUtility.HtmlEncode(purpose.ToLowerInvariant())} üçün 6 rəqəmli təsdiq kodunuz:</p>
    <div style='background: #0a0a0a; border: 1px solid #fbbf24; border-radius: 16px; padding: 18px; text-align: center; font-size: 28px; font-weight: bold; letter-spacing: 8px; color: #fbbf24; margin: 24px 0;'>
      {WebUtility.HtmlEncode(code)}
    </div>
    <p style='font-size: 13px; color: #a3a3a3;'>Bu kod 15 dəqiqə ərzində aktivdir. Əgər bu sorğunu siz göndərməmisinizsə, bu məktubu nəzərə almayın.</p>
    <hr style='border: none; border-top: 1px solid #262626; margin: 24px 0;' />
    <p style='font-size: 12px; color: #737373;'>Göndərən: {WebUtility.HtmlEncode(SenderName)} ({WebUtility.HtmlEncode(SenderEmail)})</p>
  </div>
</body>
</html>";

        var emailLog = new OutgoingEmailLog
        {
            FromAddress = SenderEmail,
            FromName = SenderName,
            ToAddress = toEmail,
            Subject = subject,
            VerificationCode = code,
            HtmlBody = htmlBody,
            SentAtUtc = DateTime.UtcNow
        };

        if (IsLiveSmtpConfigured)
        {
            try
            {
                var host = Environment.GetEnvironmentVariable("SMTP_HOST") ?? _config["EmailSettings:SmtpHost"]!;
                var portStr = Environment.GetEnvironmentVariable("SMTP_PORT") ?? _config["EmailSettings:SmtpPort"] ?? "587";
                var user = Environment.GetEnvironmentVariable("SMTP_USER") ?? _config["EmailSettings:SmtpUser"]!;
                var pass = Environment.GetEnvironmentVariable("SMTP_PASS") ?? _config["EmailSettings:SmtpPass"]!;
                var enableSsl = !string.Equals(
                    Environment.GetEnvironmentVariable("SMTP_SSL") ?? _config["EmailSettings:EnableSsl"] ?? "true",
                    "false",
                    StringComparison.OrdinalIgnoreCase);

                int.TryParse(portStr, out var port);
                if (port <= 0) port = 587;

                using var client = new SmtpClient(host, port)
                {
                    Credentials = new NetworkCredential(user, pass),
                    EnableSsl = enableSsl,
                    Timeout = 10000
                };

                using var mailMessage = new MailMessage
                {
                    From = new MailAddress(SenderEmail, SenderName),
                    Subject = subject,
                    Body = htmlBody,
                    IsBodyHtml = true
                };
                mailMessage.To.Add(toEmail);

                await client.SendMailAsync(mailMessage);
                emailLog.SentViaSmtp = true;
                emailLog.DeliveryMode = "LiveSmtp";
                _logger.LogInformation("Verification email sent via live SMTP from {From} to {To}", SenderEmail, toEmail);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Live SMTP send failed; falling back to SandboxQueue for {To}", toEmail);
                emailLog.SentViaSmtp = false;
                emailLog.DeliveryMode = "SandboxQueue (SMTP Error Fallback)";
            }
        }
        else
        {
            emailLog.SentViaSmtp = false;
            emailLog.DeliveryMode = "SandboxQueue (Ready for @bagevim.az SMTP)";
            _logger.LogInformation(
                "[BAGEVIM.AZ MAIL QUEUE] From: {From} -> To: {To} | OTP Code: {Code}",
                SenderEmail, toEmail, code);
        }

        lock (_lock)
        {
            _outbox.Insert(0, emailLog);
            if (_outbox.Count > 100)
            {
                _outbox.RemoveRange(100, _outbox.Count - 100);
            }
            SaveOutbox();
        }

        return emailLog;
    }

    public IReadOnlyList<OutgoingEmailLog> GetRecentOutboxEmails()
    {
        lock (_lock)
        {
            return _outbox.ToList();
        }
    }

    private void LoadOutbox()
    {
        try
        {
            if (File.Exists(_outboxFilePath))
            {
                var json = File.ReadAllText(_outboxFilePath);
                var items = JsonSerializer.Deserialize<List<OutgoingEmailLog>>(json);
                if (items != null) _outbox.AddRange(items);
            }
        }
        catch
        {
            // Ignore read issues
        }
    }

    private void SaveOutbox()
    {
        try
        {
            var json = JsonSerializer.Serialize(_outbox, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_outboxFilePath, json);
        }
        catch
        {
            // Ignore write issues
        }
    }
}
