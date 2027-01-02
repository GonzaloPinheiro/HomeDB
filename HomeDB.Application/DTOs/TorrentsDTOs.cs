using System.ComponentModel.DataAnnotations;
using HomeDB.Domain.Common.Enums;

namespace HomeDB.Application.DTOs
{
    //DTO para añadir una descarga a partir de un enlace magnet
    public class AddMagnetRequestDto
    {
        public string Magnet { get; set; } = string.Empty;
    }

    //DTO para la respuesta con los datos de un torrent. Progress, SizeBytes y DownloadSpeedBytes son la lectura en vivo del motor (solo en memoria):
    //Progress de 0 a 1, SizeBytes (null hasta tener metadatos) y DownloadSpeedBytes por segundo. Son null si el torrent no está
    //descargando o no hay lectura (cola, API recién reiniciada, motor sin respuesta).
    //OrganizedPath es la carpeta donde se organizó, relativa a la ubicación de destino (null si aún no se ha organizado nada).
    public record TorrentResponseDto(int Id, string InfoHash, string Name, TorrentType Type, 
        TorrentPhase Phase, string DestinationLocationKey, string? ErrorMessage, int OwnerId, 
        DateTime CreatedAt, DateTime UpdatedAt, double? Progress = null, long? SizeBytes = null, long? DownloadSpeedBytes = null,
        string? OrganizedPath = null);

    //DTO con los parámetros de paginación para listar torrents (clase: es lo que recibe el controller)
    public class GetTorrentsRequestDto
    {
        [Range(1, int.MaxValue)]
        public int Page { get; set; } = 1;
        [Range(1, 200)]
        public int PageSize { get; set; } = 50;
    }

    //DTO para la respuesta con una página de torrents
    public record GetTorrentsResponseDto(IEnumerable<TorrentResponseDto> Items, int TotalCount, int Page, int PageSize, int TotalPages);
}
