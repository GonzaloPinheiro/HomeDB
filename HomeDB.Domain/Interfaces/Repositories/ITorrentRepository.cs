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
        /// Retorna todos los torrents, del más reciente al más antiguo
        /// </summary>
        Task<List<Torrent>> GetAllAsync(CancellationToken cToken);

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
