using HomeDB.Domain.Common.Enums;
using HomeDB.Domain.Entities;
using HomeDB.Domain.Interfaces.Repositories;
using HomeDB.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace HomeDB.Infrastructure.Repositories
{
    public class TorrentRepository : ITorrentRepository
    {
        //Variables y objetos globales
        private readonly AppDbContext _context;

        //Constructores
        public TorrentRepository(AppDbContext context)
        {
            _context = context;
        }

        //Agregar un nuevo torrent a la base de datos
        public async Task AddAsync(Torrent torrent, CancellationToken cToken)
        {
            await _context.Torrents.AddAsync(torrent, cToken);
        }

        #region Getters
        //Busca el torrent por su id
        public async Task<Torrent?> GetByIdAsync(int id, CancellationToken cToken, bool asNoTracking = true)
        {
            IQueryable<Torrent> query = _context.Torrents;

            //Aplicar AsNoTracking si se especifica
            if (asNoTracking)
                query = query.AsNoTracking();

            return await query.FirstOrDefaultAsync(t => t.Id == id, cToken);
        }

        //Busca el torrent por su infohash
        public async Task<Torrent?> GetByInfoHashAsync(string infoHash, CancellationToken cToken, bool asNoTracking = true)
        {
            IQueryable<Torrent> query = _context.Torrents;

            //Aplicar AsNoTracking si se especifica
            if (asNoTracking)
                query = query.AsNoTracking();

            return await query.FirstOrDefaultAsync(t => t.InfoHash == infoHash, cToken);
        }

        //Retorna una página de torrents, del más reciente al más antiguo, junto con el total
        public async Task<(IEnumerable<Torrent> Items, int TotalCount)> GetTorrentsAsync(int page, int pageSize, CancellationToken cToken)
        {
            IQueryable<Torrent> query = _context.Torrents.AsNoTracking();

            //Obtener total count antes de aplicar paginación
            int totalCount = await query.CountAsync(cToken);

            //Aplicar orden, paginación y ejecutar consulta. El Id desempata torrents creados en el mismo instante
            //para que una página no repita ni se salte elementos.
            IEnumerable<Torrent> items = await query
                .OrderByDescending(t => t.CreatedAt)
                .ThenByDescending(t => t.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(cToken);

            return (items, totalCount);
        }

        //Torrents que debe revisar la reconciliación con el motor (con seguimiento: el servicio los modifica)
        public Task<List<Torrent>> GetForReconciliationAsync(IReadOnlyCollection<string> engineInfoHashes, CancellationToken cToken)
        {
            string[] hashes = engineInfoHashes.ToArray();

            return _context.Torrents
                .Where(t => t.Phase == TorrentPhase.Queued || t.Phase == TorrentPhase.Downloading || t.Phase == TorrentPhase.Cancelled
                            || hashes.Contains(t.InfoHash))
                .OrderBy(t => t.Id)
                .ToListAsync(cToken);
        }

        //Torrents en una fase concreta (con seguimiento: el servicio los modifica). El más antiguo primero
        public Task<List<Torrent>> GetByPhaseAsync(TorrentPhase phase, CancellationToken cToken)
        {
            return _context.Torrents
                .Where(t => t.Phase == phase)
                .OrderBy(t => t.UpdatedAt)
                .ThenBy(t => t.Id)
                .ToListAsync(cToken);
        }
        #endregion

        //Comprueba si un usuario tiene torrents asociados en la base de datos
        public Task<bool> UserHasTorrentsAsync(int ownerId, CancellationToken cToken)
        {
            return _context.Torrents.AnyAsync(t => t.OwnerId == ownerId, cToken);
        }

        //Elimina el torrent de la base de datos
        public void Delete(Torrent torrent)
        {
            _context.Torrents.Remove(torrent);
        }

        //Confirma los cambios sobre la base de datos
        public async Task SaveChangesAsync(CancellationToken cToken)
        {
            await _context.SaveChangesAsync(cToken);
        }
    }
}
