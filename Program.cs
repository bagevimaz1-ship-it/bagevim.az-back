using System.Text.Json;
using System.Threading.RateLimiting;
using Bagevim.Api.Data;
using Bagevim.Api.Services;
using Microsoft.AspNetCore.HttpOverrides;

var builder = WebApplication.CreateBuilder(args);

// Configure dynamic PORT binding for Render (Render injects PORT environment variable)
var port = Environment.GetEnvironmentVariable("PORT") ?? "5000";
builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

// Harden Kestrel: hide Server header & cap request payload size to 1 MB against DoS
builder.WebHost.ConfigureKestrel(options =>
{
    options.AddServerHeader = false;
    options.Limits.MaxRequestBodySize = 1_048_576;
});

// Register core backend services
builder.Services.AddSingleton<VillaRepository>();
builder.Services.AddSingleton<JwtTokenService>();
builder.Services.AddSingleton<EmailService>();

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    });

// Trust Render's reverse proxy X-Forwarded-For / X-Forwarded-Proto headers so rate limiting tracks real client IPs
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

// Per-IP Rate Limiting to block brute-force login, OTP guessing, email flooding & DoS
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, token) =>
    {
        context.HttpContext.Response.ContentType = "application/json; charset=utf-8";
        await context.HttpContext.Response.WriteAsync(
            JsonSerializer.Serialize(new
            {
                message = "Çox sayda sorğu göndərildi. Təhlükəsizlik üçün 1 dəqiqə gözləyib yenidən cəhd edin."
            }),
            token);
    };

    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
    {
        var ip = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var path = httpContext.Request.Path.Value ?? string.Empty;

        // Strict limit on authentication & OTP endpoints (15 req/min per IP)
        if (path.StartsWith("/api/auth/", StringComparison.OrdinalIgnoreCase))
        {
            return RateLimitPartition.GetFixedWindowLimiter(
                partitionKey: $"auth:{ip}",
                factory: _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 15,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true
                });
        }

        // Strict limit on write operations (bookings, reviews, villa mutations) (25 req/min per IP)
        if (!HttpMethods.IsGet(httpContext.Request.Method) && !HttpMethods.IsOptions(httpContext.Request.Method))
        {
            return RateLimitPartition.GetFixedWindowLimiter(
                partitionKey: $"write:{ip}",
                factory: _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 25,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true
                });
        }

        // General read rate limit (120 req/min per IP)
        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: $"read:{ip}",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 120,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            });
    });
});

// Strict CORS whitelist (blocks arbitrary third-party *.vercel.app / *.onrender.com sites)
builder.Services.AddCors(options =>
{
    options.AddPolicy("FrontendPolicy", policy =>
    {
        var configuredOrigins = new HashSet<string>(
            builder.Configuration.GetSection("AllowedOrigins").Get<string[]>() ?? [],
            StringComparer.OrdinalIgnoreCase);

        // Known official production frontend origins
        configuredOrigins.Add("https://front-zeta-liard.vercel.app");
        configuredOrigins.Add("https://bagevim-az-front.onrender.com");
        configuredOrigins.Add("https://bagevim.az");
        configuredOrigins.Add("https://www.bagevim.az");

        var frontendUrlEnv = Environment.GetEnvironmentVariable("FRONTEND_URL");
        if (!string.IsNullOrWhiteSpace(frontendUrlEnv))
        {
            configuredOrigins.Add(frontendUrlEnv.Trim().TrimEnd('/'));
        }

        var extraOriginsEnv = Environment.GetEnvironmentVariable("ALLOWED_ORIGINS");
        if (!string.IsNullOrWhiteSpace(extraOriginsEnv))
        {
            foreach (var item in extraOriginsEnv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                configuredOrigins.Add(item.TrimEnd('/'));
            }
        }

        policy
            .SetIsOriginAllowed(origin =>
            {
                if (string.IsNullOrWhiteSpace(origin)) return false;
                if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)) return false;

                // Allow localhost (dev) and native Capacitor / Ionic WebView origins for iOS & Android apps
                if (uri.Scheme.Equals("capacitor", StringComparison.OrdinalIgnoreCase) ||
                    uri.Scheme.Equals("ionic", StringComparison.OrdinalIgnoreCase) ||
                    uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                    uri.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                // Allow official bagevim.az domains over HTTPS
                if (uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) &&
                    (uri.Host.Equals("bagevim.az", StringComparison.OrdinalIgnoreCase) ||
                     uri.Host.EndsWith(".bagevim.az", StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }

                // Exact match against configured origins
                return configuredOrigins.Contains(origin.TrimEnd('/'));
            })
            .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE", "OPTIONS")
            .WithHeaders("Content-Type", "Authorization", "Accept");
    });
});

var app = builder.Build();

app.UseForwardedHeaders();

