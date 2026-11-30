using Bagevim.Api.Data;
using Bagevim.Api.Models;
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

    public CustomersController(VillaRepository repository)
    {
        _repository = repository;
    }

    [HttpGet]
    public ActionResult<IEnumerable<UserProfileDto>> GetAllCustomers()
    {
        return Ok(_repository.GetAllCustomers());
    }
}
