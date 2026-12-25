namespace HomeDB.Application.DTOs
{
    //Resultado de una pasada de finalización de torrents (mover lo descargado a su destino).
    //PendingCount: los que siguen en Moving al terminar la pasada (por ejemplo, porque el disco de destino no está).
    //Warning: aviso no fatal de la pasada (disco ausente, sin espacio, error de lectura/escritura); null si no hubo.
    public record TorrentFinalizeResult(int PendingCount, int Moved, int Failed, string? Warning)
    {
        public bool HasChanges => Moved > 0 || Failed > 0;
    }
}
