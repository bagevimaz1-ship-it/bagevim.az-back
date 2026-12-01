using Bagevim.Api.Data;
using Bagevim.Api.Models;
using Bagevim.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Bagevim.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AdminController : ControllerBase
{
    private readonly VillaRepository _repository;
    private readonly EmailService _emailService;
    private readonly JwtTokenService _jwtService;

    public AdminController(VillaRepository repository, EmailService emailService, JwtTokenService jwtService)
    {
        _repository = repository;
        _emailService = emailService;
        _jwtService = jwtService;
    }

    private ActionResult? EnsureAdmin()
    {
        var userId = _jwtService.ValidateTokenAndGetUserId(Request.Headers.Authorization.ToString());
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Unauthorized(new { message = "Admin girişi tələb olunur." });
        }

        var user = _repository.GetUserById(userId);
        if (user == null || !user.Role.Equals("Admin", StringComparison.OrdinalIgnoreCase))
        {
            return StatusCode(403, new { message = "Bu əməliyyat üçün Admin səlahiyyəti tələb olunur." });
        }

        return null;
    }

    [HttpGet("stats")]
    public ActionResult GetPlatformStats()
    {
        if (EnsureAdmin() is { } denied) return denied;

        var villas = _repository.GetAllVillas();
        var bookings = _repository.GetAllBookings();
        var users = _repository.GetAllUsers();
        var hosts = _repository.GetAllHostsWithVillas();
        var customers = _repository.GetAllCustomers();
        var emails = _emailService.GetRecentOutboxEmails();

        return Ok(new
        {
            totalVillas = villas.Count,
            featuredVillas = villas.Count(v => v.Featured),
            approvedVillas = villas.Count(v => v.IsApproved),
            totalHosts = hosts.Count,
            hostUsers = hosts.Count,
            hostsWithTwoVillas = hosts.Count(h => h.VillasCount == 2),
            hostsWithOneVilla = hosts.Count(h => h.VillasCount == 1),
            totalCustomers = customers.Count,
            customerUsers = customers.Count,
            totalUsers = users.Count,
            verifiedUsers = users.Count(u => u.IsEmailVerified),
            totalBookings = bookings.Count,
            confirmedBookings = bookings.Count(b => b.Status.Equals("Confirmed", StringComparison.OrdinalIgnoreCase)),
            emailConfiguration = new
            {
                senderEmail = _emailService.SenderEmail,
                senderName = _emailService.SenderName,
                provider = _emailService.ActiveProvider,
                isLiveSmtpConfigured = _emailService.IsLiveSmtpConfigured,
                totalEmailsQueuedOrSent = emails.Count
            },
            villasByRegion = villas
                .GroupBy(v => v.Region)
                .Select(g => new { region = g.Key, count = g.Count() })
        });
    }

    [HttpGet("users")]
    public ActionResult<IEnumerable<UserProfileDto>> GetAllUsers()
    {
        if (EnsureAdmin() is { } denied) return denied;
        var users = _repository.GetAllUsers().Select(VillaRepository.ToUserProfileDto);
        return Ok(users);
    }

    [HttpGet("bookings")]
    public ActionResult<IEnumerable<BookingRequest>> GetAllBookings()
    {
        if (EnsureAdmin() is { } denied) return denied;
        return Ok(_repository.GetAllBookings());
    }

    [HttpPatch("villas/{id}/toggle-featured")]
    public ActionResult<Villa> ToggleFeatured(string id)
    {
        if (EnsureAdmin() is { } denied) return denied;
        var updated = _repository.ToggleVillaFeatured(id);
        if (updated == null)
        {
            return NotFound(new { message = $"Villa tapılmadı (ID: {id})" });
        }
        return Ok(updated);
    }

    [HttpPatch("villas/{id}/toggle-approval")]
    public ActionResult<Villa> ToggleApproval(string id)
    {
        if (EnsureAdmin() is { } denied) return denied;
        var updated = _repository.ToggleVillaApproval(id);
        if (updated == null)
        {
            return NotFound(new { message = $"Villa tapılmadı (ID: {id})" });
        }
        return Ok(updated);
    }

    [HttpGet("outbox-emails")]
    public ActionResult GetOutboxEmails()
    {
        if (EnsureAdmin() is { } denied) return denied;
        return Ok(new
        {
            senderEmail = _emailService.SenderEmail,
            provider = _emailService.ActiveProvider,
            isLiveSmtpConfigured = _emailService.IsLiveSmtpConfigured,
            emails = _emailService.GetRecentOutboxEmails()
        });
    }
}
