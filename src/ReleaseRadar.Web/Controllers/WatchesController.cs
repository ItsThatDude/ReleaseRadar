using Microsoft.AspNetCore.Mvc;
using ReleaseRadar.Core.Sources;

namespace ReleaseRadar.Web.Controllers;

[ApiController]
[Route("api/watches")]
public class WatchesController : ControllerBase
{
    private readonly IWatchRepository _repository;
}