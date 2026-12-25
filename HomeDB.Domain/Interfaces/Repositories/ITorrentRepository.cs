using HomeDB.Domain.Common.Enums;
using HomeDB.Domain.Entities;

namespace HomeDB.Domain.Interfaces.Repositories
{
    public interface ITorrentRepository
    {
        /// <summary>
        /// Agrega un nuevo torrent a la base de datos
        /// </summary>
        Task AddAsync(Torrent torrent, CancellationToken cToken);

        /// <summary>
        /// Busca un torrent por su Id. Retorna null si no se encuentra
        /// </summary>
        Task<Torrent?> GetByIdAsync(int id, CancellationToken cToken, bool asNoTracking = true);

        /// <summary>
        /// Busca un torrent por su infohash. Retorna null si no se encuentra
        /// </summary>
        Task<Torrent?> GetByInfoHashAsync(string infoHash, CancellationToken cToken, bool asNoTracking = true);

        /// <summary>
        /// Retorna una página de torrents, del más reciente al más antiguo, junto con el total de torrents.
        /// La primera página es la 1.
        /// </summary>
        Task<(IEnumerable<Torrent> Items, int TotalCount)> GetTorrentsAsync(int page, int pageSize, CancellationToken cToken);

        /// <summary>
        /// Retorna, con seguimiento de cambios, los torrents que necesita revisar el servicio de reconciliación: los que están
        /// en cola, descargando o cancelados, más cualquiera (en la fase que esté) cuyo infohash esté en la lista recibida.
        /// </summary>
        Task<List<Torrent>> GetForReconciliationAsync(IReadOnlyCollection<string> engineInfoHashes, CancellationToken cToken);

        /// <summary>
        /// Retorna, con seguimiento de cambios, los torrents que están en la fase indicada, del que lleva más tiempo en ella al más reciente.
        /// </summary>
        Task<List<Torrent>> GetByPhaseAsync(TorrentPhase phase, CancellationToken cToken);

        /// <summary>
        /// Comprueba si el usuario tiene torrents asociados en la base de datos
        /// </summary>
        Task<bool> UserHasTorrentsAsync(int ownerId, CancellationToken cToken);

        /// <summary>
        /// Elimina el torrent recibido como parámetro de la base de datos
        /// </summary>
        void Delete(Torrent torrent);

        /// <summary>
        /// Confirma los cambios sobre la base de datos
        /// </summary>
        Task SaveChangesAsync(CancellationToken cToken);
    }
}
