namespace HomeDB.Domain.Common.RecordsInfrastructure
{
    //Archivo que hay que mover. From es relativa a la descarga y To, a la ubicación de medios. Las dos usan '/'.
    public record MediaFileMove(string From, string To);
}
