namespace Bagevim.Api.Models;

public class Villa
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;
    public string Region { get; set; } = string.Empty; // 'Bakı' | 'Quba' | 'Qəbələ' | 'Naxçıvan' | 'Gəncə' | 'İsmayıllı' | 'Şəki'
    public string Zone { get; set; } = string.Empty;
    public string Type { get; set; } = "Günlük"; // 'Günlük' | 'Aylıq' | 'Satış'
    public decimal Price { get; set; }
    public string Period { get; set; } = "gün"; // 'gün' | 'ay' | 'satış'
    public int Bedrooms { get; set; }
    public int Bathrooms { get; set; }
    public double LandArea { get; set; } // sot
    public double HouseArea { get; set; } // kv.m
    public int Capacity { get; set; } // nəfər
    public double Rating { get; set; } = 4.95;
    public int ReviewsCount { get; set; } = 12;
    public bool Featured { get; set; }
    public bool IsApproved { get; set; } = true;
    public bool HasPool { get; set; }
    public string PoolType { get; set; } = "İsidilən filtirlənmiş";
    public bool HasSauna { get; set; }
    public bool HasBilliards { get; set; }
    public string ViewType { get; set; } = "Dağ & Meşə";
    public string? Badge { get; set; }
    public string ImageUrl { get; set; } = string.Empty;
    public List<string> GalleryUrls { get; set; } = new();
    public List<string> Tags { get; set; } = new();
    public string Description { get; set; } = string.Empty;

    // Owner / Host (Sahibkar) Information
    public string HostId { get; set; } = string.Empty;
    public string HostName { get; set; } = string.Empty;
    public string HostPhone { get; set; } = string.Empty;
    public string HostEmail { get; set; } = string.Empty;

    // Official Property Deed (Kupça / Çıxarış) Verification
    public string KupcaCode { get; set; } = string.Empty; // e.g., KUP-AZ-104501
    public bool IsKupcaVerified { get; set; } = true;
    public string KupcaStatus { get; set; } = "Verified"; // "Verified" | "Pending" | "Unregistered"
    public DateTime? KupcaVerifiedAtUtc { get; set; } = DateTime.UtcNow;

    // Aliases for frontend compatibility
    public string OwnerName
    {
        get => HostName;
        set { if (!string.IsNullOrWhiteSpace(value)) HostName = value; }
    }

    public string OwnerPhone
    {
        get => HostPhone;
        set { if (!string.IsNullOrWhiteSpace(value)) HostPhone = value; }
    }
}

public class VerifyKupcaRequestDto
{
    public string KupcaCode { get; set; } = string.Empty;
    public string? VillaId { get; set; }
}

public class KupcaCheckResultDto
{
    public bool Found { get; set; }
    public bool IsValidFormat { get; set; }
    public string NormalizedKupcaCode { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string? VillaId { get; set; }
    public string? VillaTitle { get; set; }
    public string? Region { get; set; }
    public string? HostId { get; set; }
    public string? HostName { get; set; }
    public string? HostPhone { get; set; }
    public DateTime? VerifiedAtUtc { get; set; }
}

public class HostPortfolioDto
{
    public string Id { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string PhoneFormatted { get; set; } = string.Empty;
    public int VillasCount { get; set; }
    public int VerifiedKupcaCount { get; set; }
    public List<Villa> Villas { get; set; } = new();
}

public class RegionSummary
{
    public string Name { get; set; } = string.Empty;
    public string QueryRegion { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Highlights { get; set; } = string.Empty;
    public string ClimateNote { get; set; } = string.Empty;
    public string Badge { get; set; } = string.Empty;
    public int VillaCount { get; set; }
}

public class BookingRequest
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
    public string? UserId { get; set; }
    public string? UserEmail { get; set; }
    public string? VillaId { get; set; }
    public string? VillaTitle { get; set; }
    public string? HostId { get; set; }
    public string? HostName { get; set; }
    public string Region { get; set; } = string.Empty;
    public string CheckInDate { get; set; } = string.Empty;
    public string? CheckOutDate { get; set; }
    public string Guests { get; set; } = string.Empty;
    public string CustomerName { get; set; } = string.Empty;
    public string CustomerPhone { get; set; } = string.Empty;
    public string CustomerPhoneFormatted { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public int NightsCount { get; set; } = 1;
    public decimal? DiscountAzn { get; set; }
    public decimal? TotalPriceAzn { get; set; }
    public decimal? DepositAmountAzn { get; set; }
    public string PaymentMethod { get; set; } = "OnSiteCash"; // "Deposit20Card" | "OnSiteCash"
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public string Status { get; set; } = "Confirmed"; // "Pending" | "Confirmed" | "Cancelled"
}

public class CreateBookingDto
{
    public string? VillaId { get; set; }
    public string? VillaTitle { get; set; }
    public string Region { get; set; } = "Qəbələ";
    public string CheckInDate { get; set; } = string.Empty;
    public string? CheckOutDate { get; set; }
    public string Guests { get; set; } = "4-6 nəfər";
    public string CustomerName { get; set; } = string.Empty;
    public string CustomerPhone { get; set; } = string.Empty;
    public string? CustomerEmail { get; set; }
    public string? Notes { get; set; }
    public string? PaymentMethod { get; set; }
}

public class VillaAvailabilityResultDto
{
    public string VillaId { get; set; } = string.Empty;
    public bool IsAvailable { get; set; } = true;
    public string CheckInDate { get; set; } = string.Empty;
    public string CheckOutDate { get; set; } = string.Empty;
    public int NightsCount { get; set; } = 1;
    public int WeekdayNightsCount { get; set; }
    public int WeekendNightsCount { get; set; }
    public decimal PricePerNightAzn { get; set; }
    public decimal WeekendPricePerNightAzn { get; set; }
    public decimal WeekendSurchargeAzn { get; set; }
    public decimal SubtotalAzn { get; set; }
    public decimal DiscountPercent { get; set; }
    public decimal DiscountAzn { get; set; }
    public decimal TotalPriceAzn { get; set; }
    public decimal Deposit20PercentAzn { get; set; }
    public string Message { get; set; } = string.Empty;
    public List<BookedDateRangeDto> BookedRanges { get; set; } = new();
}

public class BookedDateRangeDto
{
    public string BookingId { get; set; } = string.Empty;
    public string CheckInDate { get; set; } = string.Empty;
    public string CheckOutDate { get; set; } = string.Empty;
    public string Status { get; set; } = "Confirmed";
}

public class VillaReview
{
    public string Id { get; set; } = $"REV-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
    public string VillaId { get; set; } = string.Empty;
    public string? UserId { get; set; }
    public string AuthorName { get; set; } = string.Empty;
    public int Rating { get; set; } = 5; // 1 to 5
    public string Comment { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public class CreateReviewDto
{
    public int Rating { get; set; } = 5;
    public string Comment { get; set; } = string.Empty;
    public string? AuthorName { get; set; }
}

public class OutgoingEmailLog
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
    public string FromAddress { get; set; } = "bagevim.az1@gmail.com";
    public string FromName { get; set; } = "bagevim.az Rəsmi";
    public string ToAddress { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string VerificationCode { get; set; } = string.Empty;
    public string HtmlBody { get; set; } = string.Empty;
    public bool SentViaSmtp { get; set; }
    public string DeliveryMode { get; set; } = "SandboxQueue"; // "LiveSmtp" | "SandboxQueue"
    public DateTime SentAtUtc { get; set; } = DateTime.UtcNow;
}
