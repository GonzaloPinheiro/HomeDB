using HomeDB.Domain.Common.RecordsInfrastructure;

namespace HomeDB.Domain.Interfaces.Services
{
    /// <summary>
    /// Mueve lo descargado por un torrent del disco de descargas a su ubicación de destino sin dejar nunca un resultado
    /// a medias con el nombre definitivo. Se puede llamar de nuevo tras una caída: si ya estaba copiado lo reconoce
    /// y solo termina de limpiar.
    /// </summary>
    public interface ITorrentResultMover
    {
        /// <summary>
        /// Mueve el origen a la carpeta de destino y devuelve la ruta final. Pasos: comprobar que el origen existe y está dentro
        /// de la carpeta de descargas permitida, comprobar la disponibilidad de los dos discos (antes de crear nada),
        /// elegir un nombre libre, y renombrar (mismo disco) o copiar a un ".partial", verificar, renombrar y borrar el origen.
        /// </summary>
        /// <param name="request">Qué mover y adónde.</param>
        /// <param name="ensureSpaceAsync">Se llama con los bytes a copiar, solo si hace falta copiar (distinto disco y no copiado ya),
        /// antes de escribir nada. Debe lanzar StorageLocationFullException si no caben.</param>
        /// <param name="cToken">Cancelación (apagado de la app).</param>
        /// <exception cref="HomeDB.Domain.Exceptions.StorageLocationUnavailableException">Alguno de los dos discos no está disponible.</exception>
        /// <exception cref="HomeDB.Domain.Exceptions.StorageLocationFullException">No caben en el destino.</exception>
        /// <exception cref="HomeDB.Domain.Exceptions.TorrentSourceUnusableException">El origen no existe o está fuera de lo permitido.</exception>
        Task<TorrentMoveOutcome> MoveAsync(TorrentMoveRequest request, Func<long, CancellationToken, Task> ensureSpaceAsync,
                                           CancellationToken cToken);
    }
}
