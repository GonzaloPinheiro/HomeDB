namespace HomeDB.Application.DTOs
{
    /// <summary>
    /// Resultado de una pasada de reconciliación con el motor de descargas. ActiveCount es lo que queda en cola o descargando
    /// al terminar (el servicio en segundo plano usa ese dato para elegir el intervalo). Warning es un aviso no fatal
    /// (por ejemplo, el disco de descargas no disponible, que deja los torrents en cola); null si no hubo ninguno.
    /// </summary>
    public record TorrentReconcileResult(int ActiveCount, int Added, int Completed, int Failed, int RemovedFromEngine, string? Warning)
    {
        public bool HasChanges => Added > 0 || Completed > 0 || Failed > 0 || RemovedFromEngine > 0;
    }
}
