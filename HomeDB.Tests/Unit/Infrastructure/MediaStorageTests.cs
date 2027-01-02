using HomeDB.Application.Options;
using HomeDB.Domain.Common;
using HomeDB.Domain.Common.RecordsInfrastructure;
using HomeDB.Domain.Exceptions;
using HomeDB.Infrastructure.Storage;
using Microsoft.Extensions.Options;

namespace HomeDB.Tests.Unit.Infrastructure
{
    //Tests unitarios de MediaStorage con una carpeta temporal que hace de disco.
    public sealed class MediaStorageTests : IDisposable
    {
        private const string DiskKey = "media-disk";

        private readonly string _root = Path.Combine(Path.GetTempPath(), "HomeDB.Tests", Guid.NewGuid().ToString());
        private readonly MediaStorage _storage;

        public MediaStorageTests()
        {
            IOptions<StorageOptions> options = Options.Create(new StorageOptions
            {
                Disks = new List<DiskOptions>
                {
                    new DiskOptions
                    {
                        Key = DiskKey, Path = _root,
                        Locations = new List<StorageLocationOptions>
                        {
                            new StorageLocationOptions { Key = "media", Usage = LocationUsage.Media, IsDefault = true, SubPath = "media" }
                        }
                    }
                }
            });

            Directory.CreateDirectory(_root);
            File.WriteAllText(MarkerPath, DiskKey);
            _storage = new MediaStorage(new StorageLocationResolver(options), new StorageAvailabilityService(options));
        }

        private string MarkerPath => Path.Combine(_root, StorageAvailabilityService.MarkerFileName);

        [Fact]
        public void ListFiles_Folder_ReturnsRelativePathsOfEveryLevel()
        {
            WriteFile("torrents/Dark/e01.mkv", 10);
            WriteFile("torrents/Dark/Subs/e01.srt", 3);
            WriteFile("torrents/Otro/otro.mkv", 5);

            Assert.Equal(new[] { new MediaFileEntry("e01.mkv", 10), new MediaFileEntry("Subs/e01.srt", 3) },
                         _storage.ListFiles("media", "torrents/Dark"));
        }

        [Fact]
        public void ListFiles_SingleFile_ReturnsTheFile()
        {
            WriteFile("torrents/matrix.mkv", 7);

            Assert.Equal(new[] { new MediaFileEntry("matrix.mkv", 7) }, _storage.ListFiles("media", "torrents/matrix.mkv"));
        }

        [Fact]
        public void ListFolders_ReturnsOnlyTheDirectFolders()
        {
            WriteFile("series/Dark (2017)/Season 01/e01.mkv", 1);
            WriteFile("series/suelto.mkv", 1);

            Assert.Equal(new[] { "Dark (2017)" }, _storage.ListFolders("media", "series"));
        }

        [Fact]
        public void MissingFolder_ReturnsEmpty()
        {
            Assert.Empty(_storage.ListFiles("media", "torrents/nada"));
            Assert.Empty(_storage.ListFolders("media", "series"));
        }

        [Fact]
        public void WithoutTheDisk_Throws()
        {
            File.Delete(MarkerPath);

            Assert.Throws<StorageLocationUnavailableException>(() => _storage.ListFiles("media", "torrents/Dark"));
            Assert.Throws<StorageLocationUnavailableException>(() => _storage.ListFolders("media", "series"));
        }

        public void Dispose()
        {
            Directory.Delete(_root, recursive: true);
        }

        private void WriteFile(string relativePath, int size)
        {
            string path = Path.Combine(_root, "media", relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, new byte[size]);
        }
    }
}
