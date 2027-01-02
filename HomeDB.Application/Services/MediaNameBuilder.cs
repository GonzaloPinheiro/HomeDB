using System.Text;
using System.Text.RegularExpressions;
using HomeDB.Domain.Exceptions;

namespace HomeDB.Application.Services
{
    //Idioma de un subtítulo externo y sus marcas, tal como los lee Jellyfin en el nombre del archivo
    public record SubtitleTag(string Language, bool Forced = false, bool Sdh = false);

    //Temporada y capítulo que se deducen del nombre de un archivo
    public record EpisodeSuggestion(int Season, int Episode, int? EpisodeEnd);

    //Datos que se leen del nombre de la carpeta de una película o serie
    public record MediaTitle(string Title, int Year, int? TmdbId);

    /// <summary>
    /// Construye el nombre que Jellyfin espera para una película o un capítulo. No toca el disco. Las rutas devueltas son
    /// relativas a la ubicación de medios y usan '/'.
    /// </summary>
    public static class MediaNameBuilder
    {
        public const string MoviesFolderName = "peliculas";
        public const string SeriesFolderName = "series";

        private const int MaxNameBytes = 255; //Límite de ext4
        private const int MinYear = 1900;
        private const string ForbiddenChars = "<>\"/\\|?*";

        //S01E02, S01E01-E02 o S01E01E02
        private static readonly Regex EpisodePattern = new Regex(
            @"(?<![a-z0-9])s([0-9]{1,3})e([0-9]{1,4})(?:-?e([0-9]{1,4}))?(?![0-9])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        //Título (año), con [tmdbid-X] opcional
        private static readonly Regex TitleFolderPattern = new Regex(
            @"^(.+) \(([0-9]{4})\)(?: \[tmdbid-([0-9]{1,9})\])?$", RegexOptions.CultureInvariant);

        /// <summary>peliculas/Título (año)/Título (año).ext</summary>
        /// <exception cref="InvalidOrganizeRequestException">Algún dato no sirve para formar el nombre.</exception>
        public static string Movie(string title, int year, string extension, int? tmdbId = null, string? versionLabel = null,
                                   SubtitleTag? subtitle = null)
        {
            string folder = TitleFolder(title, year, tmdbId);
            string name = versionLabel == null ? folder : $"{folder} - {Clean(versionLabel)}";

            return $"{MoviesFolderName}/{folder}/{FileName(name, extension, subtitle)}";
        }

        /// <summary>series/Título (año)/Season 01/Título S01E02.ext</summary>
        /// <exception cref="InvalidOrganizeRequestException">Algún dato no sirve para formar el nombre.</exception>
        public static string Episode(string title, int year, int season, int episode, string extension, int? episodeEnd = null,
                                     int? tmdbId = null, SubtitleTag? subtitle = null)
        {
            //La temporada 0 son los especiales
            if (season < 0 || episode < 1 || episodeEnd <= episode)
                throw new InvalidOrganizeRequestException("the season or episode number is not valid");

            string name = $"{Clean(title)} S{season:D2}E{episode:D2}";
            if (episodeEnd != null)
                name += $"-E{episodeEnd:D2}";

            return $"{SeriesFolderName}/{TitleFolder(title, year, tmdbId)}/Season {season:D2}/{FileName(name, extension, subtitle)}";
        }

        /// <summary>Temporada y capítulo que aparecen en el nombre del archivo, o null. Solo es una sugerencia para el usuario.</summary>
        public static EpisodeSuggestion? SuggestEpisode(string fileName)
        {
            Match match = EpisodePattern.Match(fileName);
            if (!match.Success)
                return null;

            int episode = int.Parse(match.Groups[2].Value);
            int? episodeEnd = match.Groups[3].Success ? int.Parse(match.Groups[3].Value) : null;

            //Un final que no es posterior al inicio se ignora
            return new EpisodeSuggestion(int.Parse(match.Groups[1].Value), episode, episodeEnd > episode ? episodeEnd : null);
        }

        /// <summary>Lee título, año e id de una carpeta con el nombre que construye esta clase, o null si tiene otro formato.</summary>
        public static MediaTitle? ParseTitleFolder(string folderName)
        {
            Match match = TitleFolderPattern.Match(folderName);
            if (!match.Success)
                return null;

            int? tmdbId = match.Groups[3].Success ? int.Parse(match.Groups[3].Value) : null;
            return new MediaTitle(match.Groups[1].Value, int.Parse(match.Groups[2].Value), tmdbId);
        }

        //Nombre de la carpeta de una película o serie: "Título (año)", con el id de TMDb si se conoce
        private static string TitleFolder(string title, int year, int? tmdbId)
        {
            if (year < MinYear || year > DateTime.UtcNow.Year + 1)
                throw new InvalidOrganizeRequestException("the year is not valid");

            if (tmdbId < 1)
                throw new InvalidOrganizeRequestException("the TMDb id is not valid");

            string folder = $"{Clean(title)} ({year})";
            if (tmdbId != null)
                folder += $" [tmdbid-{tmdbId}]";

            return CheckLength(folder);
        }

        //Añade al nombre las marcas de subtítulo y la extensión
        private static string FileName(string name, string extension, SubtitleTag? subtitle)
        {
            if (subtitle != null)
            {
                if (subtitle.Language.Length is < 2 or > 3 || !subtitle.Language.All(char.IsAsciiLetter))
                    throw new InvalidOrganizeRequestException("the subtitle language is not valid");

                name += "." + subtitle.Language.ToLowerInvariant();

                if (subtitle.Forced)
                    name += ".forced";

                if (subtitle.Sdh)
                    name += ".sdh";
            }

            return CheckLength(name + extension.ToLowerInvariant());
        }

        //Quita de un texto del usuario lo que no puede ir en un nombre de archivo
        private static string Clean(string text)
        {
            //"Título: subtítulo" pasa a "Título - subtítulo"
            string replaced = text.Replace(":", " -");
            string allowed = new string(replaced.Where(c => !char.IsControl(c) && !ForbiddenChars.Contains(c)).ToArray());

            //Sin espacios repetidos, y sin espacios ni puntos en los extremos (así tampoco puede quedar ".." ni un oculto)
            string result = string.Join(' ', allowed.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim(' ', '.');
            if (result.Length == 0)
                throw new InvalidOrganizeRequestException("the title or version is empty");

            return result;
        }

        private static string CheckLength(string name)
        {
            if (Encoding.UTF8.GetByteCount(name) > MaxNameBytes)
                throw new InvalidOrganizeRequestException("the name is too long");

            return name;
        }
    }
}
