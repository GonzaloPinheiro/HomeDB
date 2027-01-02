using HomeDB.Domain.Common.Enums;

namespace HomeDB.Application.DTOs
{
    //DTO para la respuesta con un archivo de un torrent terminado. Season, Episode y EpisodeEnd son la sugerencia que sale del nombre.
    public record TorrentFileDto(string Path, long SizeBytes, MediaFileKind Kind, int? Season, int? Episode, int? EpisodeEnd);

    //DTO para la respuesta con una serie ya organizada
    public record SeriesDto(string Title, int Year, int? TmdbId);

    //DTO para organizar archivos de un torrent terminado. Lo que no va en Files ni en Delete se queda donde está.
    public class OrganizeTorrentRequestDto
    {
        public MediaType Type { get; set; }
        public string Title { get; set; } = string.Empty;
        public int Year { get; set; }
        public int? TmdbId { get; set; }
        public string? VersionLabel { get; set; } //Solo películas: distingue dos versiones de la misma
        public List<OrganizeFileDto> Files { get; set; } = new List<OrganizeFileDto>();
        public List<string> Delete { get; set; } = new List<string>(); //Archivos que se borran. Puede ir sin Files, y entonces sobra lo demás
    }

    //Archivo que se organiza. Season y Episode son obligatorios en las series, y Language en los subtítulos.
    public class OrganizeFileDto
    {
        public string Path { get; set; } = string.Empty; //Tal como la devuelve la lista de archivos del torrent
        public int? Season { get; set; }
        public int? Episode { get; set; }
        public int? EpisodeEnd { get; set; }
        public string? Language { get; set; }
        public bool Forced { get; set; }
        public bool Sdh { get; set; }
    }

    //DTO para la respuesta de la vista previa. Exists indica que el destino está ocupado: así no se podría organizar.
    public record OrganizePreviewDto(string From, string To, bool Exists);

    //DTO para la respuesta tras organizar: fase en la que queda el torrent y archivos que siguen en su carpeta
    public record OrganizeResultDto(TorrentPhase Phase, IReadOnlyList<TorrentFileDto> RemainingFiles);
}
