using System.Security.Cryptography;
using System.Text.Json;
using Bagevim.Api.Models;
using Bagevim.Api.Services;

namespace Bagevim.Api.Data;

public class VillaRepository
{
    private readonly List<Villa> _villas;
    private readonly List<BookingRequest> _bookings = new();
    private readonly List<UserAccount> _users = new();
    private readonly List<VillaReview> _reviews = new();

    private readonly string _villasFilePath;
    private readonly string _bookingsFilePath;
    private readonly string _usersFilePath;
    private readonly string _reviewsFilePath;
    private readonly object _lock = new();

    public VillaRepository(IWebHostEnvironment env)
    {
        var dataDir = Path.Combine(env.ContentRootPath, "App_Data");
        Directory.CreateDirectory(dataDir);
        _villasFilePath = Path.Combine(dataDir, "villas.json");
        _bookingsFilePath = Path.Combine(dataDir, "bookings.json");
        _usersFilePath = Path.Combine(dataDir, "users.json");
        _reviewsFilePath = Path.Combine(dataDir, "reviews.json");

        var (seededUsers, seededVillas) = SampleDataSeeder.GenerateSeededUsersAndVillas();
        _villas = new List<Villa>();

        LoadFromDisk();
        EnsureSeededUsersBookingsAndReviews(seededUsers, seededVillas);
    }

