using HomeDB.Application.Services;
using HomeDB.Domain.Exceptions;

namespace HomeDB.Tests.Unit.Application
{
    //Tests unitarios de MagnetLinkParser: infohash en hexadecimal y base32, nombre y enlaces inválidos.
    public sealed class MagnetLinkParserTests
    {
        private const string HexHash = "c12fe1c06bba254a9dc9f519b335aa7c1367a88a";
        private const string Base32Hash = "YEX6DQDLXISUVHOJ6UM3GNNKPQJWPKEK"; //El mismo infohash que HexHash, en base32

        [Fact]
        public void Parse_HexInfoHash_ReturnsLowercaseHashAndDecodedName()
        {
            ParsedMagnet parsed = MagnetLinkParser.Parse(
                $"magnet:?xt=urn:btih:{HexHash.ToUpperInvariant()}&dn=Ubuntu+24.04%20Desktop&tr=udp%3A%2F%2Ftracker.example%3A1337");

            Assert.Equal(HexHash, parsed.InfoHash);
            Assert.Equal("Ubuntu 24.04 Desktop", parsed.Name);
        }

        [Fact]
        public void Parse_Base32InfoHash_ReturnsTheEquivalentHexHash()
        {
            ParsedMagnet parsed = MagnetLinkParser.Parse($"magnet:?xt=urn:btih:{Base32Hash}");

            Assert.Equal(HexHash, parsed.InfoHash);
        }

        [Fact]
        public void Parse_WithoutName_UsesTheInfoHashAsName()
        {
            ParsedMagnet parsed = MagnetLinkParser.Parse($"magnet:?xt=urn:btih:{HexHash}");

            Assert.Equal(HexHash, parsed.Name);
        }

        [Fact]
        public void Parse_TooLongName_IsTruncated()
        {
            ParsedMagnet parsed = MagnetLinkParser.Parse($"magnet:?xt=urn:btih:{HexHash}&dn={new string('a', 400)}");

            Assert.Equal(255, parsed.Name.Length);
        }

        [Fact]
        public void Parse_WithSeveralXtParameters_UsesTheBtihOne()
        {
            //Un magnet híbrido (v1 + v2) lleva los dos; el btmh se ignora
            ParsedMagnet parsed = MagnetLinkParser.Parse($"magnet:?xt=urn:btmh:1220aaaa&xt=urn:btih:{HexHash}&dn=Hybrid");

            Assert.Equal(HexHash, parsed.InfoHash);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("http://example.com/file.torrent")]
        [InlineData("magnet:?dn=Only+a+name")]
        [InlineData("magnet:?xt=urn:btih:")]
        [InlineData("magnet:?xt=urn:btih:not-a-hash")]
        [InlineData("magnet:?xt=urn:btih:c12fe1c06bba254a9dc9f519b335aa7c1367a88")] //39 caracteres
        [InlineData("magnet:?xt=urn:btih:zzzfe1c06bba254a9dc9f519b335aa7c1367a88a")] //40 caracteres pero no hexadecimal
        [InlineData("magnet:?xt=urn:btmh:1220c12fe1c06bba254a9dc9f519b335aa7c1367a88ac12fe1c06bba254a9dc9f519")] //Solo BitTorrent v2
        public void Parse_InvalidLink_ThrowsInvalidMagnetLink(string? magnet)
        {
            Assert.Throws<InvalidMagnetLinkException>(() => MagnetLinkParser.Parse(magnet));
        }

        [Fact]
        public void Parse_TooLongLink_ThrowsInvalidMagnetLink()
        {
            string magnet = $"magnet:?xt=urn:btih:{HexHash}&tr={new string('a', 5000)}";

            Assert.Throws<InvalidMagnetLinkException>(() => MagnetLinkParser.Parse(magnet));
        }
    }
}
