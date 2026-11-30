using System.Text.Json;
using Bagevim.Api.Data;
using Bagevim.Api.Services;

var builder = WebApplication.CreateBuilder(args);

// Configure dynamic PORT binding for Render (Render injects PORT environment variable)
var port = Environment.GetEnvironmentVariable("PORT") ?? "5000";
builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

// Register core backend services
builder.Services.AddSingleton<VillaRepository>();
builder.Services.AddSingleton<JwtTokenService>();
builder.Services.AddSingleton<EmailService>();

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    });

// Configure CORS so Vercel frontend & local Vite dev server can communicate seamlessly
builder.Services.AddCors(options =>
{
    options.AddPolicy("FrontendPolicy", policy =>
    {
        var allowedOrigins = builder.Configuration
            .GetSection("AllowedOrigins")
            .Get<string[]>() ?? [];

        var frontendUrlEnv = Environment.GetEnvironmentVariable("FRONTEND_URL");

        policy
            .SetIsOriginAllowed(origin =>
            {
                if (string.IsNullOrWhiteSpace(origin)) return false;
                if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)) return false;

                // Allow localhost for development
                if (uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                    uri.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                // Allow Vercel deployments (*.vercel.app) and bagevim.az domains
                if (uri.Host.EndsWith(".vercel.app", StringComparison.OrdinalIgnoreCase) ||
                    uri.Host.EndsWith("bagevim.az", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                // Allow explicitly configured FRONTEND_URL or AllowedOrigins
                if (!string.IsNullOrWhiteSpace(frontendUrlEnv) &&
                    origin.TrimEnd('/').Equals(frontendUrlEnv.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                return allowedOrigins.Any(o =>
                    origin.TrimEnd('/').Equals(o.TrimEnd('/'), StringComparison.OrdinalIgnoreCase));
            })
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

var app = builder.Build();

app.UseCors("FrontendPolicy");

app.MapControllers();

// Health check & root info endpoints for Render health checks
app.MapGet("/", (VillaRepository repo, EmailService emailService) => Results.Ok(new
{
    service = "bagevim.az C# Backend API",
    status = "online",
    version = "2.1.0",
    emailSender = emailService.SenderEmail,
    smtpMode = emailService.IsLiveSmtpConfigured ? "LiveSmtp" : "SandboxQueue (Ready for @bagevim.az)",
    seededCounts = new
    {
        hosts = repo.GetAllHostsWithVillas().Count,
        customers = repo.GetAllCustomers().Count,
        villas = repo.GetAllVillas().Count
    },
    endpoints = new[]
    {
        "GET   /api/health",
        "GET   /api/hosts                  (List all 30 Hosts / Sahibkarlar & their 1-2 villas)",
        "GET   /api/hosts/{id}             (Get Host portfolio & owned villas)",
        "GET   /api/customers              (List all 30 sample Customers / Müştərilər)",
        "POST  /api/auth/register          (AZ phone + Email required, sends 6-digit OTP)",
        "POST  /api/auth/login             (Login with Email or +994 mobile number)",
        "POST  /api/auth/verify-email      (Verify 6-digit OTP code sent to email)",
        "POST  /api/auth/resend-code       (Resend 6-digit OTP code)",
        "POST  /api/auth/forgot-password   (Send password reset OTP code)",
        "POST  /api/auth/reset-password    (Reset password with OTP code)",
        "GET   /api/auth/me                (Get current authenticated user profile)",
        "GET   /api/favorites              (Get user's favorite villas)",
        "POST  /api/favorites/{villaId}    (Toggle favorite villa)",
        "GET   /api/villas                 (List & filter all 45 villas, supports ?hostId=HST-01)",
        "GET   /api/villas/{id}            (Get villa details & Host contact info)",
        "POST  /api/villas                 (Create new villa)",
        "GET   /api/villas/{id}/reviews    (Get reviews for villa)",
        "POST  /api/villas/{id}/reviews    (Post review for villa)",
        "GET   /api/regions                (List Azerbaijan regions & villa counts)",
        "GET   /api/bookings               (List all bookings)",
        "GET   /api/bookings/my            (Get current user's or host's bookings)",
        "POST  /api/bookings               (Create booking with AZ phone validation)",
        "GET   /api/admin/stats            (Platform statistics & email config)",
        "GET   /api/admin/outbox-emails    (Inspect sent/queued @bagevim.az OTP emails)"
    }
}));

app.MapGet("/api/health", (VillaRepository repo, EmailService emailSvc) => Results.Ok(new
{
    status = "healthy",
    timestampUtc = DateTime.UtcNow,
    villasCount = repo.GetAllVillas().Count,
    hostsCount = repo.GetAllHostsWithVillas().Count,
    customersCount = repo.GetAllCustomers().Count,
    bookingsCount = repo.GetAllBookings().Count,
    emailSender = emailSvc.SenderEmail,
    liveSmtpEnabled = emailSvc.IsLiveSmtpConfigured
}));

if (args.Contains("--verify"))
{
    using var scope = app.Services.CreateScope();
    var repo = scope.ServiceProvider.GetRequiredService<VillaRepository>();
    var jwt = scope.ServiceProvider.GetRequiredService<JwtTokenService>();
    var emailSvc = scope.ServiceProvider.GetRequiredService<EmailService>();

    var hosts = repo.GetAllHostsWithVillas();
    var customers = repo.GetAllCustomers();
    var villas = repo.GetAllVillas();

    var p1Ok = AzerbaijaniPhoneValidator.TryNormalize("+994 50 211 45 01", out var n1, out var f1, out _);
    var p2Bad = AzerbaijaniPhoneValidator.TryNormalize("+994 50 211 45 01 99", out _, out _, out _);
    var kupcaCheck = repo.CheckKupcaRegistry("KUP-AZ-104501");
    var qabalaReviews = repo.GetReviewsByVillaId("qbl-01");
    var availCalc = repo.CalculateAvailabilityAndPrice("qbl-01", "2026-12-10", "2026-12-14");
    var qabalaVilla = repo.GetVillaById("qbl-01");

    Console.WriteLine($"[VERIFY] Hosts: {hosts.Count} (2-villa hosts: {hosts.Count(h => h.VillasCount == 2)}, 1-villa hosts: {hosts.Count(h => h.VillasCount == 1)})");
    Console.WriteLine($"[VERIFY] Customers: {customers.Count}");
    Console.WriteLine($"[VERIFY] Total Villas: {villas.Count} (All Kupça verified: {villas.Count(v => v.IsKupcaVerified && !string.IsNullOrWhiteSpace(v.KupcaCode))})");
    Console.WriteLine($"[VERIFY] Kupça Check (KUP-AZ-104501): Found={kupcaCheck.Found}, Owner={kupcaCheck.HostName}, Villa={kupcaCheck.VillaTitle}");
    Console.WriteLine($"[VERIFY] Gallery Photos per Villa (qbl-01): {qabalaVilla?.GalleryUrls.Count} photos");
    Console.WriteLine($"[VERIFY] Availability & Price Calc (qbl-01, 4 nights): Available={availCalc.IsAvailable}, Nights={availCalc.NightsCount}, Discount={availCalc.DiscountPercent}%, Total={availCalc.TotalPriceAzn} AZN, 20% Deposit={availCalc.Deposit20PercentAzn} AZN");
    Console.WriteLine($"[VERIFY] Villa qbl-01 Reviews Count: {qabalaReviews.Count}, Rating: {qabalaVilla?.Rating}");
    Console.WriteLine($"[VERIFY] AZ Phone Validator (+994 50 211 45 01): {p1Ok} -> {n1} / {f1}");
    Console.WriteLine($"[VERIFY] AZ Phone Validator Reject >9 digits: {!p2Bad}");
    Console.WriteLine($"[VERIFY] Email Service Sender: {emailSvc.SenderEmail}");
    return;
}

app.Run();
