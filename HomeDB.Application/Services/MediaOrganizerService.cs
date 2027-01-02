using System.Text.RegularExpressions;
using HomeDB.Application.DTOs;
using HomeDB.Domain.Common;
using HomeDB.Domain.Common.Enums;
using HomeDB.Domain.Common.RecordsInfrastructure;
using HomeDB.Domain.Entities;
using HomeDB.Domain.Exceptions;
using HomeDB.Domain.Interfaces.Repositories;
using HomeDB.Domain.Interfaces.Services;

namespace HomeDB.Application.Services
{
    //Organizador de medios: pasa lo descargado a las carpetas que lee Jellyfin, con los nombres que espera
    public class MediaOrganizerService
    {
        private static readonly string[] VideoExtensions = { ".mkv", ".mp4", ".avi", ".m4v", ".mov", ".ts", ".webm" };
        private static readonly string[] SubtitleExtensions = { ".srt", ".ass", ".ssa", ".vtt" };

        //"sample-x", "x-sample" o "x.trailer", pero no "Trailer Park Boys"
        private static readonly Regex ExtraPattern = new Regex(
            @"^sample(?![a-z])|(?<![a-z])(sample|trailer)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        //Solo se organiza una petición a la vez: entre comprobar que el destino está libre y mover no debe colarse otra
        private static readonly SemaphoreSlim OrganizeLock = new SemaphoreSlim(1, 1);

        //Variables y objetos globales
        private readonly ITorrentRepository _torrentRepository;
        private readonly IStorageLocationResolver _locationResolver;
        private readonly IMediaStorage _mediaStorage;
        private readonly AuditService _auditService;

        //Constructores
        public MediaOrganizerService(ITorrentRepository torrentRepository, IStorageLocationResolver locationResolver, IMediaStorage mediaStorage,
                                     AuditService auditService)
        {
            _torrentRepository = torrentRepository;
            _locationResolver = locationResolver;
            _mediaStorage = mediaStorage;
            _auditService = auditService;
        }

        /// <summary>
        /// Devuelve los archivos de un torrent terminado. Quien tiene el módulo Torrents los ve todos.
        /// </summary>
        /// <exception cref="TorrentNotFoundException">No existe el torrent.</exception>
        /// <exception cref="TorrentInvalidPhaseException">El torrent no ha terminado.</exception>
        /// <exception cref="MediaItemNotFoundException">Está sin organizar y sus archivos ya no están.</exception>
        public async Task<IReadOnlyList<TorrentFileDto>> GetTorrentFilesAsync(int torrentId, CancellationToken cToken)
        {
            //Obtener el torrent por su id
            Torrent torrent = await GetFinishedTorrentAsync(torrentId, cToken);
            return ListFiles(torrent);
        }

        /// <summary>
        /// Devuelve adónde iría cada archivo, sin mover nada.
        /// </summary>
        /// <exception cref="InvalidOrganizeRequestException">Los datos no sirven para formar los nombres.</exception>
        /// <exception cref="MediaItemNotFoundException">Alguno de los archivos no está en el torrent.</exception>
        public async Task<IReadOnlyList<OrganizePreviewDto>> PreviewAsync(int torrentId, OrganizeTorrentRequestDto request, CancellationToken cToken)
        {
            Torrent torrent = await GetFinishedTorrentAsync(torrentId, cToken);

            return BuildMoves(torrent, request)
                .Select(move => new OrganizePreviewDto(move.From, move.To, _mediaStorage.Exists(torrent.DestinationLocationKey, move.To)))
                .ToList();
        }

        /// <summary>
        /// Mueve y renombra los archivos indicados en Files y, si todo ha ido bien, borra los de Delete. Si no queda ningún vídeo
        /// en la descarga, el torrent pasa a Organized.
        /// </summary>
        /// <exception cref="InvalidOrganizeRequestException">Los datos no sirven para formar los nombres.</exception>
        /// <exception cref="MediaItemNotFoundException">Alguno de los archivos no está en el torrent.</exception>
        /// <exception cref="MediaDestinationExistsException">Algún destino está ocupado. No se mueve ni se borra nada.</exception>
        public async Task<OrganizeResultDto> OrganizeAsync(int torrentId, OrganizeTorrentRequestDto request, CancellationToken cToken)
        {
            //Solo una petición a la vez: entre comprobar que el destino está libre y mover no debe colarse otra
            await OrganizeLock.WaitAsync(cToken);
            try
            {
                //Obtener el torrent por su id y comprobar que está terminado
                Torrent torrent = await GetFinishedTorrentAsync(torrentId, cToken, asNoTracking: false);

                //Calcular los destinos de los archivos pedidos
                IReadOnlyList<MediaFileMove> moves = BuildMoves(torrent, request);

                //Se comprueban todos los destinos antes de mover el primero
                MediaFileMove? conflict = moves.FirstOrDefault(move => _mediaStorage.Exists(torrent.DestinationLocationKey, move.To));
                if (conflict != null)
                    throw new MediaDestinationExistsException(conflict.To);

                //Mover los archivos y quitar las carpetas vacías. Si falla uno, devuelve a su sitio los ya movidos y lanza el error.
                if (moves.Count > 0)
                {
                    _mediaStorage.MoveFiles(torrent.DestinationLocationKey, GetDownloadPath(torrent)!, moves);

                    //Apuntar dónde han quedado: "series/Dark (2017)", común a todos los archivos de la petición
                    torrent.OrganizedPath = string.Join('/', moves[0].To.Split('/').Take(2));
                }

                //Borrar lo indicado, solo cuando todo lo demás ya se ha movido
                if (request.Delete.Count > 0)
                    _mediaStorage.DeleteFiles(torrent.DestinationLocationKey, GetDownloadPath(torrent)!, request.Delete);

                //Guardar el estado en el que queda el torrent
                OrganizeResultDto result = await SaveStateAsync(torrent);

                //AuditLog
                if (moves.Count > 0)
                    await _auditService.LogAsync(AuditLogActions.OrganizeMedia, nameof(Torrent), torrent.Id, torrent.Name, CancellationToken.None);
                if (request.Delete.Count > 0)
                    await _auditService.LogAsync(AuditLogActions.DeleteTorrentFiles, nameof(Torrent), torrent.Id, torrent.Name, CancellationToken.None);

                return result;
            }
            finally
            {
                OrganizeLock.Release();
            }
        }

        /// <summary>
        /// Borra todo lo que queda en la descarga de un torrent, que pasa a Organized. Si ya no queda nada, solo cambia la fase.
        /// No toca lo que ya se haya organizado.
        /// </summary>
        /// <exception cref="TorrentNotFoundException">No existe el torrent.</exception>
        /// <exception cref="TorrentInvalidPhaseException">El torrent no ha terminado.</exception>
        public async Task<OrganizeResultDto> DeleteFilesAsync(int torrentId, CancellationToken cToken)
        {
            //El mismo bloqueo que al organizar: no se borra una carpeta de la que se están moviendo archivos
            await OrganizeLock.WaitAsync(cToken);
            try
            {
                //Obtener el torrent por su id y comprobar que está terminado
                Torrent torrent = await GetFinishedTorrentAsync(torrentId, cToken, asNoTracking: false);

                //Borrar la descarga. Si el disco no está disponible lanza el error y el torrent no cambia.
                string? downloadPath = GetDownloadPath(torrent);
                if (downloadPath != null)
                    _mediaStorage.DeleteDownload(torrent.DestinationLocationKey, downloadPath);

                //Guardar el estado en el que queda el torrent
                OrganizeResultDto result = await SaveStateAsync(torrent);

                //AuditLog
                await _auditService.LogAsync(AuditLogActions.DeleteTorrentFiles, nameof(Torrent), torrent.Id, torrent.Name, CancellationToken.None);

                return result;
            }
            finally
            {
                OrganizeLock.Release();
            }
        }

        /// <summary>
        /// Devuelve las series ya organizadas. Las carpetas que no se llaman "Título (año)" se omiten.
        /// </summary>
        public IReadOnlyList<SeriesDto> GetSeries()
        {
            string locationKey = _locationResolver.ResolveDefaultLocationKey(LocationUsage.Media);

            return _mediaStorage.ListFolders(locationKey, MediaNameBuilder.SeriesFolderName)
                .Select(MediaNameBuilder.ParseTitleFolder)
                .OfType<MediaTitle>()
                .Select(title => new SeriesDto(title.Title, title.Year, title.TmdbId))
                .ToList();
        }

        /// <summary>Tipo de un archivo según su extensión y su nombre.</summary>
        public static MediaFileKind GetKind(string path)
        {
            string extension = Path.GetExtension(path);

            if (SubtitleExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
                return MediaFileKind.Subtitle;

            if (!VideoExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
                return MediaFileKind.Other;

            return ExtraPattern.IsMatch(Path.GetFileNameWithoutExtension(path)) ? MediaFileKind.Extra : MediaFileKind.Video;
        }

        //Torrent cuyos archivos ya están en la ubicación de medios
        private async Task<Torrent> GetFinishedTorrentAsync(int torrentId, CancellationToken cToken, bool asNoTracking = true)
        {
            Torrent torrent = await _torrentRepository.GetByIdAsync(torrentId, cToken, asNoTracking)
                ?? throw new TorrentNotFoundException(torrentId);

            if (torrent.Phase is not (TorrentPhase.Downloaded or TorrentPhase.Organized))
                throw new TorrentInvalidPhaseException(torrentId, torrent.Phase, "organized");

            return torrent;
        }

        //Actualiza el torrent según lo que queda en su descarga. Los archivos ya se han movido o borrado, así que no se cancela
        //aunque el cliente se desconecte.
        private async Task<OrganizeResultDto> SaveStateAsync(Torrent torrent)
        {
            string? downloadPath = GetDownloadPath(torrent);
            IReadOnlyList<MediaFileEntry> remaining = downloadPath == null
                ? new List<MediaFileEntry>()
                : _mediaStorage.ListFiles(torrent.DestinationLocationKey, downloadPath);

            //Si no queda ningún vídeo, el torrent pasa a Organized. Si queda alguno, se queda en la fase en la que estaba.
            if (!remaining.Any(file => GetKind(file.Path) == MediaFileKind.Video))
                torrent.Phase = TorrentPhase.Organized;

            //Sin archivos, el nombre queda libre y podría usarlo otra descarga: este torrent ya no debe apuntar ahí
            if (remaining.Count == 0)
                torrent.ResultPath = null;

            torrent.UpdatedAt = DateTime.UtcNow;
            await _torrentRepository.SaveChangesAsync(CancellationToken.None);

            return new OrganizeResultDto(torrent.Phase, remaining.Select(MapToDto).ToList());
        }

        //Archivos que quedan en la descarga. Si está sin organizar, debe haber alguno.
        private IReadOnlyList<TorrentFileDto> ListFiles(Torrent torrent)
        {
            string? downloadPath = GetDownloadPath(torrent);
            List<TorrentFileDto> files = downloadPath == null
                ? new List<TorrentFileDto>()
                : _mediaStorage.ListFiles(torrent.DestinationLocationKey, downloadPath).Select(MapToDto).ToList();

            if (files.Count == 0 && torrent.Phase == TorrentPhase.Downloaded)
                throw new MediaItemNotFoundException(torrent.Id);

            return files;
        }

        //Ruta de la descarga dentro de la ubicación, o null si ya no tiene. De ResultPath solo vale el nombre: la ruta completa
        //queda antigua si el disco cambia de punto de montaje.
        private static string? GetDownloadPath(Torrent torrent)
        {
            string? name = Path.GetFileName(torrent.ResultPath);

            //"." y ".." serían la propia carpeta de descargas y la ubicación entera: no se pueden mover ni borrar
            return string.IsNullOrEmpty(name) || name is "." or ".." ? null : Path.Combine(TorrentFinalizerService.DestinationFolderName, name);
        }

        //Comprueba los archivos pedidos y calcula el destino de los que se mueven. Solo admite rutas de la lista de archivos del torrent, así que no se puede salir de ella.
        private IReadOnlyList<MediaFileMove> BuildMoves(Torrent torrent, OrganizeTorrentRequestDto request)
        {
            List<string> paths = request.Files.Select(file => file.Path).Concat(request.Delete).ToList();
            if (paths.Count == 0 || paths.Distinct().Count() != paths.Count)
                throw new InvalidOrganizeRequestException("there are no files or one is repeated");

            HashSet<string> available = ListFiles(torrent).Select(file => file.Path).ToHashSet();
            if (!paths.All(available.Contains))
                throw new MediaItemNotFoundException(torrent.Id);

            string typeFolder = request.Type == MediaType.Movie ? MediaNameBuilder.MoviesFolderName : MediaNameBuilder.SeriesFolderName;
            IReadOnlyList<string> existingFolders = _mediaStorage.ListFolders(torrent.DestinationLocationKey, typeFolder);

            List<MediaFileMove> moves = request.Files
                .Select(file => new MediaFileMove(file.Path, ReuseFolder(BuildTarget(request, file), existingFolders)))
                .ToList();

            if (moves.DistinctBy(move => move.To, StringComparer.OrdinalIgnoreCase).Count() != moves.Count)
                throw new InvalidOrganizeRequestException("two files would have the same name");

            return moves;
        }

        private static string BuildTarget(OrganizeTorrentRequestDto request, OrganizeFileDto file)
        {
            MediaFileKind kind = GetKind(file.Path);
            if (kind == MediaFileKind.Other)
                throw new InvalidOrganizeRequestException("only videos and subtitles can be organized");

            string extension = Path.GetExtension(file.Path);
            SubtitleTag? subtitle = kind == MediaFileKind.Subtitle
                ? new SubtitleTag(file.Language ?? string.Empty, file.Forced, file.Sdh)
                : null;

            if (request.Type == MediaType.Movie)
                return MediaNameBuilder.Movie(request.Title, request.Year, extension, request.TmdbId, request.VersionLabel, subtitle);

            if (request.Type != MediaType.Series || file.Season == null || file.Episode == null)
                throw new InvalidOrganizeRequestException("the type, season or episode is missing");

            return MediaNameBuilder.Episode(request.Title, request.Year, file.Season.Value, file.Episode.Value, extension,
                                            file.EpisodeEnd, request.TmdbId, subtitle);
        }

        //Si ya existe la carpeta del título con otras mayúsculas, se usa esa en vez de crear otra
        private static string ReuseFolder(string target, IReadOnlyList<string> existingFolders)
        {
            string folder = target.Split('/')[1];
            string? existing = existingFolders.FirstOrDefault(name => string.Equals(name, folder, StringComparison.OrdinalIgnoreCase));

            return existing == null ? target : target.Replace(folder, existing);
        }

        private static TorrentFileDto MapToDto(MediaFileEntry file)
        {
            EpisodeSuggestion? suggestion = MediaNameBuilder.SuggestEpisode(Path.GetFileName(file.Path));

            return new TorrentFileDto(file.Path, file.SizeBytes, GetKind(file.Path),
                                      suggestion?.Season, suggestion?.Episode, suggestion?.EpisodeEnd);
        }
    }
}
