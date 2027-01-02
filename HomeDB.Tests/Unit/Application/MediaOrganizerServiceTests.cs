using HomeDB.Application.Services;
using HomeDB.Domain.Common.Enums;

namespace HomeDB.Tests.Unit.Application
{
    //Tests unitarios de MediaOrganizerService: tipo de cada archivo. Las consultas se prueban en MediaEndpointTests.
    public sealed class MediaOrganizerServiceTests
    {
        [Theory]
        [InlineData("Dark.S01E01.MKV", MediaFileKind.Video)]
        [InlineData("Trailer Park Boys S01E01.mkv", MediaFileKind.Video)]
        [InlineData("Subs/Dark.es.srt", MediaFileKind.Subtitle)]
        [InlineData("sample.mkv", MediaFileKind.Extra)]
        [InlineData("Extras/matrix-sample.mkv", MediaFileKind.Extra)]
        [InlineData("Matrix_Trailer.mp4", MediaFileKind.Extra)]
        [InlineData("info.nfo", MediaFileKind.Other)]
        [InlineData("sin-extension", MediaFileKind.Other)]
        public void GetKind_UsesExtensionAndName(string path, MediaFileKind expected)
        {
            Assert.Equal(expected, MediaOrganizerService.GetKind(path));
        }
    }
}
