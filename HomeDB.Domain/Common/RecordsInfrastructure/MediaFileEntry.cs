namespace HomeDB.Domain.Common.RecordsInfrastructure
{
    //Archivo encontrado en la ubicación de medios. Path es relativa a la carpeta listada y usa '/'.
    public record MediaFileEntry(string Path, long SizeBytes);
}
