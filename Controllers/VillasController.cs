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

    /// <summary>
    /// Verifies and assigns a Kupça (Çıxarış) code to a specific villa so the platform knows it officially belongs to the Host.
    /// </summary>
    [HttpPost("{id}/verify-kupca")]
    public ActionResult<KupcaCheckResultDto> VerifyVillaKupca(string id, [FromBody] VerifyKupcaRequestDto dto)
    {
        var userId = _jwtService.ValidateTokenAndGetUserId(Request.Headers.Authorization.ToString());
        var currentUser = !string.IsNullOrWhiteSpace(userId) ? _repository.GetUserById(userId) : null;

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
        if (string.IsNullOrWhiteSpace(villa.Title) || string.IsNullOrWhiteSpace(villa.Region))
        {
            return BadRequest(new { message = "Başlıq (Title) və Bölgə (Region) mütləqdir." });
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

        var userId = _jwtService.ValidateTokenAndGetUserId(Request.Headers.Authorization.ToString());
        var currentUser = !string.IsNullOrWhiteSpace(userId) ? _repository.GetUserById(userId) : null;

        var created = _repository.AddVilla(villa, currentUser);
        return CreatedAtAction(nameof(GetVillaById), new { id = created.Id }, created);
    }

    [HttpPut("{id}")]
    public ActionResult<Villa> UpdateVilla(string id, [FromBody] Villa villa)
    {
        var updated = _repository.UpdateVilla(id, villa);
        if (updated is null)
        {
            return NotFound(new { message = $"Villa tapılmadı (ID: {id})" });
        }

        return Ok(updated);
    }

    [HttpDelete("{id}")]
    public ActionResult DeleteVilla(string id)
    {
        var deleted = _repository.DeleteVilla(id);
        if (!deleted)
        {
            return NotFound(new { message = $"Villa tapılmadı (ID: {id})" });
        }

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

        if (string.IsNullOrWhiteSpace(dto.Comment) || dto.Comment.Trim().Length < 3)
        {
            return BadRequest(new { message = "Rəy mətni ən azı 3 simvoldan ibarət olmalıdır." });
        }

        var userId = _jwtService.ValidateTokenAndGetUserId(Request.Headers.Authorization.ToString());
        var user = !string.IsNullOrWhiteSpace(userId) ? _repository.GetUserById(userId) : null;

        var review = _repository.AddReview(id, dto, user);
        return Created($"/api/villas/{id}/reviews/{review.Id}", review);
    }
}
