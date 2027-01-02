using HomeDB.Domain.Common.Enums;

namespace HomeDB.Domain.Entities
{
    //Representa una descarga de torrent. Guarda solo lo que el motor de descargas no sabe: el progreso, la velocidad y los peers se leen en vivo.
    public class Torrent
    {
        public int Id { get; set; } //PK
        public string InfoHash { get; set; } = string.Empty; // Identidad del torrent (40 caracteres hexadecimales en minúsculas). Único
        public string Name { get; set; } = string.Empty; // Nombre para mostrar
        public TorrentType Type { get; set; } // Tipo de contenido.
        public string DestinationLocationKey { get; set; } = string.Empty; // Clave de la ubicación (Storage:Disks[].Locations[]) a la que irá el resultado
        public TorrentPhase Phase { get; set; } = TorrentPhase.Queued; // Fase actual
        public string? Magnet { get; set; } // Enlace magnet con el que se añadió (null si se añadió con un .torrent)
        public string? TorrentFilePath { get; set; } // Ruta del .torrent guardado (null si se añadió con un magnet)
        public string? ResultPath { get; set; } // Ruta del resultado cuando termina la descarga
        public string? OrganizedPath { get; set; } // Carpeta donde se organizó, relativa a la ubicación (p. ej. "series/Dark (2017)"). Si fueron varias, la última
        public string? ErrorMessage { get; set; } // Motivo del fallo cuando la fase es Failed
        public int OwnerId { get; set; } // Id del usuario que añadió el torrent
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow; // Fecha y hora en que se añadió
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow; // Fecha y hora del último cambio de fase

        //Navigation properties
        public User? Owner { get; set; } // Navigation property hacia el usuario que lo añadió
    }
}
