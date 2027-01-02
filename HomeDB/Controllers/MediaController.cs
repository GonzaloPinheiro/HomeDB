using HomeDB.Application.DTOs;
using HomeDB.Application.Services;
using HomeDB.Authorization.Attributes;
using HomeDB.Common;
using HomeDB.Domain.Common;
using HomeDB.Domain.Common.Enums;
using HomeDB.Infrastructure.Observability;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace HomeDB.Controllers
{
    [EnableRateLimiting(nameof(RateLimiterNames.Global))]
    [Authorize]
    [RequireModule(AppModules.Torrents)]
    [Route("api/media")]
    public class MediaController : ApiControllerBase
    {
        //Variables y objetos globales
        private readonly Logger _logger;
        private readonly MediaOrganizerService _mediaOrganizerService;

        //Constructor
        public MediaController(Logger logger, MediaOrganizerService mediaOrganizerService)
        {
            _logger = logger;
            _mediaOrganizerService = mediaOrganizerService;
        }

        /// <summary>
        /// Lista las series ya organizadas.
        /// </summary>
        [HttpGet("series")]
        public async Task<IActionResult> GetSeriesAsync()
        {
            //Variables y objetos
            string correlationId = GetCorrelationId();
            int userId = GetUserId();

            //Comienza scope: registra entrada automáticamente y registrará salida al finalizar using.
            await using OperationLogScope scope = _logger.BeginScope(
                source: "HomeDB.Controllers.MediaController",
                operation: "GetSeriesAsync()",
                correlationId: correlationId,
                userId: userId.ToString());

            //Obtener las series
            IReadOnlyList<SeriesDto> result = _mediaOrganizerService.GetSeries();

            //Todo Ok
            return StatusCode(200, ApiObjResponse<IReadOnlyList<SeriesDto>>.Success(result));
        }
    }
}
