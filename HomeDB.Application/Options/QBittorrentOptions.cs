using System.ComponentModel.DataAnnotations;

namespace HomeDB.Application.Options
{
    //Conexión con el qBittorrent que descarga los torrents (API web de qBittorrent, solo accesible dentro de la red de Docker).
    //Si Enabled es false no se exige nada más: la API arranca sin qBittorrent y los torrents se quedan en cola.
    public sealed class QBittorrentOptions : IValidatableObject
    {
        //Nombre de la sección en la configuración
        public const string SectionName = "Torrents:QBittorrent";

        public bool Enabled { get; set; } = false;

        //Dirección base de la API de qBittorrent. En Docker es el nombre del servicio del compose.
        public string BaseUrl { get; set; } = "http://qbittorrent:8080";

        public string Username { get; set; } = "admin";

        //Nunca va en appsettings.json: llega por variable de entorno (Torrents__QBittorrent__Password).
        public string Password { get; set; } = string.Empty;

        //Clave de la ubicación (en el M.2) donde qBittorrent descarga. Su carpeta "downloading" es la ruta de guardado.
        public string DownloadLocationKey { get; set; } = "torrents";

        //Cada cuántos segundos se reconcilia la base de datos con qBittorrent: con descargas en cola o en curso, y sin ellas.
        [Range(1, 3600)]
        public int ActivePollSeconds { get; set; } = 5;

        [Range(1, 3600)]
        public int IdlePollSeconds { get; set; } = 30;

        //Nota: no se puede hacer con [Required] porque solo se exige cuando Enabled es true.
        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (!Enabled)
                yield break;

            if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out Uri? uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                yield return new ValidationResult(
                    "Torrents:QBittorrent:BaseUrl debe ser una URL http o https absoluta.", new[] { nameof(BaseUrl) });
            }

            if (string.IsNullOrWhiteSpace(Username))
            {
                yield return new ValidationResult(
                    "Torrents:QBittorrent:Username es obligatorio cuando qBittorrent está habilitado.", new[] { nameof(Username) });
            }

            if (string.IsNullOrWhiteSpace(DownloadLocationKey))
            {
                yield return new ValidationResult(
                    "Torrents:QBittorrent:DownloadLocationKey es obligatorio cuando qBittorrent está habilitado.", new[] { nameof(DownloadLocationKey) });
            }

            if (string.IsNullOrWhiteSpace(Password))
            {
                yield return new ValidationResult(
                    "Torrents:QBittorrent:Password es obligatorio cuando qBittorrent está habilitado.", new[] { nameof(Password) });
            }
        }
    }
}