// Global HTTP security headers
app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers["X-Content-Type-Options"] = "nosniff";
    headers["X-Frame-Options"] = "DENY";
    headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    headers["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";

    if (app.Environment.IsProduction())
    {
        headers["Strict-Transport-Security"] = "max-age=31536000; includeSubDomains";
    }

    var path = context.Request.Path.Value ?? string.Empty;
    if (path.StartsWith("/api/auth/", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith("/api/admin/", StringComparison.OrdinalIgnoreCase))
    {
        headers["Cache-Control"] = "no-store, no-cache, must-revalidate";
        headers["Pragma"] = "no-cache";
    }

    await next();
});

app.UseCors("FrontendPolicy");
app.UseRateLimiter();

app.MapControllers();

// Minimal root & health endpoints (no internal endpoint enumeration or PII disclosure)
app.MapGet("/", () => Results.Ok(new
{
    service = "bagevim.az API",
    status = "online",
    version = "2.2.0"
}));

app.MapGet("/api/health", (VillaRepository repo, EmailService emailSvc) => Results.Ok(new
{
    status = "healthy",
    timestampUtc = DateTime.UtcNow,
    villasCount = repo.GetAllVillas().Count,
    emailProvider = emailSvc.ActiveProvider,
    liveSmtpEnabled = emailSvc.IsLiveSmtpConfigured
}));

