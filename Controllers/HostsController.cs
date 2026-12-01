using Bagevim.Api.Data;
using Bagevim.Api.Models;
using Bagevim.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Bagevim.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class HostsController : ControllerBase
{
    private readonly VillaRepository _repository;

    public HostsController(VillaRepository repository)
    {
        _repository = repository;
    }

    [HttpGet]
    public ActionResult<IEnumerable<HostPortfolioDto>> GetAllHosts()
    {
        return Ok(_repository.GetAllHostsWithVillas());
    }

    [HttpGet("{id}")]
    public ActionResult<HostPortfolioDto> GetHostById(string id)
    {
        var host = _repository.GetHostPortfolioById(id);
        if (host == null)
        {
            return NotFound(new { message = $"Sahibkar tapılmadı (ID: {id})" });
        }

        return Ok(host);
    }
}

[ApiController]
[Route("api/[controller]")]
public class CustomersController : ControllerBase
{
    private readonly VillaRepository _repository;
    private readonly JwtTokenService _jwtService;

    public CustomersController(VillaRepository repository, JwtTokenService jwtService)
    {
        _repository = repository;
        _jwtService = jwtService;
    }

    [HttpGet]
    public ActionResult<IEnumerable<UserProfileDto>> GetAllCustomers()
    {
        var userId = _jwtService.ValidateTokenAndGetUserId(Request.Headers.Authorization.ToString());
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Unauthorized(new { message = "Müştəri siyahısını görmək üçün Admin girişi tələb olunur." });
        }

        var user = _repository.GetUserById(userId);
        if (user == null || !user.Role.Equals("Admin", StringComparison.OrdinalIgnoreCase))
        {
            return StatusCode(403, new { message = "Bu əməliyyat üçün Admin səlahiyyəti tələb olunur." });
        }

        return Ok(_repository.GetAllCustomers());
    }
}
