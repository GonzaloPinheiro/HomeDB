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
    //Organizador de medios: de momento solo consulta lo descargado y las series que ya existen
    public class MediaOrganizerService
    {
        private static readonly string[] VideoExtensions = { ".mkv", ".mp4", ".avi", ".m4v", ".mov", ".ts", ".webm" };
        private static readonly string[] SubtitleExtensions = { ".srt", ".ass", ".ssa", ".vtt" };

        //"sample-x", "x-sample" o "x.trailer", pero no "Trailer Park Boys"
        private static readonly Regex ExtraPattern = new Regex(
            @"^sample(?![a-z])|(?<![a-z])(sample|trailer)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        //Variables y objetos globales
        private readonly ITorrentRepository _torrentRepository;
        private readonly IStorageLocationResolver _locationResolver;
        private readonly IMediaStorage _mediaStorage;

        //Constructores
        public MediaOrganizerService(ITorrentRepository torrentRepository, IStorageLocationResolver locationResolver, IMediaStorage mediaStorage)
        {
            _torrentRepository = torrentRepository;
            _locationResolver = locationResolver;
            _mediaStorage = mediaStorage;
        }

        /// <summary>
        /// Devuelve los archivos de un torrent terminado. Quien tiene el módulo Torrents los ve todos.
        /// </summary>
        /// <exception cref="TorrentNotFoundException">No existe el torrent.</exception>
        /// <exception cref="TorrentInvalidPhaseException">El torrent no ha terminado.</exception>
        /// <exception cref="MediaItemNotFoundException">Sus archivos ya no están.</exception>
        public async Task<IReadOnlyList<TorrentFileDto>> GetTorrentFilesAsync(int torrentId, CancellationToken cToken)
        {
            //Obtener el torrent por su id
            Torrent torrent = await _torrentRepository.GetByIdAsync(torrentId, cToken)
                ?? throw new TorrentNotFoundException(torrentId);

            //Solo los torrents descargados tienen archivos organizables
            if (torrent.Phase != TorrentPhase.Downloaded)
                throw new TorrentInvalidPhaseException(torrentId, torrent.Phase, "organized");

            //De ResultPath solo vale el nombre: la ruta completa queda antigua si el disco cambia de punto de montaje
            string? name = Path.GetFileName(torrent.ResultPath);
            if (string.IsNullOrEmpty(name))
                throw new MediaItemNotFoundException(torrentId);

            //Listar los archivos que hay en la carpeta final del torrent
            IReadOnlyList<MediaFileEntry> files = _mediaStorage.ListFiles(
                torrent.DestinationLocationKey, Path.Combine(TorrentFinalizerService.DestinationFolderName, name));

            if (files.Count == 0)
                throw new MediaItemNotFoundException(torrentId);

            return files.Select(MapToDto).ToList();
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

        private static TorrentFileDto MapToDto(MediaFileEntry file)
        {
            EpisodeSuggestion? suggestion = MediaNameBuilder.SuggestEpisode(Path.GetFileName(file.Path));

            return new TorrentFileDto(file.Path, file.SizeBytes, GetKind(file.Path),
                                      suggestion?.Season, suggestion?.Episode, suggestion?.EpisodeEnd);
        }
    }
}
