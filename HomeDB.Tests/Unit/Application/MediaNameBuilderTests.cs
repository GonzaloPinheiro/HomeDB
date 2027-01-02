using HomeDB.Application.Services;
using HomeDB.Domain.Exceptions;

namespace HomeDB.Tests.Unit.Application
{
    //Tests unitarios de MediaNameBuilder: nombres de películas, capítulos y subtítulos, saneado y sugerencia de capítulo.
    public sealed class MediaNameBuilderTests
    {
        [Fact]
        public void Movie_UsesTheSameNameForFolderAndFile()
        {
            Assert.Equal("peliculas/Matrix (1999)/Matrix (1999).mkv", MediaNameBuilder.Movie("Matrix", 1999, ".MKV"));
        }

        [Fact]
        public void Movie_WithTmdbIdAndVersion_KeepsTheFolderNameAsPrefix()
        {
            string path = MediaNameBuilder.Movie("Matrix", 1999, ".mkv", tmdbId: 603, versionLabel: "1080p");

            Assert.Equal("peliculas/Matrix (1999) [tmdbid-603]/Matrix (1999) [tmdbid-603] - 1080p.mkv", path);
        }

        [Fact]
        public void Movie_Subtitle_AddsLanguageAndFlags()
        {
            string path = MediaNameBuilder.Movie("Matrix", 1999, ".srt", subtitle: new SubtitleTag("ES", Forced: true, Sdh: true));

            Assert.Equal("peliculas/Matrix (1999)/Matrix (1999).es.forced.sdh.srt", path);
        }

        [Fact]
        public void Episode_GoesInItsSeasonFolder()
        {
            string path = MediaNameBuilder.Episode("Dark", 2017, 1, 2, ".mkv", tmdbId: 70523);

            Assert.Equal("series/Dark (2017) [tmdbid-70523]/Season 01/Dark S01E02.mkv", path);
        }

        [Fact]
        public void Episode_SpecialAndDoubleEpisode()
        {
            Assert.Equal("series/Dark (2017)/Season 00/Dark S00E01.mkv", MediaNameBuilder.Episode("Dark", 2017, 0, 1, ".mkv"));
            Assert.Equal("series/Dark (2017)/Season 01/Dark S01E02-E03.mkv",
                         MediaNameBuilder.Episode("Dark", 2017, 1, 2, ".mkv", episodeEnd: 3));
        }

        [Theory]
        [InlineData("Alien: Romulus", "Alien - Romulus")]
        [InlineData("../../etc/passwd", "etcpasswd")]
        [InlineData("  .Who?  Me*.  ", "Who Me")]
        [InlineData("A\\B\t<C>\"D\"|", "ABCD")]
        public void Movie_CleansTheTitle(string title, string expected)
        {
            string path = MediaNameBuilder.Movie(title, 2000, ".mkv");

            Assert.Equal($"peliculas/{expected} (2000)/{expected} (2000).mkv", path);
        }

        [Theory]
        [InlineData("", 2000)]
        [InlineData(" .. ", 2000)]
        [InlineData("Title", 1887)]
        [InlineData("Title", 3000)]
        public void Movie_WithInvalidData_Throws(string title, int year)
        {
            Assert.Throws<InvalidOrganizeRequestException>(() => MediaNameBuilder.Movie(title, year, ".mkv"));
        }

        [Fact]
        public void Movie_TooLongName_Throws()
        {
            //Se mide en bytes: cada 'ñ' ocupa dos
            Assert.Throws<InvalidOrganizeRequestException>(() => MediaNameBuilder.Movie(new string('ñ', 130), 2000, ".mkv"));
        }

        [Theory]
        [InlineData(-1, 1, null)]
        [InlineData(1, 0, null)]
        [InlineData(1, 2, 2)]
        public void Episode_WithInvalidNumbers_Throws(int season, int episode, int? episodeEnd)
        {
            Assert.Throws<InvalidOrganizeRequestException>(
                () => MediaNameBuilder.Episode("Dark", 2017, season, episode, ".mkv", episodeEnd));
        }

        [Theory]
        [InlineData("")]
        [InlineData("e")]
        [InlineData("es/..")]
        public void Movie_WithInvalidSubtitleLanguage_Throws(string language)
        {
            Assert.Throws<InvalidOrganizeRequestException>(
                () => MediaNameBuilder.Movie("Matrix", 1999, ".srt", subtitle: new SubtitleTag(language)));
        }

        [Theory]
        [InlineData("Dark.S01E02.1080p.mkv", 1, 2, null)]
        [InlineData("dark s2e10.mkv", 2, 10, null)]
        [InlineData("Dark.S01E01-E02.mkv", 1, 1, 2)]
        [InlineData("Dark.S01E01E02.mkv", 1, 1, 2)]
        [InlineData("Dark.S01E01-1080p.mkv", 1, 1, null)]
        public void SuggestEpisode_ReadsSeasonAndEpisode(string fileName, int season, int episode, int? episodeEnd)
        {
            Assert.Equal(new EpisodeSuggestion(season, episode, episodeEnd), MediaNameBuilder.SuggestEpisode(fileName));
        }

        [Theory]
        [InlineData("Matrix.1999.1080p.mkv")]
        [InlineData("Episode 2.mkv")]
        public void SuggestEpisode_WithoutNumbers_ReturnsNull(string fileName)
        {
            Assert.Null(MediaNameBuilder.SuggestEpisode(fileName));
        }

        [Fact]
        public void ParseTitleFolder_ReadsWhatTheBuilderWrites()
        {
            Assert.Equal(new MediaTitle("Dark", 2017, 70523), MediaNameBuilder.ParseTitleFolder("Dark (2017) [tmdbid-70523]"));
            Assert.Equal(new MediaTitle("Dark (US)", 2017, null), MediaNameBuilder.ParseTitleFolder("Dark (US) (2017)"));
            Assert.Null(MediaNameBuilder.ParseTitleFolder("Dark"));
        }
    }
}
