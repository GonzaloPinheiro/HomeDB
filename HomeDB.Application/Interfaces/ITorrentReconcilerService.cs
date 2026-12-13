using HomeDB.Application.DTOs;
using HomeDB.Domain.Exceptions;

namespace HomeDB.Application.Interfaces
{
    public interface ITorrentReconcilerService
    {
        /// <summary>
        /// Una pasada: hace que el motor de descargas coincida con la base de datos, que es la fuente de verdad.
        /// Los torrents en cola se añaden al motor, los cancelados se quitan (con sus datos parciales), los terminados pasan
        /// a Downloaded, los que fallan o desaparecen del motor pasan a Failed, y lo que el motor tenga con la etiqueta de
        /// HomeDB sin fila en la base de datos se quita. Cada cambio se guarda al hacerlo.
        /// </summary>
        /// <exception cref="TorrentEngineException">El motor no está habilitado o no responde: no se cambia nada más.</exception>
        /// <exception cref="TorrentEngineAuthenticationException">El motor rechazó las credenciales o bloqueó la IP.</exception>
        Task<TorrentReconcileResult> ReconcileAsync(CancellationToken cToken);
    }
}
