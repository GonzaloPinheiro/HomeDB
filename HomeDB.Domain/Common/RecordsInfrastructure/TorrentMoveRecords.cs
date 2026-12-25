namespace HomeDB.Domain.Common.RecordsInfrastructure
{
    /// <summary>
    /// Qué mover y adónde. SourcePath es lo que dio el motor (archivo o carpeta) y debe estar dentro de AllowedSourceRoot.
    /// DestinationParentPath es la carpeta donde se colocará (se crea si falta, tras comprobar que el disco es el correcto).
    /// Si los dos discos son distintos se copia y se borra el origen; si son el mismo, se renombra.
    /// </summary>
    public record TorrentMoveRequest(string SourcePath, string AllowedSourceRoot, string SourceDiskKey,
                                     string DestinationParentPath, string DestinationDiskKey, string InfoHash);

    /// <summary>
    /// Resultado de mover. FinalPath es la ruta definitiva. SourceRemoved es false si lo copiado está bien pero no se
    /// pudo borrar el origen (queda ocupando espacio en el disco de descargas).
    /// </summary>
    public record TorrentMoveOutcome(string FinalPath, bool SourceRemoved);
}
