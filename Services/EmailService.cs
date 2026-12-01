using System.Net;
using System.Net.Http.Headers;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using Bagevim.Api.Models;

namespace Bagevim.Api.Services;

/// <summary>
/// Handles sending 6-digit OTP verification codes and booking notifications from bagevim.az.
/// Priority order:
/// 1. Brevo HTTPS API (BREVO_API_KEY) — works on Render Free tier (port 443) and supports Gmail sender.
/// 2. Resend HTTPS API (RESEND_API_KEY) — works on Render Free tier (port 443).
/// 3. Classic SMTP (SMTP_HOST, SMTP_USER, SMTP_PASS) — works locally and on paid hosting where port 587 is open.
/// 4. SandboxQueue fallback — stores outgoing emails in App_Data/outbox_emails.json.
/// </summary>
public class EmailService
{
    private static readonly HttpClient _httpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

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
        FirstNonEmpty(
            Environment.GetEnvironmentVariable("SMTP_FROM_EMAIL"),
            Environment.GetEnvironmentVariable("EMAIL_FROM"),
            _config["EmailSettings:FromEmail"])
        ?? "bagevim.az1@gmail.com";

    public string SenderName =>
        FirstNonEmpty(
            Environment.GetEnvironmentVariable("SMTP_FROM_NAME"),
            Environment.GetEnvironmentVariable("EMAIL_FROM_NAME"),
            _config["EmailSettings:FromName"])
        ?? "bagevim.az — Azərbaycanın Bağ Evləri";

    private string? EmailWebhookUrl =>
        FirstNonEmpty(
            Environment.GetEnvironmentVariable("EMAIL_WEBHOOK_URL"),
            _config["EmailSettings:WebhookUrl"]);

    private string? EmailWebhookSecret =>
        FirstNonEmpty(
            Environment.GetEnvironmentVariable("EMAIL_WEBHOOK_SECRET"),
            _config["EmailSettings:WebhookSecret"]);

    private string? BrevoApiKey =>
        FirstNonEmpty(
            Environment.GetEnvironmentVariable("BREVO_API_KEY"),
            _config["EmailSettings:BrevoApiKey"]);

    private string? ResendApiKey =>
        FirstNonEmpty(
            Environment.GetEnvironmentVariable("RESEND_API_KEY"),
            _config["EmailSettings:ResendApiKey"]);

    private bool IsWebhookConfigured => !string.IsNullOrWhiteSpace(EmailWebhookUrl);
    private bool IsBrevoConfigured => !string.IsNullOrWhiteSpace(BrevoApiKey);
    private bool IsResendConfigured => !string.IsNullOrWhiteSpace(ResendApiKey);

    private bool IsRawSmtpConfigured
    {
        get
        {
            var host = FirstNonEmpty(Environment.GetEnvironmentVariable("SMTP_HOST"), _config["EmailSettings:SmtpHost"]);
            var user = FirstNonEmpty(Environment.GetEnvironmentVariable("SMTP_USER"), _config["EmailSettings:SmtpUser"]);
            var pass = FirstNonEmpty(Environment.GetEnvironmentVariable("SMTP_PASS"), _config["EmailSettings:SmtpPass"]);
            return !string.IsNullOrWhiteSpace(host) &&
                   !string.IsNullOrWhiteSpace(user) &&
                   !string.IsNullOrWhiteSpace(pass);
        }
    }

    public bool IsLiveSmtpConfigured => IsWebhookConfigured || IsBrevoConfigured || IsResendConfigured || IsRawSmtpConfigured;

    public string ActiveProvider =>
        IsWebhookConfigured ? "GmailAppsScriptWebhook" :
        IsBrevoConfigured ? "BrevoHttpsApi" :
        IsResendConfigured ? "ResendHttpsApi" :
        IsRawSmtpConfigured ? "LiveSmtp" :
        "SandboxQueue";

    private static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();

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

