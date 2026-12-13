using HomeDB.Domain.Exceptions;

namespace HomeDB.Application.Services
{
    //Datos que se extraen de un enlace magnet. InfoHash siempre en hexadecimal y minúsculas (40 caracteres).
    public record ParsedMagnet(string InfoHash, string Name);

    /// <summary>
    /// Extrae el infohash y el nombre de un enlace magnet, sin conectar con nadie. Formato:
    /// magnet:?xt=urn:btih:{infohash}&dn={nombre}&tr={tracker}...
    /// El infohash puede venir en hexadecimal (40 caracteres) o en base32 (32 caracteres); se normaliza a hexadecimal.
    /// Solo se admite el infohash clásico (btih): un magnet solo con btmh (BitTorrent v2) se rechaza.
    /// </summary>
    public static class MagnetLinkParser
    {
        private const int MaxLength = 4096;
        private const int MaxNameLength = 255;
        private const string Prefix = "magnet:?";
        private const string InfoHashUrn = "urn:btih:";
        private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

        /// <exception cref="InvalidMagnetLinkException">El enlace no es un magnet válido.</exception>
        public static ParsedMagnet Parse(string? magnet)
        {
            if (string.IsNullOrWhiteSpace(magnet))
                throw new InvalidMagnetLinkException("the link is empty");

            string link = magnet.Trim();
            if (link.Length > MaxLength)
                throw new InvalidMagnetLinkException("the link is too long");

            if (!link.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidMagnetLinkException("it does not start with 'magnet:?'");

            string? hashText = null;
            string? name = null;

            //Recorre los parámetros (clave=valor separados por &) y se queda con el primer btih y el primer dn
            foreach (string parameter in link.Substring(Prefix.Length).Split('&'))
            {
                //Separar clave y valor
                int separator = parameter.IndexOf('=');
                if (separator <= 0)
                    continue;

                //Clave y valor, sin decodificar todavía. La clave se pasa a minúsculas para comparar.
                string key = parameter.Substring(0, separator).ToLowerInvariant();
                string value = parameter.Substring(separator + 1);

                //Solo se procesan los parámetros que nos interesan: xt=urn:btih:{infohash} y dn={nombre}
                if (key == "xt" && hashText == null)
                {
                    string urn = Uri.UnescapeDataString(value);
                    if (urn.StartsWith(InfoHashUrn, StringComparison.OrdinalIgnoreCase))
                        hashText = urn.Substring(InfoHashUrn.Length);
                }
                else if (key == "dn" && name == null)
                {
                    name = Uri.UnescapeDataString(value.Replace('+', ' ')).Trim();
                }
            }

            //Si no hay infohash, el magnet es inválido. El nombre es opcional y se puede sustituir por el infohash.
            if (hashText == null)
                throw new InvalidMagnetLinkException("it has no BitTorrent infohash (xt=urn:btih:...)");

            string infoHash = NormalizeInfoHash(hashText);

            //Sin nombre en el enlace, se usa el infohash para tener algo que mostrar
            if (string.IsNullOrEmpty(name))
                name = infoHash;
            else if (name.Length > MaxNameLength)
                name = name.Substring(0, MaxNameLength);

            return new ParsedMagnet(infoHash, name);
        }

        //Devuelve el infohash en hexadecimal y minúsculas, venga en hexadecimal (40) o en base32 (32)
        private static string NormalizeInfoHash(string hashText)
        {
            if (hashText.Length == 40 && hashText.All(Uri.IsHexDigit))
                return hashText.ToLowerInvariant();

            string upper = hashText.ToUpperInvariant();
            if (upper.Length == 32 && upper.All(c => Base32Alphabet.Contains(c)))
                return DecodeBase32(upper);

            throw new InvalidMagnetLinkException("the infohash is not valid");
        }

        //Decodifica 32 caracteres base32 (160 bits) a 20 bytes y los devuelve en hexadecimal minúsculas
        private static string DecodeBase32(string upper)
        {
            byte[] bytes = new byte[20];
            int buffer = 0;
            int bits = 0;
            int index = 0;

            foreach (char c in upper)
            {
                buffer = (buffer << 5) | Base32Alphabet.IndexOf(c);
                bits += 5;

                if (bits >= 8)
                {
                    bits -= 8;
                    bytes[index++] = (byte)((buffer >> bits) & 0xFF);
                    buffer &= (1 << bits) - 1;
                }
            }

            return Convert.ToHexString(bytes).ToLowerInvariant();
        }
    }
}
