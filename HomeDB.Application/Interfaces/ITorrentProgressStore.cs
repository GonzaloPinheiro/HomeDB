using HomeDB.Application.DTOs;

namespace HomeDB.Application.Interfaces
{
    /// <summary>
    /// Foto en memoria de la última lectura del motor de descargas (progreso, velocidad y tamaño de cada torrent en curso).
    /// La escribe el reconciliador en cada pasada y la lee la API al listar torrents. No se guarda en la base de datos:
    /// si la API se reinicia o el motor no responde, queda vacía hasta la siguiente lectura correcta.
    /// </summary>
    public interface ITorrentProgressStore
    {
        /// <summary>
        /// Devuelve la última lectura de un torrent, o null si no hay (no está en curso, el motor aún no lo ha listado
        /// o la última pasada falló).
        /// </summary>
        /// <param name="torrentId">Id del torrent en la base de datos.</param>
        TorrentLiveStatus? Get(int torrentId);

        /// <summary>
        /// Sustituye toda la foto por la de la pasada que acaba de terminar. Es atómico: quien lea ve la foto anterior
        /// completa o la nueva completa, nunca una mezcla.
        /// </summary>
        /// <param name="snapshot">Lectura de cada torrent en curso, por id de torrent.</param>
        void Replace(IReadOnlyDictionary<int, TorrentLiveStatus> snapshot);

        /// <summary>
        /// Vacía la foto. Se usa cuando el motor no responde, para no mostrar un progreso que ya no es real.
        /// </summary>
        void Clear();
    }
}