        if (IsWebhookConfigured)
        {
            try
            {
                await SendViaWebhookAsync(toEmail, fullName, subject, htmlBody);
                emailLog.SentViaSmtp = true;
                emailLog.DeliveryMode = "GmailAppsScriptWebhook";
                _logger.LogInformation("Verification email sent via Gmail Apps Script Webhook to {To}", toEmail);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Gmail Apps Script Webhook send failed; falling back to SandboxQueue for {To}", toEmail);
                emailLog.SentViaSmtp = false;
                emailLog.DeliveryMode = $"SandboxQueue (Webhook Error: {ex.Message})";
            }
        }
        else if (IsBrevoConfigured)
        {
            try
            {
                await SendViaBrevoAsync(toEmail, fullName, subject, htmlBody);
                emailLog.SentViaSmtp = true;
                emailLog.DeliveryMode = "BrevoHttpsApi";
                _logger.LogInformation("Verification email sent via Brevo HTTPS API from {From} to {To}", SenderEmail, toEmail);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Brevo HTTPS API send failed; falling back to SandboxQueue for {To}", toEmail);
                emailLog.SentViaSmtp = false;
                emailLog.DeliveryMode = $"SandboxQueue (Brevo Error: {ex.Message})";
            }
        }
        else if (IsResendConfigured)
        {
            try
            {
                await SendViaResendAsync(toEmail, subject, htmlBody);
                emailLog.SentViaSmtp = true;
                emailLog.DeliveryMode = "ResendHttpsApi";
                _logger.LogInformation("Verification email sent via Resend HTTPS API from {From} to {To}", SenderEmail, toEmail);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Resend HTTPS API send failed; falling back to SandboxQueue for {To}", toEmail);
                emailLog.SentViaSmtp = false;
                emailLog.DeliveryMode = $"SandboxQueue (Resend Error: {ex.Message})";
            }
        }
        else if (IsRawSmtpConfigured)
        {
            try
            {
                var host = FirstNonEmpty(Environment.GetEnvironmentVariable("SMTP_HOST"), _config["EmailSettings:SmtpHost"])!;
                var portStr = FirstNonEmpty(Environment.GetEnvironmentVariable("SMTP_PORT"), _config["EmailSettings:SmtpPort"]) ?? "587";
                var user = FirstNonEmpty(Environment.GetEnvironmentVariable("SMTP_USER"), _config["EmailSettings:SmtpUser"])!;
                var pass = FirstNonEmpty(Environment.GetEnvironmentVariable("SMTP_PASS"), _config["EmailSettings:SmtpPass"])!;
                var enableSsl = !string.Equals(
                    FirstNonEmpty(Environment.GetEnvironmentVariable("SMTP_SSL"), _config["EmailSettings:EnableSsl"]) ?? "true",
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
            emailLog.DeliveryMode = "SandboxQueue (Ready for Brevo/Resend/SMTP)";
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

    private async Task SendViaWebhookAsync(string toEmail, string toName, string subject, string htmlBody)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, EmailWebhookUrl!);
        var payload = new
        {
            secret = EmailWebhookSecret ?? string.Empty,
            to = toEmail,
            toName = string.IsNullOrWhiteSpace(toName) ? toEmail : toName,
            fromName = SenderName,
            subject,
            html = htmlBody
        };

        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        using var response = await _httpClient.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Webhook HTTP {(int)response.StatusCode}: {body}");
        }

        if (body.Contains("<html", StringComparison.OrdinalIgnoreCase) && !body.Contains("\"ok\":true", StringComparison.OrdinalIgnoreCase))
        {
            throw new HttpRequestException("Apps Script Web App must be deployed with 'Who has access: Anyone'.");
        }

        if (body.Contains("\"ok\":false", StringComparison.OrdinalIgnoreCase))
        {
            throw new HttpRequestException($"Apps Script returned error: {body}");
        }
    }

    private async Task SendViaBrevoAsync(string toEmail, string toName, string subject, string htmlBody)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.brevo.com/v3/smtp/email");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Add("api-key", BrevoApiKey!);

        var payload = new
        {
            sender = new { name = SenderName, email = SenderEmail },
            to = new[] { new { email = toEmail, name = string.IsNullOrWhiteSpace(toName) ? toEmail : toName } },
            subject,
            htmlContent = htmlBody
        };

        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        using var response = await _httpClient.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync();
            throw new HttpRequestException($"Brevo HTTP {(int)response.StatusCode}: {body}");
        }
    }

    private async Task SendViaResendAsync(string toEmail, string subject, string htmlBody)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ResendApiKey!);

        var configuredFrom = FirstNonEmpty(
            Environment.GetEnvironmentVariable("RESEND_FROM_EMAIL"),
            Environment.GetEnvironmentVariable("SMTP_FROM_EMAIL"),
            Environment.GetEnvironmentVariable("EMAIL_FROM"));

        // Resend does not allow unverified @gmail.com senders; fall back to Resend's built-in onboarding@resend.dev
        var resendFromEmail = !string.IsNullOrWhiteSpace(configuredFrom) &&
                              !configuredFrom.EndsWith("@gmail.com", StringComparison.OrdinalIgnoreCase)
            ? configuredFrom
            : "onboarding@resend.dev";

        var payload = new
        {
            from = $"bagevim.az <{resendFromEmail}>",
            to = new[] { toEmail },
            subject,
            html = htmlBody
        };

        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        using var response = await _httpClient.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync();
            throw new HttpRequestException($"Resend HTTP {(int)response.StatusCode}: {body}");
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
