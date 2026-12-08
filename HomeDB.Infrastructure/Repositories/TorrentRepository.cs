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

        //Retorna todos los torrents, del más reciente al más antiguo
        public async Task<List<Torrent>> GetAllAsync(CancellationToken cToken)
        {
            return await _context.Torrents
                .AsNoTracking()
                .OrderByDescending(t => t.CreatedAt)
                .ToListAsync(cToken);
        }
        #endregion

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
