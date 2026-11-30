using Bagevim.Api.Data;
using Bagevim.Api.Models;
using Microsoft.AspNetCore.Mvc;

namespace Bagevim.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class RegionsController : ControllerBase
{
    private readonly VillaRepository _repository;

    public RegionsController(VillaRepository repository)
    {
        _repository = repository;
    }

    [HttpGet]
    public ActionResult<IEnumerable<RegionSummary>> GetRegions()
    {
        return Ok(_repository.GetRegions());
    }
}
