using Microsoft.AspNetCore.Mvc;
using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Web.Controllers;

[ApiController]
[Route("api/watches")]
public class WatchesController : ControllerBase
{
    private readonly IReleaseWatchRepository _repository;
}