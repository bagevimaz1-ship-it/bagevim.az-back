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

                // Allow Vercel deployments (*.vercel.app), Render (*.onrender.com), and bagevim.az domains
                if (uri.Host.EndsWith(".vercel.app", StringComparison.OrdinalIgnoreCase) ||
                    uri.Host.EndsWith(".onrender.com", StringComparison.OrdinalIgnoreCase) ||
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
