using HomeDB.Application.DTOs;
using HomeDB.Application.Interfaces;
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
    [Route("api/torrents")]
    public class TorrentsController : ApiControllerBase
    {
        //Variables y objetos globales
        private readonly Logger _logger;
        private readonly ITorrentsService _torrentsService;
        private readonly MediaOrganizerService _mediaOrganizerService;

        //Constructor
        public TorrentsController(Logger logger, ITorrentsService torrentsService, MediaOrganizerService mediaOrganizerService)
        {
            _logger = logger;
            _torrentsService = torrentsService;
            _mediaOrganizerService = mediaOrganizerService;
        }

        /// <summary>
        /// Añade una descarga a partir de un enlace magnet. Queda en cola hasta que el servicio en segundo plano la envíe al motor.
        /// </summary>
        [HttpPost("magnet")]
        public async Task<IActionResult> AddMagnetAsync([FromBody] AddMagnetRequestDto dto, CancellationToken cToken)
        {
            //Variables y objetos
            string correlationId = GetCorrelationId();
            int userId = GetUserId();

            //Comienza scope: registra entrada automáticamente y registrará salida al finalizar using.
            await using OperationLogScope scope = _logger.BeginScope(
                source: "HomeDB.Controllers.TorrentsController",
                operation: "AddMagnetAsync()",
                correlationId: correlationId,
                userId: userId.ToString());

            //Registrar la descarga
            TorrentResponseDto result = await _torrentsService.AddMagnetAsync(dto, userId, cToken);

            //Todo Ok
            return StatusCode(201, ApiObjResponse<TorrentResponseDto>.Success(result));
        }

        /// <summary>
        /// Lista una página de torrents, del más reciente al más antiguo.
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> GetTorrentsAsync([FromQuery] GetTorrentsRequestDto query, CancellationToken cToken)
        {
            //Variables y objetos
            string correlationId = GetCorrelationId();
            int userId = GetUserId();

            //Comienza scope: registra entrada automáticamente y registrará salida al finalizar using.
            await using OperationLogScope scope = _logger.BeginScope(
                source: "HomeDB.Controllers.TorrentsController",
                operation: "GetTorrentsAsync()",
                correlationId: correlationId,
                userId: userId.ToString());

            //Obtener los torrents
            GetTorrentsResponseDto result = await _torrentsService.GetTorrentsAsync(query, cToken);

            //Todo Ok
            return StatusCode(200, ApiObjResponse<GetTorrentsResponseDto>.Success(result));
        }

        /// <summary>
        /// Obtiene un torrent por su id.
        /// </summary>
        [HttpGet("{torrentId:int}")]
        public async Task<IActionResult> GetTorrentAsync([FromRoute] int torrentId, CancellationToken cToken)
        {
            //Variables y objetos
            string correlationId = GetCorrelationId();
            int userId = GetUserId();

            //Comienza scope: registra entrada automáticamente y registrará salida al finalizar using.
            await using OperationLogScope scope = _logger.BeginScope(
                source: "HomeDB.Controllers.TorrentsController",
                operation: "GetTorrentAsync()",
                correlationId: correlationId,
                userId: userId.ToString());

            //Obtener el torrent solicitado
            TorrentResponseDto result = await _torrentsService.GetTorrentAsync(torrentId, cToken);

            //Todo Ok
            return StatusCode(200, ApiObjResponse<TorrentResponseDto>.Success(result));
        }

        /// <summary>
        /// Lista los archivos de un torrent terminado.
        /// </summary>
        [HttpGet("{torrentId:int}/files")]
        public async Task<IActionResult> GetTorrentFilesAsync([FromRoute] int torrentId, CancellationToken cToken)
        {
            //Variables y objetos
            string correlationId = GetCorrelationId();
            int userId = GetUserId();

            //Comienza scope: registra entrada automáticamente y registrará salida al finalizar using.
            await using OperationLogScope scope = _logger.BeginScope(
                source: "HomeDB.Controllers.TorrentsController",
                operation: "GetTorrentFilesAsync()",
                correlationId: correlationId,
                userId: userId.ToString());

            //Obtener los archivos del torrent solicitado
            IReadOnlyList<TorrentFileDto> result = await _mediaOrganizerService.GetTorrentFilesAsync(torrentId, cToken);

            //Todo Ok
            return StatusCode(200, ApiObjResponse<IReadOnlyList<TorrentFileDto>>.Success(result));
        }

        /// <summary>
        /// Muestra adónde iría cada archivo al organizar un torrent. No mueve nada.
        /// </summary>
        [HttpPost("{torrentId:int}/organize/preview")]
        public async Task<IActionResult> PreviewOrganizeAsync([FromRoute] int torrentId, [FromBody] OrganizeTorrentRequestDto dto, CancellationToken cToken)
        {
            //Variables y objetos
            string correlationId = GetCorrelationId();
            int userId = GetUserId();

            //Comienza scope: registra entrada automáticamente y registrará salida al finalizar using.
            await using OperationLogScope scope = _logger.BeginScope(
                source: "HomeDB.Controllers.TorrentsController",
                operation: "PreviewOrganizeAsync()",
                correlationId: correlationId,
                userId: userId.ToString());

            //Calcular los destinos
            IReadOnlyList<OrganizePreviewDto> result = await _mediaOrganizerService.PreviewAsync(torrentId, dto, cToken);

            //Todo Ok
            return StatusCode(200, ApiObjResponse<IReadOnlyList<OrganizePreviewDto>>.Success(result));
        }

        /// <summary>
        /// Mueve y renombra los archivos indicados de un torrent a la carpeta de películas o de series, y borra los que se pidan.
        /// </summary>
        [HttpPost("{torrentId:int}/organize")]
        public async Task<IActionResult> OrganizeAsync([FromRoute] int torrentId, [FromBody] OrganizeTorrentRequestDto dto, CancellationToken cToken)
        {
            //Variables y objetos
            string correlationId = GetCorrelationId();
            int userId = GetUserId();

            //Comienza scope: registra entrada automáticamente y registrará salida al finalizar using.
            await using OperationLogScope scope = _logger.BeginScope(
                source: "HomeDB.Controllers.TorrentsController",
                operation: "OrganizeAsync()",
                correlationId: correlationId,
                userId: userId.ToString());

            //Organizar los archivos
            OrganizeResultDto result = await _mediaOrganizerService.OrganizeAsync(torrentId, dto, cToken);

            //Todo Ok
            return StatusCode(200, ApiObjResponse<OrganizeResultDto>.Success(result));
        }

        /// <summary>
        /// Borra definitivamente los archivos que quedan en la descarga de un torrent. No toca lo ya organizado ni el registro.
        /// </summary>
        [HttpDelete("{torrentId:int}/files")]
        public async Task<IActionResult> DeleteTorrentFilesAsync([FromRoute] int torrentId, CancellationToken cToken)
        {
            //Variables y objetos
            string correlationId = GetCorrelationId();
            int userId = GetUserId();

            //Comienza scope: registra entrada automáticamente y registrará salida al finalizar using.
            await using OperationLogScope scope = _logger.BeginScope(
                source: "HomeDB.Controllers.TorrentsController",
                operation: "DeleteTorrentFilesAsync()",
                correlationId: correlationId,
                userId: userId.ToString());

            //Borrar los archivos del torrent solicitado
            OrganizeResultDto result = await _mediaOrganizerService.DeleteFilesAsync(torrentId, cToken);

            //Todo Ok
            return StatusCode(200, ApiObjResponse<OrganizeResultDto>.Success(result));
        }

        /// <summary>
        /// Cancela una descarga en cola o en curso.
        /// </summary>
        [HttpPost("{torrentId:int}/cancel")]
        public async Task<IActionResult> CancelTorrentAsync([FromRoute] int torrentId, CancellationToken cToken)
        {
            //Variables y objetos
            string correlationId = GetCorrelationId();
            int userId = GetUserId();

            //Comienza scope: registra entrada automáticamente y registrará salida al finalizar using.
            await using OperationLogScope scope = _logger.BeginScope(
                source: "HomeDB.Controllers.TorrentsController",
                operation: "CancelTorrentAsync()",
                correlationId: correlationId,
                userId: userId.ToString());

            //Cancelar el torrent solicitado
            TorrentResponseDto result = await _torrentsService.CancelAsync(torrentId, cToken);

            //Todo Ok
            return StatusCode(200, ApiObjResponse<TorrentResponseDto>.Success(result));
        }

        /// <summary>
        /// Borra el registro de un torrent que ya no está en curso. No toca los archivos descargados.
        /// </summary>
        [HttpDelete("{torrentId:int}")]
        public async Task<IActionResult> DeleteTorrentAsync([FromRoute] int torrentId, CancellationToken cToken)
        {
            //Variables y objetos
            string correlationId = GetCorrelationId();
            int userId = GetUserId();

            //Comienza scope: registra entrada automáticamente y registrará salida al finalizar using.
            await using OperationLogScope scope = _logger.BeginScope(
                source: "HomeDB.Controllers.TorrentsController",
                operation: "DeleteTorrentAsync()",
                correlationId: correlationId,
                userId: userId.ToString());

            //Borrar el torrent solicitado
            TorrentResponseDto result = await _torrentsService.DeleteAsync(torrentId, cToken);

            //Todo Ok
            return StatusCode(200, ApiObjResponse<TorrentResponseDto>.Success(result));
        }
    }
}
