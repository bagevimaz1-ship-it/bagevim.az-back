using Bagevim.Api.Data;
using Bagevim.Api.Models;
using Bagevim.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Bagevim.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class VillasController : ControllerBase
{
    private readonly VillaRepository _repository;
    private readonly JwtTokenService _jwtService;

    public VillasController(VillaRepository repository, JwtTokenService jwtService)
    {
        _repository = repository;
        _jwtService = jwtService;
    }

    [HttpGet]
    public ActionResult<IEnumerable<Villa>> GetVillas(
        [FromQuery] string? region = null,
        [FromQuery] string? type = null,
        [FromQuery] decimal? minPrice = null,
        [FromQuery] decimal? maxPrice = null,
        [FromQuery] bool? hasPool = null,
        [FromQuery] bool? featured = null,
        [FromQuery] string? search = null,
        [FromQuery] string? hostId = null)
    {
        var villas = _repository.GetAllVillas(region, type, minPrice, maxPrice, hasPool, featured, search, hostId);
        return Ok(villas);
    }

    [HttpGet("my")]
    public ActionResult<IEnumerable<Villa>> GetMyVillas()
    {
        var userId = _jwtService.ValidateTokenAndGetUserId(Request.Headers.Authorization.ToString());
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Unauthorized(new { message = "Elanlarınızı görmək üçün hesabınıza daxil olun." });
        }

        var user = _repository.GetUserById(userId);
        if (user == null)
        {
            return Unauthorized(new { message = "İstifadəçi tapılmadı." });
        }

        return Ok(_repository.GetVillasForHost(user));
    }

    /// <summary>
    /// Checks whether a Kupça (Çıxarış) code is registered on bagevim.az and which Host / Villa it belongs to.
    /// </summary>
    [HttpGet("kupca/check")]
    public ActionResult<KupcaCheckResultDto> CheckKupca([FromQuery] string? code)
    {
        var result = _repository.CheckKupcaRegistry(code);
        return Ok(result);
    }

    private UserAccount? GetAuthenticatedUser()
    {
        var userId = _jwtService.ValidateTokenAndGetUserId(Request.Headers.Authorization.ToString());
        return !string.IsNullOrWhiteSpace(userId) ? _repository.GetUserById(userId) : null;
    }

    private static bool IsAdminOrVillaOwner(UserAccount user, Villa villa)
    {
        if (user.Role.Equals("Admin", StringComparison.OrdinalIgnoreCase)) return true;
        if (!string.IsNullOrWhiteSpace(villa.HostId) && villa.HostId.Equals(user.Id, StringComparison.OrdinalIgnoreCase)) return true;
        if (!string.IsNullOrWhiteSpace(villa.HostEmail) && villa.HostEmail.Equals(user.Email, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static bool IsSafeUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return true;
        var trimmed = url.Trim();
        if (trimmed.StartsWith('/')) return !trimmed.StartsWith("//");
        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) &&
               (uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) ||
                uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Verifies and assigns a Kupça (Çıxarış) code to a specific villa so the platform knows it officially belongs to the Host.
    /// </summary>
    [HttpPost("{id}/verify-kupca")]
    public ActionResult<KupcaCheckResultDto> VerifyVillaKupca(string id, [FromBody] VerifyKupcaRequestDto dto)
    {
        var currentUser = GetAuthenticatedUser();
        if (currentUser == null)
        {
            return Unauthorized(new { message = "Kupça təsdiqi üçün hesabınıza daxil olun." });
        }

        var existingVilla = _repository.GetVillaById(id);
        if (existingVilla == null)
        {
            return NotFound(new { message = $"Villa tapılmadı (ID: {id})" });
        }

        if (!IsAdminOrVillaOwner(currentUser, existingVilla))
        {
            return StatusCode(403, new { message = "Yalnız evin sahibi və ya Admin Kupça təsdiqləyə bilər." });
        }

        var result = _repository.AssignAndVerifyVillaKupca(id, dto.KupcaCode, currentUser);
        if (!result.IsValidFormat || result.Status == "Conflict")
        {
            return BadRequest(result);
        }
        if (result.Status == "VillaNotFound")
        {
            return NotFound(result);
        }

        return Ok(result);
    }

    [HttpGet("{id}")]
    public ActionResult<Villa> GetVillaById(string id)
    {
        var villa = _repository.GetVillaById(id);
        if (villa is null)
        {
            return NotFound(new { message = $"Villa tapılmadı (ID: {id})" });
        }

        return Ok(villa);
    }

    [HttpPost]
    public ActionResult<Villa> CreateVilla([FromBody] Villa villa)
    {
        var currentUser = GetAuthenticatedUser();
        if (currentUser == null)
        {
            return Unauthorized(new { message = "Yeni elan əlavə etmək üçün hesabınıza daxil olun." });
        }

        if (!currentUser.Role.Equals("Host", StringComparison.OrdinalIgnoreCase) &&
            !currentUser.Role.Equals("Admin", StringComparison.OrdinalIgnoreCase))
        {
            return StatusCode(403, new { message = "Yeni elan yalnız Ev Sahibi (Host) və ya Admin tərəfindən əlavə edilə bilər." });
        }

        if (string.IsNullOrWhiteSpace(villa.Title) || string.IsNullOrWhiteSpace(villa.Region))
        {
            return BadRequest(new { message = "Başlıq (Title) və Bölgə (Region) mütləqdir." });
        }

        if (villa.Title.Length > 140 || (villa.Description?.Length ?? 0) > 3000 || (villa.Location?.Length ?? 0) > 200)
        {
            return BadRequest(new { message = "Elan sahələri icazə verilən uzunluq limitini aşır." });
        }

        if (villa.Price < 0 || villa.Price > 10_000_000)
        {
            return BadRequest(new { message = "Qiymət düzgün diapazonda olmalıdır." });
        }

        if (!IsSafeUrl(villa.ImageUrl) || (villa.GalleryUrls?.Any(u => !IsSafeUrl(u)) == true))
        {
            return BadRequest(new { message = "Şəkil ünvanı yalnız etibarlı https:// və ya http:// link olmalıdır." });
        }

        // Only Admin may set Featured directly on creation
        if (!currentUser.Role.Equals("Admin", StringComparison.OrdinalIgnoreCase))
        {
            villa.Featured = false;
        }

        if (!string.IsNullOrWhiteSpace(villa.KupcaCode))
        {
            if (!AzerbaijaniKupcaValidator.TryNormalize(villa.KupcaCode, out var normKupca, out var kupcaErr))
            {
                return BadRequest(new { message = kupcaErr });
            }

            var existingCheck = _repository.CheckKupcaRegistry(normKupca);
            if (existingCheck.Found)
            {
                return Conflict(new { message = $"Bu Kupça kodu ({normKupca}) artıq '{existingCheck.VillaTitle}' mülkünə qeydiyyatdan keçib." });
            }

            villa.KupcaCode = normKupca;
            villa.IsKupcaVerified = true;
            villa.KupcaStatus = "Verified";
            villa.KupcaVerifiedAtUtc = DateTime.UtcNow;
        }

        var created = _repository.AddVilla(villa, currentUser);
        return CreatedAtAction(nameof(GetVillaById), new { id = created.Id }, created);
    }

    [HttpPut("{id}")]
    public ActionResult<Villa> UpdateVilla(string id, [FromBody] Villa villa)
    {
        var currentUser = GetAuthenticatedUser();
        if (currentUser == null)
        {
            return Unauthorized(new { message = "Elanı yeniləmək üçün hesabınıza daxil olun." });
        }

        var existing = _repository.GetVillaById(id);
        if (existing is null)
        {
            return NotFound(new { message = $"Villa tapılmadı (ID: {id})" });
        }

        if (!IsAdminOrVillaOwner(currentUser, existing))
        {
            return StatusCode(403, new { message = "Bu elanı yalnız sahibi və ya Admin yeniləyə bilər." });
        }

        if (!IsSafeUrl(villa.ImageUrl) || (villa.GalleryUrls?.Any(u => !IsSafeUrl(u)) == true))
        {
            return BadRequest(new { message = "Şəkil ünvanı etibarsızdır." });
        }

        var updated = _repository.UpdateVilla(id, villa);
        return Ok(updated);
    }

    [HttpDelete("{id}")]
    public ActionResult DeleteVilla(string id)
    {
        var currentUser = GetAuthenticatedUser();
        if (currentUser == null)
        {
            return Unauthorized(new { message = "Elanı silmək üçün hesabınıza daxil olun." });
        }

        var existing = _repository.GetVillaById(id);
        if (existing is null)
        {
            return NotFound(new { message = $"Villa tapılmadı (ID: {id})" });
        }

        if (!IsAdminOrVillaOwner(currentUser, existing))
        {
            return StatusCode(403, new { message = "Bu elanı yalnız sahibi və ya Admin silə bilər." });
        }

        _repository.DeleteVilla(id);
        return Ok(new { message = "Villa uğurla silindi.", id });
    }

    [HttpGet("{id}/reviews")]
    public ActionResult<IEnumerable<VillaReview>> GetVillaReviews(string id)
    {
        var villa = _repository.GetVillaById(id);
        if (villa is null)
        {
            return NotFound(new { message = $"Villa tapılmadı (ID: {id})" });
        }

        return Ok(_repository.GetReviewsByVillaId(id));
    }

    [HttpGet("{id}/availability")]
    public ActionResult<VillaAvailabilityResultDto> CheckAvailability(
        string id,
        [FromQuery] string? checkIn = null,
        [FromQuery] string? checkOut = null)
    {
        var villa = _repository.GetVillaById(id);
        if (villa is null)
        {
            return NotFound(new { message = $"Villa tapılmadı (ID: {id})" });
        }

        return Ok(_repository.CalculateAvailabilityAndPrice(id, checkIn, checkOut));
    }

    [HttpPost("{id}/reviews")]
    public ActionResult<VillaReview> CreateVillaReview(string id, [FromBody] CreateReviewDto dto)
    {
        var villa = _repository.GetVillaById(id);
        if (villa is null)
        {
            return NotFound(new { message = $"Villa tapılmadı (ID: {id})" });
        }

        if (string.IsNullOrWhiteSpace(dto.Comment) || dto.Comment.Trim().Length < 3 || dto.Comment.Trim().Length > 1000)
        {
            return BadRequest(new { message = "Rəy mətni 3-1000 simvol arası olmalıdır." });
        }

        if (dto.Rating < 1 || dto.Rating > 5)
        {
            dto.Rating = Math.Clamp(dto.Rating, 1, 5);
        }

        if (!string.IsNullOrWhiteSpace(dto.AuthorName) && dto.AuthorName.Length > 80)
        {
            dto.AuthorName = dto.AuthorName[..80];
        }

        var userId = _jwtService.ValidateTokenAndGetUserId(Request.Headers.Authorization.ToString());
        var user = !string.IsNullOrWhiteSpace(userId) ? _repository.GetUserById(userId) : null;

        var review = _repository.AddReview(id, dto, user);
        return Created($"/api/villas/{id}/reviews/{review.Id}", review);
    }
}
