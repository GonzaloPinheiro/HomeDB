using HomeDB.Domain.Entities;
using HomeDB.Domain.Interfaces.Repositories;

namespace HomeDB.Tests.Unit.Application
{
    //Repositorio de ficheros para los tests de torrents: ninguna ubicación que usan tiene MaxUsedBytes, así que no
    //debería consultarse
    internal sealed class UnusedFileItemRepository : IFileItemRepository
    {
        public Task<long> GetUsedBytesByLocationAsync(string locationKey, CancellationToken cToken) => throw new NotSupportedException();
        public Task AddAsync(FileItem fileItem, CancellationToken cToken) => throw new NotSupportedException();
        public Task<FileItem?> GetByIdAsync(int id, CancellationToken cToken, bool asNoTracking = true) => throw new NotSupportedException();
        public Task<(IEnumerable<FileItem> Items, int TotalCount)> SearchFileAsync(string? fileName, int ownerId, int? folderId, string? contentType,
            long? minSizeBytes, long? maxSizeBytes, DateTime? uploadedFrom, DateTime? uploadedTo, int pageNumber, int pageSize, CancellationToken cToken)
            => throw new NotSupportedException();
        public Task<IEnumerable<FileItem>> GetByOwnerAndFolderAsync(int ownerId, int? folderId, CancellationToken cToken) => throw new NotSupportedException();
        public Task<(int TotalFiles, long TotalSizeBytes, int TotalFolders)> GetUserStatsAsync(int ownerId, CancellationToken cToken) => throw new NotSupportedException();
        public void DeleteFile(FileItem fileItem) => throw new NotSupportedException();
        public Task<bool> UserHasFilesAsync(int ownerId, CancellationToken cToken) => throw new NotSupportedException();
        public Task SaveChangesAsync(CancellationToken cToken) => throw new NotSupportedException();
    }
}
