using System.ComponentModel.DataAnnotations;
using HomeDB.Domain.Common.Enums;

namespace HomeDB.Application.DTOs
{
    //DTO para añadir una descarga a partir de un enlace magnet
    public class AddMagnetRequestDto
    {
        public string Magnet { get; set; } = string.Empty;
    }

    //DTO para la respuesta con los datos guardados de un torrent
    public record TorrentResponseDto(int Id, string InfoHash, string Name, TorrentType Type, 
        TorrentPhase Phase, string DestinationLocationKey, string? ErrorMessage, int OwnerId, 
        DateTime CreatedAt, DateTime UpdatedAt);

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
