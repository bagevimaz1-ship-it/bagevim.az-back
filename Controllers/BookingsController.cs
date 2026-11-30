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
        if (string.IsNullOrWhiteSpace(dto.CustomerName) || dto.CustomerName.Trim().Length < 2)
        {
            return BadRequest(new { message = "Ad və soyad mütləq doldurulmalıdır." });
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

    [HttpPatch("{id}/status")]
    public ActionResult<BookingRequest> UpdateStatus(string id, [FromQuery] string status = "Confirmed")
    {
        var updated = _repository.UpdateBookingStatus(id, status);
        if (updated == null)
        {
            return NotFound(new { message = "Bron sorğusu tapılmadı." });
        }
        return Ok(updated);
    }
}