if (args.Contains("--verify"))
{
    using var scope = app.Services.CreateScope();
    var repo = scope.ServiceProvider.GetRequiredService<VillaRepository>();
    var jwt = scope.ServiceProvider.GetRequiredService<JwtTokenService>();
    var emailSvc = scope.ServiceProvider.GetRequiredService<EmailService>();

    var passed = 0;
    var failed = 0;
    void AssertTest(string name, bool condition, string details)
    {
        if (condition)
        {
            passed++;
            Console.WriteLine($"[PASS] {name} -> {details}");
        }
        else
        {
            failed++;
            Console.WriteLine($"[FAIL] {name} -> {details}");
        }
    }

    // 1. Seeded Hosts, Customers & Villas
    var hosts = repo.GetAllHostsWithVillas();
    var customers = repo.GetAllCustomers();
    var villas = repo.GetAllVillas();
    AssertTest("Test 01: 30 Sahibkar (15x2 ev, 15x1 ev)", hosts.Count == 30 && hosts.Count(h => h.VillasCount == 2) == 15 && hosts.Count(h => h.VillasCount == 1) == 15, $"Hosts={hosts.Count} (2-ev={hosts.Count(h => h.VillasCount == 2)}, 1-ev={hosts.Count(h => h.VillasCount == 1)})");
    AssertTest("Test 02: 30 Müştəri bazası", customers.Count == 30, $"Customers={customers.Count}");
    AssertTest("Test 03: 45 Bağ Evi & 5 Rakurslu Qalereya", villas.Count == 45 && villas.All(v => v.GalleryUrls.Count == 5), $"Villas={villas.Count}, AllHave5Photos={villas.All(v => v.GalleryUrls.Count == 5)}");

    // 2. Azerbaijani Phone Validator
    var p1Ok = AzerbaijaniPhoneValidator.TryNormalize("+994 50 211 45 01", out var n1, out var f1, out _);
    var p2Ok = AzerbaijaniPhoneValidator.TryNormalize("055-312-60-02", out var n2, out _, out _);
    var p3Bad = AzerbaijaniPhoneValidator.TryNormalize("+994 50 211 45 01 99", out _, out _, out _);
    var p4Bad = AzerbaijaniPhoneValidator.TryNormalize("+994 88 123 45 67", out _, out _, out _);
    AssertTest("Test 04: AZ Mobil Nömrə Validatoru (+994 & 9 rəqəm)", p1Ok && p2Ok && !p3Bad && !p4Bad && n1 == "+994502114501" && n2 == "+994553126002", $"Normalized={n1} ({f1}), Reject>9Digits={!p3Bad}, RejectBadPrefix={!p4Bad}");

    // 3. Official Kupça (Çıxarış) Registry & Conflict Check
    var kupca1 = repo.CheckKupcaRegistry("KUP-AZ-104501");
    var kupcaFree = repo.CheckKupcaRegistry("KUP-AZ-999888");
    var kupcaConflict = repo.AssignAndVerifyVillaKupca("qub-02", "KUP-AZ-104501");
    AssertTest("Test 05: Kupça (Çıxarış) Reyestr Yoxlaması", kupca1.Found && kupca1.HostId == "HST-01" && !kupcaFree.Found && kupcaConflict.Status == "Conflict", $"KUP-AZ-104501 Owner={kupca1.HostName}, FreeCode={!kupcaFree.Found}, ConflictBlocked={kupcaConflict.Status == "Conflict"}");

    // 4. User Registration + 6-Digit Email OTP + JWT Token
    var testUser = repo.CreateUser("Test İstifadəçi", "test.verify@bagevim.az", "+994507654321", "+994 (50) 765-43-21", "Secret123!", "Customer");
    var otpCode = testUser.EmailVerificationCode!;
    var emailLog = emailSvc.SendVerificationCodeAsync(testUser.Email, testUser.FullName, otpCode, "Test Təsdiqi").GetAwaiter().GetResult();
    var (jwtToken, _) = jwt.GenerateToken(testUser);
    var validatedUserId = jwt.ValidateTokenAndGetUserId($"Bearer {jwtToken}");
    var pwdValid = JwtTokenService.VerifyPassword("Secret123!", testUser.PasswordHash, testUser.PasswordSalt);
    AssertTest("Test 06: Qeydiyyat, Şifrə Hash, JWT & bagevim.az1@gmail.com OTP", otpCode.Length == 6 && emailLog.FromAddress == "bagevim.az1@gmail.com" && validatedUserId == testUser.Id && pwdValid, $"UserId={testUser.Id}, OTP={otpCode}, From={emailLog.FromAddress}, JWTValid={validatedUserId == testUser.Id}");

    // 5. Availability Calendar, Multi-Night Discount & Overlap Detection
    var availBefore = repo.CalculateAvailabilityAndPrice("ism-06", "2026-12-20", "2026-12-24"); // 4 nights -> 5% discount
    var createdBooking = repo.CreateBooking(new Bagevim.Api.Models.CreateBookingDto
    {
        VillaId = "ism-06",
        VillaTitle = "İsmayıllı Lahıc Dağ Kotteci",
        Region = "İsmayıllı",
        CheckInDate = "2026-12-20",
        CheckOutDate = "2026-12-24",
        Guests = "4-6 nəfər",
        CustomerName = "Test Müştəri",
        CustomerPhone = "+994507654321",
        PaymentMethod = "Deposit20Card"
    }, "+994507654321", "+994 (50) 765-43-21", testUser);
    var availAfter = repo.CalculateAvailabilityAndPrice("ism-06", "2026-12-21", "2026-12-23"); // Overlaps with 20..24
    AssertTest("Test 07: Təqvim, Endirim (5%) və Dolu Tarix Bloklaması", availBefore.IsAvailable && availBefore.NightsCount == 4 && availBefore.DiscountPercent == 5 && !availAfter.IsAvailable, $"BeforeAvailable={availBefore.IsAvailable}, Total={availBefore.TotalPriceAzn} AZN, BookingId={createdBooking.Id}, OverlapBlocked={!availAfter.IsAvailable}");

    // 6. Live Guest Reviews & Rating Recalculation
    var revBeforeCount = repo.GetReviewsByVillaId("qbl-01").Count;
    var addedRev = repo.AddReview("qbl-01", new Bagevim.Api.Models.CreateReviewDto { Rating = 5, Comment = "Möhtəşəm dağ mənzərəsi və təmiz hovuz!" }, testUser);
    var revAfterCount = repo.GetReviewsByVillaId("qbl-01").Count;
    AssertTest("Test 08: Canlı Qonaq Rəyləri və Ulduz Reytinqi", revAfterCount == revBeforeCount + 1 && addedRev.Rating == 5, $"Reviews={revBeforeCount}->{revAfterCount}, VillaRating={repo.GetVillaById("qbl-01")?.Rating}");

    // 7. Favorites, Host Villa CRUD & Admin Toggle
    var favs = repo.ToggleFavoriteVilla(testUser.Id, "qbl-01");
    var newVilla = repo.AddVilla(new Bagevim.Api.Models.Villa
    {
        Title = "Qəbələ Test Chalet",
        Region = "Qəbələ",
        Price = 310,
        KupcaCode = "KUP-AZ-777888"
    }, testUser);
    var updatedVilla = repo.UpdateVilla(newVilla.Id, new Bagevim.Api.Models.Villa { Title = "Qəbələ Yenilənmiş Chalet", Price = 340 });
    var toggledVip = repo.ToggleVillaFeatured(newVilla.Id);
    var deletedOk = repo.DeleteVilla(newVilla.Id);
    AssertTest("Test 09: Favorit, Yeni Villa CRUD, VIP & Silmə", favs.Contains("qbl-01") && updatedVilla?.Price == 340 && toggledVip?.Featured == true && deletedOk, $"FavCount={favs.Count}, UpdatedPrice={updatedVilla?.Price}, VIP={toggledVip?.Featured}, Deleted={deletedOk}");

    Console.WriteLine($"==================================================================");
    Console.WriteLine($"[SUMMARY] C# BACKEND TESTS: {passed} PASSED, {failed} FAILED");
    Console.WriteLine($"==================================================================");
    if (failed > 0) Environment.Exit(1);
    return;
}

app.Run();
