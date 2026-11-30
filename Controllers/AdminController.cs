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

    public AdminController(VillaRepository repository, EmailService emailService)
    {
        _repository = repository;
        _emailService = emailService;
    }

    [HttpGet("stats")]
    public ActionResult GetPlatformStats()
    {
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
        var users = _repository.GetAllUsers().Select(VillaRepository.ToUserProfileDto);
        return Ok(users);
    }

    [HttpGet("bookings")]
    public ActionResult<IEnumerable<BookingRequest>> GetAllBookings()
    {
        return Ok(_repository.GetAllBookings());
    }

    [HttpPatch("villas/{id}/toggle-featured")]
    public ActionResult<Villa> ToggleFeatured(string id)
    {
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
        return Ok(new
        {
            senderEmail = _emailService.SenderEmail,
            isLiveSmtpConfigured = _emailService.IsLiveSmtpConfigured,
            note = "bagevim.az SMTP qoşulana qədər göndərilən bütün təsdiq kodları (OTP) həm burada, həm də API cavabında saxlanılır.",
            emails = _emailService.GetRecentOutboxEmails()
        });
    }
}
