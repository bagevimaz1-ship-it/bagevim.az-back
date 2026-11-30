using Bagevim.Api.Data;
using Bagevim.Api.Models;
using Bagevim.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Bagevim.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class FavoritesController : ControllerBase
{
    private readonly VillaRepository _repository;
    private readonly JwtTokenService _jwtService;

    public FavoritesController(VillaRepository repository, JwtTokenService jwtService)
    {
        _repository = repository;
        _jwtService = jwtService;
    }

    [HttpGet]
    public ActionResult<IEnumerable<Villa>> GetFavoriteVillas()
    {
        var userId = _jwtService.ValidateTokenAndGetUserId(Request.Headers.Authorization.ToString());
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Unauthorized(new { message = "Seçilmiş villaları görmək üçün hesabınıza daxil olun." });
        }

        var user = _repository.GetUserById(userId);
        if (user == null)
        {
            return Unauthorized(new { message = "İstifadəçi tapılmadı." });
        }

        var allVillas = _repository.GetAllVillas();
        var favVillas = allVillas.Where(v => user.FavoriteVillaIds.Contains(v.Id, StringComparer.OrdinalIgnoreCase));
        return Ok(favVillas);
    }

    [HttpPost("{villaId}")]
    public ActionResult ToggleFavorite(string villaId)
    {
        var userId = _jwtService.ValidateTokenAndGetUserId(Request.Headers.Authorization.ToString());
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Unauthorized(new { message = "Seçilmişlərə əlavə etmək üçün hesabınıza daxil olun." });
        }

        var villa = _repository.GetVillaById(villaId);
        if (villa == null)
        {
            return NotFound(new { message = "Villa tapılmadı." });
        }

        var updatedIds = _repository.ToggleFavoriteVilla(userId, villa.Id);
        var isFavorite = updatedIds.Contains(villa.Id, StringComparer.OrdinalIgnoreCase);

        return Ok(new
        {
            villaId = villa.Id,
            isFavorite,
            favoriteVillaIds = updatedIds,
            message = isFavorite
                ? $"\"{villa.Title}\" seçilmişlər siyahısına əlavə olundu."
                : $"\"{villa.Title}\" seçilmişlər siyahısından çıxarıldı."
        });
    }
}
