using Bagevim.Api.Data;
using Bagevim.Api.Models;
using Bagevim.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Bagevim.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class BookingsController : ControllerBase
{
    private readonly VillaRepository _repository;
    private readonly JwtTokenService _jwtService;

    public BookingsController(VillaRepository repository, JwtTokenService jwtService)
    {
        _repository = repository;
        _jwtService = jwtService;
    }

    [HttpGet]
    public ActionResult<IEnumerable<BookingRequest>> GetBookings()
    {
        var userId = _jwtService.ValidateTokenAndGetUserId(Request.Headers.Authorization.ToString());
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Unauthorized(new { message = "Bütün bronları görmək üçün Admin girişi tələb olunur." });
        }

        var user = _repository.GetUserById(userId);
        if (user == null || !user.Role.Equals("Admin", StringComparison.OrdinalIgnoreCase))
        {
            return StatusCode(403, new { message = "Bu əməliyyat üçün Admin səlahiyyəti tələb olunur." });
        }

        return Ok(_repository.GetAllBookings());
    }

    [HttpGet("my")]
    public ActionResult<IEnumerable<BookingRequest>> GetMyBookings()
    {
        var userId = _jwtService.ValidateTokenAndGetUserId(Request.Headers.Authorization.ToString());
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Unauthorized(new { message = "Bron tarixçənizi görmək üçün hesabınıza daxil olun." });
        }

        var user = _repository.GetUserById(userId);
        if (user == null)
        {
            return Unauthorized(new { message = "İstifadəçi tapılmadı." });
        }

        return Ok(_repository.GetBookingsForUser(user));
    }

    [HttpGet("host")]
    public ActionResult<IEnumerable<BookingRequest>> GetHostBookings()
    {
        var userId = _jwtService.ValidateTokenAndGetUserId(Request.Headers.Authorization.ToString());
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Unauthorized(new { message = "Evlərinizə gələn bronları görmək üçün hesabınıza daxil olun." });
        }

        var user = _repository.GetUserById(userId);
        if (user == null)
        {
            return Unauthorized(new { message = "İstifadəçi tapılmadı." });
        }

        if (user.Role.Equals("Admin", StringComparison.OrdinalIgnoreCase))
        {
            return Ok(_repository.GetAllBookings());
        }

        return Ok(_repository.GetBookingsForHost(user));
    }

    [HttpPost]
    public ActionResult<BookingRequest> CreateBooking([FromBody] CreateBookingDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.CustomerName) || dto.CustomerName.Trim().Length < 2 || dto.CustomerName.Trim().Length > 100)
        {
            return BadRequest(new { message = "Ad və soyad 2-100 simvol arası olmalıdır." });
        }

        if (!string.IsNullOrWhiteSpace(dto.Notes) && dto.Notes.Length > 600)
        {
            dto.Notes = dto.Notes[..600];
        }

        if (!AzerbaijaniPhoneValidator.TryNormalize(dto.CustomerPhone, out var normalizedPhone, out var formattedPhone, out var phoneError))
        {
            return BadRequest(new { message = phoneError });
        }

        var userId = _jwtService.ValidateTokenAndGetUserId(Request.Headers.Authorization.ToString());
        var currentUser = !string.IsNullOrWhiteSpace(userId) ? _repository.GetUserById(userId) : null;

        var booking = _repository.CreateBooking(dto, normalizedPhone, formattedPhone, currentUser);
        return Created($"/api/bookings/{booking.Id}", booking);
    }

    private static readonly HashSet<string> AllowedBookingStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Pending", "Confirmed", "Cancelled", "Completed"
    };

    [HttpPatch("{id}/status")]
    public ActionResult<BookingRequest> UpdateStatus(string id, [FromQuery] string status = "Confirmed")
    {
        var userId = _jwtService.ValidateTokenAndGetUserId(Request.Headers.Authorization.ToString());
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Unauthorized(new { message = "Bron statusunu dəyişmək üçün hesabınıza daxil olun." });
        }

        var currentUser = _repository.GetUserById(userId);
        if (currentUser == null)
        {
            return Unauthorized(new { message = "İstifadəçi tapılmadı." });
        }

        if (!AllowedBookingStatuses.Contains(status))
        {
            return BadRequest(new { message = "Etibarsız bron statusu." });
        }

        var existing = _repository.GetAllBookings().FirstOrDefault(b => b.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (existing == null)
        {
            return NotFound(new { message = "Bron sorğusu tapılmadı." });
        }

        var isAdmin = currentUser.Role.Equals("Admin", StringComparison.OrdinalIgnoreCase);
        var isOwningHost = !string.IsNullOrWhiteSpace(existing.HostId) &&
                           existing.HostId.Equals(currentUser.Id, StringComparison.OrdinalIgnoreCase);
        if (!isAdmin && !isOwningHost)
        {
            return StatusCode(403, new { message = "Bron statusunu yalnız Admin və ya evin sahibi dəyişə bilər." });
        }

        var updated = _repository.UpdateBookingStatus(id, status);
        return Ok(updated);
    }
}
