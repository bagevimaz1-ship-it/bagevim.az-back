using Microsoft.AspNetCore.Mvc;
using Bagevim.Api.Data;

namespace Bagevim.Api.Controllers;

[ApiController]
[Route("api/app")]
public class AppConfigController : ControllerBase
{
    private readonly VillaRepository _repository;

    public AppConfigController(VillaRepository repository)
    {
        _repository = repository;
    }

    /// <summary>
    /// Mobile App (Capacitor / React Native / Flutter) bootstrap configuration:
    /// app version control, feature flags, contact info, and active catalog summary.
    /// </summary>
    [HttpGet("config")]
    public ActionResult GetMobileAppConfig()
    {
        var villas = _repository.GetAllVillas();
        var regions = _repository.GetRegions();

        return Ok(new
        {
            apiVersion = "1.0",
            app = new
            {
                name = "bagevim.az",
                bundleId = "az.bagevim.app",
                latestVersion = "1.0.0",
                minSupportedVersion = "1.0.0",
                forceUpdate = false,
                maintenanceMode = false,
                storeUrls = new
                {
                    android = "https://play.google.com/store/apps/details?id=az.bagevim.app",
                    ios = "https://apps.apple.com/app/bagevim-az"
                }
            },
            support = new
            {
                phoneDisplay = "+994 (50) 222-00-00",
                phoneHref = "+994502220000",
                whatsappNumber = "994502220000",
                email = "bagevim.az1@gmail.com",
                address = "Bakı şəhəri, Nəsimi rayonu, Azadlıq prospekti 48, AZ1007",
                workingHours = "Hər gün 09:00 – 23:00 (24/7 WhatsApp dəstək)"
            },
            features = new
            {
                aiChat = true,
                kupcaLiveVerifier = true,
                instantBooking = true,
                deposit20Percent = true,
                onSiteCashPayment = true,
                favoritesSync = true,
                villaComparison = true,
                pushNotifications = false
            },
            catalog = new
            {
                totalVillas = villas.Count,
                regionsCount = regions.Count,
                currency = "AZN",
                currencySymbol = "₼"
            }
        });
    }
}
