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
        public void MoveFiles_MovesAndRemovesTheEmptyFolders()
        {
            WriteFile("torrents/Dark/Subs/e01.srt", 3);
            WriteFile("torrents/Dark/info.nfo", 1);

            _storage.MoveFiles("media", "torrents/Dark", new[] { new MediaFileMove("Subs/e01.srt", "series/Dark/Season 01/e01.srt") });

            Assert.True(_storage.Exists("media", "series/Dark/Season 01/e01.srt"));
            Assert.False(_storage.Exists("media", "torrents/Dark/Subs"));
            Assert.True(_storage.Exists("media", "torrents/Dark/info.nfo"));
        }

        [Fact]
        public void MoveFiles_SingleFile_KeepsTheTorrentsFolder()
        {
            WriteFile("torrents/matrix.mkv", 7);

            _storage.MoveFiles("media", "torrents/matrix.mkv", new[] { new MediaFileMove("matrix.mkv", "peliculas/Matrix/Matrix.mkv") });

            Assert.True(_storage.Exists("media", "peliculas/Matrix/Matrix.mkv"));
            Assert.True(_storage.Exists("media", "torrents"));
            Assert.False(_storage.Exists("media", "torrents/matrix.mkv"));
        }

        [Fact]
        public void MoveFiles_WhenOneFails_PutsTheOthersBackAndNeverOverwrites()
        {
            WriteFile("torrents/Dark/a.mkv", 1);
            WriteFile("torrents/Dark/b.mkv", 2);
            WriteFile("series/Ocupada/b.mkv", 9);

            Assert.Throws<IOException>(() => _storage.MoveFiles("media", "torrents/Dark", new[]
            {
                new MediaFileMove("a.mkv", "series/Nueva/a.mkv"),
                new MediaFileMove("b.mkv", "series/Ocupada/b.mkv")
            }));

            Assert.Equal(new[] { new MediaFileEntry("a.mkv", 1), new MediaFileEntry("b.mkv", 2) }, _storage.ListFiles("media", "torrents/Dark"));
            Assert.Equal(new[] { "Ocupada" }, _storage.ListFolders("media", "series"));
            Assert.Equal(9, Assert.Single(_storage.ListFiles("media", "series/Ocupada")).SizeBytes);
        }

        [Fact]
        public void DeleteFiles_DeletesOnlyThoseAndRemovesTheEmptyFolders()
        {
            WriteFile("torrents/Dark/e01.mkv", 1);
            WriteFile("torrents/Dark/Sample/sample.mkv", 1);

            _storage.DeleteFiles("media", "torrents/Dark", new[] { "Sample/sample.mkv" });

            Assert.False(_storage.Exists("media", "torrents/Dark/Sample"));
            Assert.Equal("e01.mkv", Assert.Single(_storage.ListFiles("media", "torrents/Dark")).Path);
        }

        [Fact]
        public void DeleteDownload_DeletesFolderOrFile_AndNothingElse()
        {
            WriteFile("torrents/Dark/Subs/e01.srt", 1);
            WriteFile("torrents/matrix.mkv", 1);
            WriteFile("torrents/Otro/otro.mkv", 1);

            _storage.DeleteDownload("media", "torrents/Dark");
            _storage.DeleteDownload("media", "torrents/matrix.mkv");
            _storage.DeleteDownload("media", "torrents/no-existe");

            Assert.Equal("Otro/otro.mkv", Assert.Single(_storage.ListFiles("media", "torrents")).Path);
        }

        [Fact]
        public void WithoutTheDisk_Throws()
        {
            File.Delete(MarkerPath);

            Assert.Throws<StorageLocationUnavailableException>(() => _storage.ListFiles("media", "torrents/Dark"));
            Assert.Throws<StorageLocationUnavailableException>(() => _storage.ListFolders("media", "series"));
            Assert.Throws<StorageLocationUnavailableException>(
                () => _storage.MoveFiles("media", "torrents/Dark", new[] { new MediaFileMove("a.mkv", "series/a.mkv") }));
            Assert.Throws<StorageLocationUnavailableException>(() => _storage.DeleteFiles("media", "torrents/Dark", new[] { "a.mkv" }));
            Assert.Throws<StorageLocationUnavailableException>(() => _storage.DeleteDownload("media", "torrents/Dark"));
            Assert.False(Directory.Exists(Path.Combine(_root, "media")));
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
