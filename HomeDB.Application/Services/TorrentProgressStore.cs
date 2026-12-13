using HomeDB.Application.DTOs;
using HomeDB.Application.Interfaces;

namespace HomeDB.Application.Services
{
    //Se registra como singleton: lo escribe el reconciliador (una pasada cada pocos segundos) y lo leen las peticiones de la API
    public class TorrentProgressStore : ITorrentProgressStore
    {
        private static readonly IReadOnlyDictionary<int, TorrentLiveStatus> Empty = new Dictionary<int, TorrentLiveStatus>();

        //La foto es inmutable: se sustituye entera por otra, nunca se modifica. Así los lectores no necesitan bloqueos
        private volatile IReadOnlyDictionary<int, TorrentLiveStatus> _snapshot = Empty;

        /// <inheritdoc />
        public TorrentLiveStatus? Get(int torrentId)
        {
            return _snapshot.TryGetValue(torrentId, out TorrentLiveStatus? status) ? status : null;
        }

        /// <inheritdoc />
        public void Replace(IReadOnlyDictionary<int, TorrentLiveStatus> snapshot)
        {
            //Se copia: quien llama no puede cambiarla después por debajo de los lectores
            _snapshot = new Dictionary<int, TorrentLiveStatus>(snapshot);
        }

        /// <inheritdoc />
        public void Clear()
        {
            _snapshot = Empty;
        }
    }
}