    // =========================================================================
    // VILLAS & REGIONS
    // =========================================================================
    public IReadOnlyList<Villa> GetAllVillas(
        string? region = null,
        string? type = null,
        decimal? minPrice = null,
        decimal? maxPrice = null,
        bool? hasPool = null,
        bool? featured = null,
        string? search = null,
        string? hostId = null)
    {
        IEnumerable<Villa> query = _villas;

        if (!string.IsNullOrWhiteSpace(region) && region != "Bütün regionlar")
        {
            query = query.Where(v => v.Region.Equals(region, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(type) && type != "Bütün növlər")
        {
            query = query.Where(v => v.Type.Equals(type, StringComparison.OrdinalIgnoreCase));
        }

        if (minPrice.HasValue)
        {
            query = query.Where(v => v.Price >= minPrice.Value);
        }

        if (maxPrice.HasValue)
        {
            query = query.Where(v => v.Price <= maxPrice.Value);
        }

        if (hasPool.HasValue && hasPool.Value)
        {
            query = query.Where(v => v.HasPool);
        }

        if (featured.HasValue)
        {
            query = query.Where(v => v.Featured == featured.Value);
        }

        if (!string.IsNullOrWhiteSpace(hostId))
        {
            query = query.Where(v => v.HostId.Equals(hostId, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(v =>
                v.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                v.Location.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                v.Region.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                v.Zone.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                v.HostName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                v.Description.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        return query.ToList();
    }

    public Villa? GetVillaById(string id)
    {
        return _villas.FirstOrDefault(v => v.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
    }

    public Villa AddVilla(Villa villa, UserAccount? owner = null)
    {
        lock (_lock)
        {
            if (string.IsNullOrWhiteSpace(villa.Id))
            {
                villa.Id = $"vil-{_villas.Count + 1:D2}";
            }

            if (owner != null)
            {
                if (string.IsNullOrWhiteSpace(villa.HostId)) villa.HostId = owner.Id;
                if (string.IsNullOrWhiteSpace(villa.HostName)) villa.HostName = owner.FullName;
                if (string.IsNullOrWhiteSpace(villa.HostPhone)) villa.HostPhone = owner.PhoneFormatted;
                if (string.IsNullOrWhiteSpace(villa.HostEmail)) villa.HostEmail = owner.Email;
            }
            else
            {
                if (string.IsNullOrWhiteSpace(villa.HostId)) villa.HostId = "HST-01";
                if (string.IsNullOrWhiteSpace(villa.HostName)) villa.HostName = "Elşən Məmmədov";
                if (string.IsNullOrWhiteSpace(villa.HostPhone)) villa.HostPhone = "+994 (50) 211-45-01";
            }

            if (villa.Rating <= 0) villa.Rating = 4.95;
            if (villa.ReviewsCount <= 0) villa.ReviewsCount = 10;

            if (!string.IsNullOrWhiteSpace(villa.KupcaCode) &&
                AzerbaijaniKupcaValidator.TryNormalize(villa.KupcaCode, out var normalizedKupca, out _))
            {
                villa.KupcaCode = normalizedKupca;
                villa.IsKupcaVerified = true;
                villa.KupcaStatus = "Verified";
                villa.KupcaVerifiedAtUtc = DateTime.UtcNow;
            }
            else if (string.IsNullOrWhiteSpace(villa.KupcaCode))
            {
                villa.KupcaCode = $"KUP-AZ-{104500 + _villas.Count + 1}";
                villa.IsKupcaVerified = true;
                villa.KupcaStatus = "Verified";
                villa.KupcaVerifiedAtUtc = DateTime.UtcNow;
            }

            _villas.Insert(0, villa);
            SaveVillasToDisk();
            return villa;
        }
    }

    public KupcaCheckResultDto CheckKupcaRegistry(string? rawKupcaCode)
    {
        if (!AzerbaijaniKupcaValidator.TryNormalize(rawKupcaCode, out var normalizedCode, out var errorMsg))
        {
            return new KupcaCheckResultDto
            {
                Found = false,
                IsValidFormat = false,
                NormalizedKupcaCode = (rawKupcaCode ?? string.Empty).Trim().ToUpperInvariant(),
                Status = "InvalidFormat",
                Message = errorMsg ?? "Kupça kodu düzgün formatda deyil."
            };
        }

        lock (_lock)
        {
            var digitsOnly = new string(normalizedCode.Where(char.IsDigit).ToArray());
            var matchedVilla = _villas.FirstOrDefault(v =>
                v.KupcaCode.Equals(normalizedCode, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(digitsOnly) && digitsOnly.Length >= 6 &&
                 new string(v.KupcaCode.Where(char.IsDigit).ToArray()) == digitsOnly));

            if (matchedVilla != null)
            {
                return new KupcaCheckResultDto
                {
                    Found = true,
                    IsValidFormat = true,
                    NormalizedKupcaCode = matchedVilla.KupcaCode,
                    Status = matchedVilla.IsKupcaVerified ? "Verified" : matchedVilla.KupcaStatus,
                    VillaId = matchedVilla.Id,
                    VillaTitle = matchedVilla.Title,
                    Region = matchedVilla.Region,
                    HostId = matchedVilla.HostId,
                    HostName = matchedVilla.HostName,
                    HostPhone = matchedVilla.HostPhone,
                    VerifiedAtUtc = matchedVilla.KupcaVerifiedAtUtc,
                    Message = $"Təsdiqləndi! Bu Kupça ({matchedVilla.KupcaCode}) bagevim.az reyestrində qeydiyyatdadır və rəsmi olaraq '{matchedVilla.HostName}' adına '{matchedVilla.Title}' mülkünə bağlıdır."
                };
            }

            return new KupcaCheckResultDto
            {
                Found = false,
                IsValidFormat = true,
                NormalizedKupcaCode = normalizedCode,
                Status = "AvailableForRegistration",
                Message = $"Bu Kupça kodu ({normalizedCode}) reyestrdə boşdur və yeni bağ evi elanı üçün qeydiyyata alına bilər."
            };
        }
    }

    public KupcaCheckResultDto AssignAndVerifyVillaKupca(string villaId, string rawKupcaCode, UserAccount? actor = null)
    {
        if (!AzerbaijaniKupcaValidator.TryNormalize(rawKupcaCode, out var normalizedCode, out var errorMsg))
        {
            return new KupcaCheckResultDto
            {
                Found = false,
                IsValidFormat = false,
                NormalizedKupcaCode = (rawKupcaCode ?? string.Empty).Trim().ToUpperInvariant(),
                Status = "InvalidFormat",
                Message = errorMsg ?? "Kupça kodu düzgün formatda deyil."
            };
        }

        lock (_lock)
        {
            var villa = GetVillaById(villaId);
            if (villa == null)
            {
                return new KupcaCheckResultDto
                {
                    Found = false,
                    IsValidFormat = true,
                    NormalizedKupcaCode = normalizedCode,
                    Status = "VillaNotFound",
                    Message = "Göstərilən bağ evi tapılmadı."
                };
            }

            var conflict = _villas.FirstOrDefault(v =>
                !v.Id.Equals(villa.Id, StringComparison.OrdinalIgnoreCase) &&
                v.KupcaCode.Equals(normalizedCode, StringComparison.OrdinalIgnoreCase));

            if (conflict != null)
            {
                return new KupcaCheckResultDto
                {
                    Found = true,
                    IsValidFormat = true,
                    NormalizedKupcaCode = normalizedCode,
                    Status = "Conflict",
                    VillaId = conflict.Id,
                    VillaTitle = conflict.Title,
                    HostName = conflict.HostName,
                    Message = $"Bu Kupça kodu ({normalizedCode}) artıq başqa mülkə ('{conflict.Title}') təhkim olunub."
                };
            }

            villa.KupcaCode = normalizedCode;
            villa.IsKupcaVerified = true;
            villa.KupcaStatus = "Verified";
            villa.KupcaVerifiedAtUtc = DateTime.UtcNow;
            SaveVillasToDisk();

            return new KupcaCheckResultDto
            {
                Found = true,
                IsValidFormat = true,
                NormalizedKupcaCode = villa.KupcaCode,
                Status = "Verified",
                VillaId = villa.Id,
                VillaTitle = villa.Title,
                Region = villa.Region,
                HostId = villa.HostId,
                HostName = villa.HostName,
                HostPhone = villa.HostPhone,
                VerifiedAtUtc = villa.KupcaVerifiedAtUtc,
                Message = $"Kupça ({villa.KupcaCode}) uğurla təsdiqləndi və '{villa.Title}' mülkü rəsmi olaraq '{villa.HostName}' adına qeydə alındı!"
            };
        }
    }

    public Villa? UpdateVilla(string id, Villa updated)
    {
        lock (_lock)
        {
            var existing = GetVillaById(id);
            if (existing == null) return null;

            if (!string.IsNullOrWhiteSpace(updated.Title)) existing.Title = updated.Title.Trim();
            if (!string.IsNullOrWhiteSpace(updated.Region)) existing.Region = updated.Region.Trim();
            if (!string.IsNullOrWhiteSpace(updated.Location)) existing.Location = updated.Location.Trim();
            if (!string.IsNullOrWhiteSpace(updated.Zone)) existing.Zone = updated.Zone.Trim();
            if (!string.IsNullOrWhiteSpace(updated.Type)) existing.Type = updated.Type.Trim();
            if (updated.Price > 0) existing.Price = updated.Price;
            if (!string.IsNullOrWhiteSpace(updated.Period)) existing.Period = updated.Period.Trim();
            if (updated.Bedrooms > 0) existing.Bedrooms = updated.Bedrooms;
            if (updated.Bathrooms > 0) existing.Bathrooms = updated.Bathrooms;
            if (updated.Capacity > 0) existing.Capacity = updated.Capacity;
            if (updated.LandArea > 0) existing.LandArea = updated.LandArea;
            if (updated.HouseArea > 0) existing.HouseArea = updated.HouseArea;
            if (!string.IsNullOrWhiteSpace(updated.ImageUrl)) existing.ImageUrl = updated.ImageUrl.Trim();
            if (!string.IsNullOrWhiteSpace(updated.Description)) existing.Description = updated.Description.Trim();
            if (!string.IsNullOrWhiteSpace(updated.HostName)) existing.HostName = updated.HostName.Trim();
            if (!string.IsNullOrWhiteSpace(updated.HostPhone)) existing.HostPhone = updated.HostPhone.Trim();
            if (!string.IsNullOrWhiteSpace(updated.KupcaCode) &&
                AzerbaijaniKupcaValidator.TryNormalize(updated.KupcaCode, out var normKupca, out _))
            {
                existing.KupcaCode = normKupca;
                existing.IsKupcaVerified = true;
            }

            SaveVillasToDisk();
            return existing;
        }
    }

    public bool DeleteVilla(string id)
    {
        lock (_lock)
        {
            var existing = GetVillaById(id);
            if (existing == null) return false;
            var removed = _villas.Remove(existing);
            if (removed) SaveVillasToDisk();
            return removed;
        }
    }

    public Villa? ToggleVillaFeatured(string id)
    {
        lock (_lock)
        {
            var existing = GetVillaById(id);
            if (existing == null) return null;
            existing.Featured = !existing.Featured;
            SaveVillasToDisk();
            return existing;
        }
    }

    public Villa? ToggleVillaApproval(string id)
    {
        lock (_lock)
        {
            var existing = GetVillaById(id);
            if (existing == null) return null;
            existing.IsApproved = !existing.IsApproved;
            SaveVillasToDisk();
            return existing;
        }
    }

    public IReadOnlyList<Villa> GetVillasForHost(UserAccount user)
    {
        lock (_lock)
        {
            if (user.Role.Equals("Admin", StringComparison.OrdinalIgnoreCase))
            {
                return _villas.ToList();
            }

            return _villas
                .Where(v =>
                    v.HostId.Equals(user.Id, StringComparison.OrdinalIgnoreCase) ||
                    v.HostEmail.Equals(user.Email, StringComparison.OrdinalIgnoreCase) ||
                    v.HostName.Equals(user.FullName, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
    }

    public IReadOnlyList<RegionSummary> GetRegions()
    {
        var regions = new List<RegionSummary>
        {
            new()
            {
                Name = "Qəbələ",
                QueryRegion = "Qəbələ",
                Title = "Tufandağ və Nohurgöl Dağ Villaları",
                Highlights = "Sıx şam meşəsi, dağ çayı və isidilən hovuzlar",
                ClimateNote = "Sərin dağ havası və qış/yay kurortu",
                Badge = "Dağ Kurortu"
            },
            new()
            {
                Name = "Quba",
                QueryRegion = "Quba",
                Title = "Qəçrəş Meşəsi və Qudyalçay Sahili",
                Highlights = "Qəçrəş çaykənarı kottecləri, fıstıq bağları və sərinlik",
                ClimateNote = "Yüksək dağ və meşə mikroklimatı",
                Badge = "Meşəlik & Çay"
            },
            new()
            {
                Name = "Bakı (Abşeron)",
                QueryRegion = "Bakı",
                Title = "Mərdəkan və Bilgəh Sahil Rezidensiyaları",
                Highlights = "Xəzər sahili 1-ci xətt, Sea Breeze və infinity hovuzlar",
                ClimateNote = "Yumşaq dəniz mehi və yay bağ mədəniyyəti",
                Badge = "Dəniz Sahili"
            },
            new()
            {
                Name = "Naxçıvan",
                QueryRegion = "Naxçıvan",
                Title = "Batabat və Ordubad Daş Kottecləri",
                Highlights = "Batabat gölü panoraması, alp çəmənlikləri və bulaq hovuzu",
                ClimateNote = "Təmiz yüksək dağ havası və müalicəvi iqlim",
                Badge = "Batabat Yaylağı"
            },
            new()
            {
                Name = "Gəncə & Göygöl",
                QueryRegion = "Gəncə",
                Title = "Hacıkənd və Göygöl Dağ Ətəyi Bağları",
                Highlights = "Hacıkənd şamlıqları, Göygöl Milli Parkı ətrafı kotteclər",
                ClimateNote = "Kəpəz dağı ətəyi sərin hava",
                Badge = "Milli Park Ətəyi"
            },
            new()
            {
                Name = "İsmayıllı & Şəki",
                QueryRegion = "İsmayıllı",
                Title = "Lahıc və Kiş Kəndi Dağ Evləri",
                Highlights = "Tarixi daş memarlıq, Qaranohur gölü və qoz-şabalıd bağları",
                ClimateNote = "Böyük Qafqaz silsiləsi yamacları",
                Badge = "Tarix & Təbiət"
            }
        };

        foreach (var r in regions)
        {
            r.VillaCount = _villas.Count(v => v.Region.Equals(r.QueryRegion, StringComparison.OrdinalIgnoreCase));
        }

        return regions;
    }

    // =========================================================================
    // HOSTS (30 SAHİBKAR) & CUSTOMERS (30 MÜŞTƏRİ)
    // =========================================================================
    public IReadOnlyList<HostPortfolioDto> GetAllHostsWithVillas()
    {
        lock (_lock)
        {
            var hosts = _users
                .Where(u => u.Role.Equals("Host", StringComparison.OrdinalIgnoreCase))
                .ToList();

            return hosts.Select(h =>
            {
                var ownedVillas = _villas
                    .Where(v => v.HostId.Equals(h.Id, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                return new HostPortfolioDto
                {
                    Id = h.Id,
                    FullName = h.FullName,
                    Email = h.Email,
                    Phone = h.PhoneNormalized,
                    PhoneFormatted = h.PhoneFormatted,
                    VillasCount = ownedVillas.Count,
                    VerifiedKupcaCount = ownedVillas.Count(v => v.IsKupcaVerified),
                    Villas = ownedVillas
                };
            }).ToList();
        }
    }

    public HostPortfolioDto? GetHostPortfolioById(string hostId)
    {
        return GetAllHostsWithVillas()
            .FirstOrDefault(h => h.Id.Equals(hostId, StringComparison.OrdinalIgnoreCase));
    }

    public IReadOnlyList<UserProfileDto> GetAllCustomers()
    {
        lock (_lock)
        {
            return _users
                .Where(u => u.Role.Equals("Customer", StringComparison.OrdinalIgnoreCase))
                .Select(ToUserProfileDto)
                .ToList();
        }
    }

    // =========================================================================
    // USERS, AUTHENTICATION & EMAIL OTP VERIFICATION
    // =========================================================================
    public UserAccount? GetUserById(string id)
    {
        lock (_lock)
        {
            return _users.FirstOrDefault(u => u.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        }
    }

    public UserAccount? GetUserByEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var clean = email.Trim();
        lock (_lock)
        {
            return _users.FirstOrDefault(u => u.Email.Equals(clean, StringComparison.OrdinalIgnoreCase));
        }
    }

    public UserAccount? GetUserByPhone(string normalizedPhone)
    {
        if (string.IsNullOrWhiteSpace(normalizedPhone)) return null;
        lock (_lock)
        {
            return _users.FirstOrDefault(u => u.PhoneNormalized.Equals(normalizedPhone, StringComparison.OrdinalIgnoreCase));
        }
    }

    public IReadOnlyList<UserAccount> GetAllUsers()
    {
        lock (_lock)
        {
            return _users.ToList();
        }
    }

    public static string GenerateSixDigitOtpCode()
    {
        var number = RandomNumberGenerator.GetInt32(100000, 1000000);
        return number.ToString("D6");
    }

    public UserAccount CreateUser(string fullName, string email, string normalizedPhone, string formattedPhone, string password, string role = "Customer")
    {
        lock (_lock)
        {
            var (hash, salt) = JwtTokenService.HashPassword(password);
            var otpCode = GenerateSixDigitOtpCode();
            var normalizedRole = role.Equals("Host", StringComparison.OrdinalIgnoreCase) ? "Host" : "Customer";
            var idPrefix = normalizedRole == "Host" ? "HST" : "USR";

            var user = new UserAccount
            {
                Id = $"{idPrefix}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                FullName = fullName.Trim(),
                Email = email.Trim().ToLowerInvariant(),
                PhoneNormalized = normalizedPhone,
                PhoneFormatted = formattedPhone,
                PasswordHash = hash,
                PasswordSalt = salt,
                Role = normalizedRole,
                IsEmailVerified = false,
                EmailVerificationCode = otpCode,
                EmailVerificationExpiresAtUtc = DateTime.UtcNow.AddMinutes(15),
                CreatedAtUtc = DateTime.UtcNow,
                LastLoginAtUtc = DateTime.UtcNow
            };

            _users.Add(user);
            SaveUsersToDisk();
            return user;
        }
    }

    public void UpdateUser(UserAccount user)
    {
        lock (_lock)
        {
            SaveUsersToDisk();
        }
    }

    public List<string> ToggleFavoriteVilla(string userId, string villaId)
    {
        lock (_lock)
        {
            var user = _users.FirstOrDefault(u => u.Id.Equals(userId, StringComparison.OrdinalIgnoreCase));
            if (user == null) return new List<string>();

            var existing = user.FavoriteVillaIds.FirstOrDefault(id => id.Equals(villaId, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                user.FavoriteVillaIds.Remove(existing);
            }
            else
            {
                user.FavoriteVillaIds.Add(villaId);
            }

            SaveUsersToDisk();
            return user.FavoriteVillaIds.ToList();
        }
    }

    public static UserProfileDto ToUserProfileDto(UserAccount user) => new()
    {
        Id = user.Id,
        FullName = user.FullName,
        Email = user.Email,
        Phone = user.PhoneNormalized,
        PhoneFormatted = user.PhoneFormatted,
        Role = user.Role,
        IsEmailVerified = user.IsEmailVerified,
        FavoriteVillaIds = user.FavoriteVillaIds.ToList(),
        CreatedAtUtc = user.CreatedAtUtc
    };

    // =========================================================================
    // BOOKINGS & INTERACTIVE AVAILABILITY CALENDAR / PRICE CALCULATOR
    // =========================================================================
    public List<BookedDateRangeDto> GetBookedDateRangesForVilla(string villaId)
    {
        lock (_lock)
        {
            return _bookings
                .Where(b =>
                    !string.IsNullOrWhiteSpace(b.VillaId) &&
                    b.VillaId.Equals(villaId, StringComparison.OrdinalIgnoreCase) &&
                    !b.Status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase))
                .Select(b => new BookedDateRangeDto
                {
                    BookingId = b.Id,
                    CheckInDate = b.CheckInDate,
                    CheckOutDate = string.IsNullOrWhiteSpace(b.CheckOutDate) ? b.CheckInDate : b.CheckOutDate!,
                    Status = b.Status
                })
                .ToList();
        }
    }

    public VillaAvailabilityResultDto CalculateAvailabilityAndPrice(string villaId, string? checkInStr, string? checkOutStr)
    {
        var villa = GetVillaById(villaId);
        var pricePerNight = villa?.Price ?? 250m;
        var bookedRanges = GetBookedDateRangesForVilla(villaId);

        var start = DateTime.UtcNow.Date.AddDays(1);
        var end = start.AddDays(2);

        if (!string.IsNullOrWhiteSpace(checkInStr) && DateTime.TryParse(checkInStr, out var parsedIn))
        {
            start = parsedIn.Date;
        }

        if (!string.IsNullOrWhiteSpace(checkOutStr) && DateTime.TryParse(checkOutStr, out var parsedOut) && parsedOut.Date > start)
        {
            end = parsedOut.Date;
        }
        else
        {
            end = start.AddDays(1);
        }

        var nights = Math.Max(1, (int)(end - start).TotalDays);
        var weekendPricePerNight = Math.Round(pricePerNight * 1.15m, 0);
        var weekdayNights = 0;
        var weekendNights = 0;

        for (var i = 0; i < nights; i++)
        {
            var day = start.AddDays(i).DayOfWeek;
            if (day is DayOfWeek.Friday or DayOfWeek.Saturday)
            {
                weekendNights++;
            }
            else
            {
                weekdayNights++;
            }
        }

        var weekendSurcharge = weekendNights * (weekendPricePerNight - pricePerNight);
        var subtotal = (weekdayNights * pricePerNight) + (weekendNights * weekendPricePerNight);
        var discountPercent = nights >= 7 ? 10m : (nights >= 3 ? 5m : 0m);
        var discountAzn = Math.Round(subtotal * (discountPercent / 100m), 2);
        var total = subtotal - discountAzn;
        var deposit20 = Math.Round(total * 0.20m, 2);

        var isAvailable = true;
        foreach (var range in bookedRanges)
        {
            if (DateTime.TryParse(range.CheckInDate, out var bStart))
            {
                var bEnd = DateTime.TryParse(range.CheckOutDate, out var parsedBEnd) && parsedBEnd > bStart
                    ? parsedBEnd.Date
                    : bStart.Date.AddDays(1);

                // Overlap check: [start, end) intersects [bStart, bEnd)
                if (start < bEnd && end > bStart.Date)
                {
                    isAvailable = false;
                    break;
                }
            }
        }

        return new VillaAvailabilityResultDto
        {
            VillaId = villaId,
            IsAvailable = isAvailable,
            CheckInDate = start.ToString("yyyy-MM-dd"),
            CheckOutDate = end.ToString("yyyy-MM-dd"),
            NightsCount = nights,
            WeekdayNightsCount = weekdayNights,
            WeekendNightsCount = weekendNights,
            PricePerNightAzn = pricePerNight,
            WeekendPricePerNightAzn = weekendPricePerNight,
            WeekendSurchargeAzn = weekendSurcharge,
            SubtotalAzn = subtotal,
            DiscountPercent = discountPercent,
            DiscountAzn = discountAzn,
            TotalPriceAzn = total,
            Deposit20PercentAzn = deposit20,
            BookedRanges = bookedRanges,
            Message = isAvailable
                ? $"{nights} gecə ({weekdayNights} həftəiçi, {weekendNights} həftəsonu) üçün mülk boşdur. Ümumi məbləğ: {total} ₼ (20% ilkin beh: {deposit20} ₼)."
                : "Seçilmiş tarixlərdə bu bağ evi artıq bron edilib. Zəhmət olmasa başqa tarix seçin."
        };
    }

    public BookingRequest CreateBooking(CreateBookingDto dto, string normalizedPhone, string formattedPhone, UserAccount? currentUser = null)
    {
        lock (_lock)
        {
            var villa = !string.IsNullOrWhiteSpace(dto.VillaId) ? GetVillaById(dto.VillaId) : null;
            var calc = !string.IsNullOrWhiteSpace(villa?.Id)
                ? CalculateAvailabilityAndPrice(villa.Id, dto.CheckInDate, dto.CheckOutDate)
                : null;

            var booking = new BookingRequest
            {
                Id = $"BRN-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                UserId = currentUser?.Id,
                UserEmail = currentUser?.Email ?? dto.CustomerEmail?.Trim(),
                VillaId = villa?.Id ?? dto.VillaId,
                VillaTitle = villa?.Title ?? dto.VillaTitle,
                HostId = villa?.HostId,
                HostName = villa?.HostName,
                Region = string.IsNullOrWhiteSpace(dto.Region) ? (villa?.Region ?? "Qəbələ") : dto.Region.Trim(),
                CheckInDate = string.IsNullOrWhiteSpace(dto.CheckInDate) ? DateTime.UtcNow.AddDays(2).ToString("yyyy-MM-dd") : dto.CheckInDate.Trim(),
                CheckOutDate = !string.IsNullOrWhiteSpace(dto.CheckOutDate) ? dto.CheckOutDate.Trim() : calc?.CheckOutDate,
                Guests = string.IsNullOrWhiteSpace(dto.Guests) ? "4-6 nəfər" : dto.Guests.Trim(),
                CustomerName = dto.CustomerName.Trim(),
                CustomerPhone = normalizedPhone,
                CustomerPhoneFormatted = formattedPhone,
                Notes = dto.Notes?.Trim(),
                NightsCount = calc?.NightsCount ?? 1,
                DiscountAzn = calc?.DiscountAzn ?? 0m,
                TotalPriceAzn = calc?.TotalPriceAzn ?? villa?.Price,
                DepositAmountAzn = calc?.Deposit20PercentAzn ?? (villa != null ? Math.Round(villa.Price * 0.20m, 2) : null),
                PaymentMethod = string.IsNullOrWhiteSpace(dto.PaymentMethod) ? "Deposit20Card" : dto.PaymentMethod.Trim(),
                CreatedAtUtc = DateTime.UtcNow,
                Status = "Confirmed"
            };

            _bookings.Insert(0, booking);
            SaveBookingsToDisk();
            return booking;
        }
    }

    public IReadOnlyList<BookingRequest> GetAllBookings()
    {
        lock (_lock)
        {
            return _bookings.ToList();
        }
    }

    public IReadOnlyList<BookingRequest> GetBookingsForUser(UserAccount user)
    {
        lock (_lock)
        {
            return _bookings
                .Where(b =>
                    (!string.IsNullOrWhiteSpace(b.UserId) && b.UserId.Equals(user.Id, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrWhiteSpace(b.HostId) && b.HostId.Equals(user.Id, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrWhiteSpace(b.CustomerPhone) && b.CustomerPhone.Equals(user.PhoneNormalized, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrWhiteSpace(b.UserEmail) && b.UserEmail.Equals(user.Email, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }
    }

    public IReadOnlyList<BookingRequest> GetBookingsForHost(UserAccount host)
    {
        lock (_lock)
        {
            var hostVillaIds = _villas
                .Where(v => v.HostId.Equals(host.Id, StringComparison.OrdinalIgnoreCase))
                .Select(v => v.Id)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            return _bookings
                .Where(b =>
                    (!string.IsNullOrWhiteSpace(b.HostId) && b.HostId.Equals(host.Id, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrWhiteSpace(b.VillaId) && hostVillaIds.Contains(b.VillaId)))
                .ToList();
        }
    }

    public BookingRequest? UpdateBookingStatus(string bookingId, string status)
    {
        lock (_lock)
        {
            var booking = _bookings.FirstOrDefault(b => b.Id.Equals(bookingId, StringComparison.OrdinalIgnoreCase));
            if (booking == null) return null;
            booking.Status = status;
            SaveBookingsToDisk();
            return booking;
        }
    }

    // =========================================================================
    // REVIEWS
    // =========================================================================
    public IReadOnlyList<VillaReview> GetReviewsByVillaId(string villaId)
    {
        lock (_lock)
        {
            return _reviews
                .Where(r => r.VillaId.Equals(villaId, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(r => r.CreatedAtUtc)
                .ToList();
        }
    }

    public VillaReview AddReview(string villaId, CreateReviewDto dto, UserAccount? user)
    {
        lock (_lock)
        {
            var rating = Math.Clamp(dto.Rating, 1, 5);
            var author = !string.IsNullOrWhiteSpace(user?.FullName)
                ? user.FullName
                : (!string.IsNullOrWhiteSpace(dto.AuthorName) ? dto.AuthorName.Trim() : "Qonaq");

            var review = new VillaReview
            {
                Id = $"REV-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                VillaId = villaId,
                UserId = user?.Id,
                AuthorName = author,
                Rating = rating,
                Comment = dto.Comment.Trim(),
                CreatedAtUtc = DateTime.UtcNow
            };

            _reviews.Insert(0, review);

            var villa = GetVillaById(villaId);
            if (villa != null)
            {
                villa.ReviewsCount += 1;
                villa.Rating = Math.Round(((villa.Rating * (villa.ReviewsCount - 1)) + rating) / villa.ReviewsCount, 2);
                SaveVillasToDisk();
            }

            SaveReviewsToDisk();
            return review;
        }
    }

    // =========================================================================
    // PERSISTENCE & SEEDING
    // =========================================================================
    private void LoadFromDisk()
    {
        try
        {
            if (File.Exists(_villasFilePath))
            {
                var loaded = JsonSerializer.Deserialize<List<Villa>>(File.ReadAllText(_villasFilePath));
                if (loaded != null && loaded.Count > 0) _villas.AddRange(loaded);
            }
        }
        catch { }

        try
        {
            if (File.Exists(_bookingsFilePath))
            {
                var loaded = JsonSerializer.Deserialize<List<BookingRequest>>(File.ReadAllText(_bookingsFilePath));
                if (loaded != null) _bookings.AddRange(loaded);
            }
        }
        catch { }

        try
        {
            if (File.Exists(_usersFilePath))
            {
                var loaded = JsonSerializer.Deserialize<List<UserAccount>>(File.ReadAllText(_usersFilePath));
                if (loaded != null) _users.AddRange(loaded);
            }
        }
        catch { }

        try
        {
            if (File.Exists(_reviewsFilePath))
            {
                var loaded = JsonSerializer.Deserialize<List<VillaReview>>(File.ReadAllText(_reviewsFilePath));
                if (loaded != null) _reviews.AddRange(loaded);
            }
        }
        catch { }
    }

    private void EnsureSeededUsersBookingsAndReviews(List<UserAccount> seededUsers, List<Villa> seededVillas)
    {
        lock (_lock)
        {
            var addedVilla = false;
            foreach (var sv in seededVillas)
            {
                if (!_villas.Any(v => v.Id.Equals(sv.Id, StringComparison.OrdinalIgnoreCase)))
                {
                    _villas.Add(sv);
                    addedVilla = true;
                }
            }
            if (addedVilla)
            {
                SaveVillasToDisk();
            }

            var addedUser = false;
            foreach (var su in seededUsers)
            {
                if (!_users.Any(u => u.Id.Equals(su.Id, StringComparison.OrdinalIgnoreCase) ||
                                     u.Email.Equals(su.Email, StringComparison.OrdinalIgnoreCase)))
                {
                    _users.Add(su);
                    addedUser = true;
                }
            }

            if (addedUser)
            {
                SaveUsersToDisk();
            }

            if (_bookings.Count == 0)
            {
                _bookings.AddRange(
                [
                    new BookingRequest
                    {
                        Id = "BRN-104201",
                        UserId = "CST-01",
                        UserEmail = "aysel.mammadli@mail.az",
                        VillaId = "qbl-01",
                        VillaTitle = "Qəbələ Tufandağ Chalet & Spa Villa",
                        HostId = "HST-01",
                        HostName = "Elşən Məmmədov",
                        Region = "Qəbələ",
                        CheckInDate = DateTime.UtcNow.AddDays(5).ToString("yyyy-MM-dd"),
                        CheckOutDate = DateTime.UtcNow.AddDays(8).ToString("yyyy-MM-dd"),
                        Guests = "4-6 nəfər",
                        CustomerName = "Aysel Məmmədli",
                        CustomerPhone = "+994503116001",
                        CustomerPhoneFormatted = "+994 (50) 311-60-01",
                        NightsCount = 3,
                        DiscountAzn = 52.5m,
                        TotalPriceAzn = 997.5m,
                        DepositAmountAzn = 199.5m,
                        PaymentMethod = "Deposit20Card",
                        CreatedAtUtc = DateTime.UtcNow.AddDays(-2),
                        Status = "Confirmed"
                    },
                    new BookingRequest
                    {
                        Id = "BRN-104202",
                        UserId = "CST-02",
                        UserEmail = "nargiz.aliyeva@mail.az",
                        VillaId = "bak-03",
                        VillaTitle = "Mərdəkan Infinity Oasis Villa",
                        HostId = "HST-03",
                        HostName = "Rəşad Həsənov",
                        Region = "Bakı",
                        CheckInDate = DateTime.UtcNow.AddDays(10).ToString("yyyy-MM-dd"),
                        CheckOutDate = DateTime.UtcNow.AddDays(14).ToString("yyyy-MM-dd"),
                        Guests = "7-10 nəfər",
                        CustomerName = "Nərgiz Əliyeva",
                        CustomerPhone = "+994553126002",
                        CustomerPhoneFormatted = "+994 (55) 312-60-02",
                        NightsCount = 4,
                        DiscountAzn = 90m,
                        TotalPriceAzn = 1710m,
                        DepositAmountAzn = 342m,
                        PaymentMethod = "Deposit20Card",
                        CreatedAtUtc = DateTime.UtcNow.AddDays(-1),
                        Status = "Confirmed"
                    },
                    new BookingRequest
                    {
                        Id = "BRN-104203",
                        UserId = "CST-11",
                        UserEmail = "rovshan.nasibov@mail.az",
                        VillaId = "qub-02",
                        VillaTitle = "Quba Qəçrəş Forest River Residence",
                        HostId = "HST-02",
                        HostName = "Vüqar Əliyev",
                        Region = "Quba",
                        CheckInDate = DateTime.UtcNow.AddDays(7).ToString("yyyy-MM-dd"),
                        CheckOutDate = DateTime.UtcNow.AddDays(9).ToString("yyyy-MM-dd"),
                        Guests = "4-6 nəfər",
                        CustomerName = "Rövşən Nəsibov",
                        CustomerPhone = "+994503216011",
                        CustomerPhoneFormatted = "+994 (50) 321-60-11",
                        NightsCount = 2,
                        DiscountAzn = 0m,
                        TotalPriceAzn = 640m,
                        DepositAmountAzn = 128m,
                        PaymentMethod = "OnSiteCash",
                        CreatedAtUtc = DateTime.UtcNow.AddHours(-12),
                        Status = "Confirmed"
                    }
                ]);
                SaveBookingsToDisk();
            }

            if (_reviews.Count == 0)
            {
                var sampleComments = new[]
                {
                    "Ailəvi istirahət üçün mükəmməl seçim idi. İsidilən hovuz, təmizlik və mənzərə şəkildəkindən də gözəldir.",
                    "Ev sahibi çox qonaqpərvər və diqqətcildir. Kupçalı və rəsmi təsdiqlənmiş mülk olduğu üçün tam güvənlə qaldıq.",
                    "Həftəsonu dostlarla qaldıq, manqal zonası, hovuzun istiliyi və otaqların səliqəsi 5 ulduza layiqdir."
                };

                var reviewIndex = 100;
                foreach (var v in _villas)
                {
                    reviewIndex++;
                    _reviews.Add(new VillaReview
                    {
                        Id = $"REV-{reviewIndex}",
                        VillaId = v.Id,
                        UserId = "CST-01",
                        AuthorName = "Aysel Məmmədli",
                        Rating = 5,
                        Comment = $"{v.Region} bölgəsindəki \"{v.Title}\" çox xoşumuza gəldi. Sahibkar {v.HostName} hər bir şəraiti yüksək səviyyədə təşkil edib.",
                        CreatedAtUtc = DateTime.UtcNow.AddDays(-(reviewIndex % 14) - 1)
                    });

                    reviewIndex++;
                    _reviews.Add(new VillaReview
                    {
                        Id = $"REV-{reviewIndex}",
                        VillaId = v.Id,
                        UserId = "CST-11",
                        AuthorName = "Rövşən Nəsibov",
                        Rating = 5,
                        Comment = sampleComments[reviewIndex % sampleComments.Length],
                        CreatedAtUtc = DateTime.UtcNow.AddDays(-(reviewIndex % 9) - 1)
                    });
                }

                SaveReviewsToDisk();
            }
        }
    }

    private void SaveVillasToDisk()
    {
        try
        {
            var json = JsonSerializer.Serialize(_villas, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_villasFilePath, json);
        }
        catch { }
    }

    private void SaveBookingsToDisk()
    {
        try
        {
            var json = JsonSerializer.Serialize(_bookings, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_bookingsFilePath, json);
        }
        catch { }
    }

    private void SaveUsersToDisk()
    {
        try
        {
            var json = JsonSerializer.Serialize(_users, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_usersFilePath, json);
        }
        catch { }
    }

    private void SaveReviewsToDisk()
    {
        try
        {
            var json = JsonSerializer.Serialize(_reviews, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_reviewsFilePath, json);
        }
        catch { }
    }
}
