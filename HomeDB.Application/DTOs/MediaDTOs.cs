using HomeDB.Domain.Common.Enums;

namespace HomeDB.Application.DTOs
{
    //DTO para la respuesta con un archivo de un torrent terminado. Season, Episode y EpisodeEnd son la sugerencia que sale del nombre.
    public record TorrentFileDto(string Path, long SizeBytes, MediaFileKind Kind, int? Season, int? Episode, int? EpisodeEnd);

    //DTO para la respuesta con una serie ya organizada
    public record SeriesDto(string Title, int Year, int? TmdbId);
}
