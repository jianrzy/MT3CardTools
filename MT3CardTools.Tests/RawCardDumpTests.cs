using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

using MT3CardTools.Src.CardTools;
using MT3CardTools.Src.Helpers.Nam;

namespace MT3CardTools.Tests
{
    /// <summary>
    /// Builds .RAW dumps with a small encoder that follows the documented layout, so the tests do not depend on
    /// any real card data: [lead zeros][8 ones][69 bytes LSB first][ones as padding], then the whole stream reversed.
    /// </summary>
    public class RawCardDumpTests : IDisposable
    {
        readonly string _dir = Path.Combine(Path.GetTempPath(), "mt3raw_" + Guid.NewGuid().ToString("N"));

        public RawCardDumpTests()
        {
            Directory.CreateDirectory(_dir);
            MT3CardTools.Properties.Settings.Default.CardEditor_BackupOnSave = false;
        }

        public void Dispose()
        {
            try { Directory.Delete(_dir, true); } catch (IOException) { }
        }

        static byte[] MakeCard(int seed, ushort version = 0xE71F)
        {
            var c = new byte[Card.RAW_SIZE];
            new Random(seed).NextBytes(c);
            c[0] = (byte)(version & 0xFF);
            c[1] = (byte)(version >> 8);
            var crc = NamSum.Calculate(c.Take(205).ToArray());
            c[205] = (byte)(crc & 0xFF);
            c[206] = (byte)(crc >> 8);
            return c;
        }

        static byte[] EncodeTrack(byte[] track, int lead)
        {
            var bits = new List<bool>();
            for (int i = 0; i < lead; i++) bits.Add(false);
            for (int i = 0; i < 8; i++) bits.Add(true);
            foreach (var b in track)
                for (int k = 0; k < 8; k++)
                    bits.Add(((b >> k) & 1) != 0);
            while (bits.Count < 576) bits.Add(true);
            bits.Reverse();
            var raw = new byte[72];
            for (int i = 0; i < 576; i++)
                if (bits[i]) raw[i / 8] |= (byte)(0x80 >> (i % 8));
            return raw;
        }

        static byte[] BuildRawFile(byte[] card, int lead1 = 8, int lead2 = 2, int lead3 = 0)
        {
            var leads = new[] { lead1, lead2, lead3 };
            var sb = new StringBuilder("[SETUP]\r\nCARDTYPE =4\r\nBPC1 =8\r\n\r\n[DATA]\r\n");
            for (int t = 0; t < 3; t++)
            {
                var track = card.Skip(t * 69).Take(69).ToArray();
                sb.Append((char)(t + 1)).Append(BitConverter.ToString(EncodeTrack(track, leads[t])).Replace("-", "")).Append("\r\n");
            }
            sb.Append("\r\n");
            return Encoding.GetEncoding("ISO-8859-1").GetBytes(sb.ToString());
        }

        [Theory]
        [InlineData(0)]
        [InlineData(3)]
        [InlineData(8)]
        [InlineData(13)]
        [InlineData(16)]
        public void Decode_RoundTrips_WithAnyLeadingPadding(int lead)
        {
            var card = MakeCard(lead + 1);
            Assert.Equal(card, RawCardDump.Decode(BuildRawFile(card, lead, 16 - lead, (lead * 5) % 17)));
        }

        [Fact]
        public void Decode_HandlesDataStartingWithOnes()
        {
            // the sentinel is the first run of eight 1-bits, data that itself begins with 1-bits must not confuse it
            var card = MakeCard(7);
            for (int i = 0; i < 4; i++) card[i] = 0xFF;
            for (int i = 69; i < 73; i++) card[i] = 0xFF;
            card[0] = 0xFF; card[1] = 0xFF;      // version bytes are irrelevant to the decoder
            var crc = NamSum.Calculate(card.Take(205).ToArray());
            card[205] = (byte)(crc & 0xFF); card[206] = (byte)(crc >> 8);
            Assert.Equal(card, RawCardDump.Decode(BuildRawFile(card, 5, 0, 9)));
        }

        [Fact]
        public void Decode_RejectsDamagedCard()
        {
            var card = MakeCard(3);
            card[100] ^= 0x40;     // checksum no longer matches
            Assert.Throws<InvalidDataException>(() => RawCardDump.Decode(BuildRawFile(card)));
        }

        [Fact]
        public void Decode_RejectsFilesThatAreNotRawDumps()
        {
            Assert.Throws<InvalidDataException>(() => RawCardDump.Decode(Encoding.ASCII.GetBytes("hello")));
            Assert.Throws<InvalidDataException>(() => RawCardDump.Decode(new byte[0]));
            Assert.Throws<InvalidDataException>(() => RawCardDump.Decode(new byte[Card.RAW_SIZE]));
        }

        [Fact]
        public void Decode_RejectsBadHexAndMissingTracks()
        {
            var good = Encoding.GetEncoding("ISO-8859-1").GetString(BuildRawFile(MakeCard(4)));
            var oddHex = good.Replace("\u0001", "\u0001A");
            Assert.Throws<InvalidDataException>(() => RawCardDump.Decode(Encoding.GetEncoding("ISO-8859-1").GetBytes(oddHex)));
            var oneTrack = good.Substring(0, good.IndexOf("\u0002", StringComparison.Ordinal));
            Assert.Throws<InvalidDataException>(() => RawCardDump.Decode(Encoding.GetEncoding("ISO-8859-1").GetBytes(oneTrack)));
        }

        [Fact]
        public void HasValidChecksum_NeedsNoKeys()
        {
            var card = MakeCard(5);
            Assert.True(Card.HasValidChecksum(card));
            card[10] ^= 1;
            Assert.False(Card.HasValidChecksum(card));
            Assert.False(Card.HasValidChecksum(new byte[10]));
            Assert.False(Card.HasValidChecksum(null));
        }

        [Fact]
        public void IsRawFile_IgnoresCase()
        {
            Assert.True(RawCardDump.IsRawFile("a.RAW"));
            Assert.True(RawCardDump.IsRawFile("a.raw"));
            Assert.False(RawCardDump.IsRawFile("a.bin"));
            Assert.False(RawCardDump.IsRawFile("a.bin.track_0"));
        }

        [Fact]
        public void ImportToBin_CreatesBin_ReusesIdentical_NeverOverwrites()
        {
            var card = MakeCard(11);
            var raw = Path.Combine(_dir, "card_DX__.RAW");
            File.WriteAllBytes(raw, BuildRawFile(card));

            var first = RawCardDump.ImportToBin(raw, out var created);
            Assert.True(created);
            Assert.Equal(Path.Combine(_dir, "card_DX.bin"), first);
            Assert.Equal(card, File.ReadAllBytes(first));

            var again = RawCardDump.ImportToBin(raw, out created);
            Assert.False(created);
            Assert.Equal(first, again);

            // a different card already sits at the target name -> must not be overwritten
            File.WriteAllBytes(first, MakeCard(12));
            var other = RawCardDump.ImportToBin(raw, out created);
            Assert.True(created);
            Assert.Equal(Path.Combine(_dir, "card_DX_2.bin"), other);
            Assert.Equal(MakeCard(12), File.ReadAllBytes(first));
            Assert.Equal(card, File.ReadAllBytes(other));
            Assert.True(File.Exists(raw));    // the .RAW is left alone
        }

        [Fact]
        public void ReadCardBytes_BinSplitAndRaw_AllGiveTheSameCard()
        {
            var card = MakeCard(21);
            var bin = Path.Combine(_dir, "c.bin");
            var split = Path.Combine(_dir, "c2.bin.track_0");
            var raw = Path.Combine(_dir, "c3.RAW");

            CardFile.WriteCardBytes(bin, card);
            CardFile.WriteCardBytes(split, card);
            File.WriteAllBytes(raw, BuildRawFile(card));

            Assert.Equal(card, CardFile.ReadCardBytes(bin));
            Assert.Equal(card, CardFile.ReadCardBytes(split));
            Assert.Equal(card, CardFile.ReadCardBytes(Path.Combine(_dir, "c2.bin.track_1")));   // any track name works
            Assert.Equal(card, CardFile.ReadCardBytes(raw));
            Assert.Equal(69, new FileInfo(split).Length);
            Assert.True(File.Exists(Path.Combine(_dir, "c2.bin.track_2")));
        }

        [Fact]
        public void BinToSplitToBin_IsLossless()
        {
            var card = MakeCard(31);
            var split = Path.Combine(_dir, "x.track_0");
            CardFile.WriteCardBytes(split, card);
            var back = Path.Combine(_dir, "back.bin");
            CardFile.WriteCardBytes(back, CardFile.ReadCardBytes(split));
            Assert.Equal(card, File.ReadAllBytes(back));
        }

        [Fact]
        public void ReadCardBytes_RejectsWrongSizes_AndWriteRejectsBadData()
        {
            var bad = Path.Combine(_dir, "bad.bin");
            File.WriteAllBytes(bad, new byte[100]);
            Assert.Throws<InvalidDataException>(() => CardFile.ReadCardBytes(bad));

            File.WriteAllBytes(Path.Combine(_dir, "t.track_0"), new byte[69]);
            File.WriteAllBytes(Path.Combine(_dir, "t.track_1"), new byte[70]);   // wrong size
            File.WriteAllBytes(Path.Combine(_dir, "t.track_2"), new byte[69]);
            Assert.Throws<InvalidDataException>(() => CardFile.ReadCardBytes(Path.Combine(_dir, "t.track_0")));

            Assert.Throws<FileNotFoundException>(() => CardFile.ReadCardBytes(Path.Combine(_dir, "missing.bin")));
            Assert.Throws<InvalidDataException>(() => CardFile.WriteCardBytes(Path.Combine(_dir, "w.bin"), new byte[5]));
        }

        [Fact]
        public void DialogFilter_ListsBinFirst_ThenSplit_ThenRaw()
        {
            var f = CardFile.GetFileDialogFilter(1, true);
            Assert.True(f.IndexOf("*.bin", StringComparison.Ordinal) < f.IndexOf("*.track_0", StringComparison.Ordinal));
            Assert.True(f.IndexOf("*.track_0", StringComparison.Ordinal) < f.IndexOf("*.raw", StringComparison.Ordinal));
            Assert.DoesNotContain("*.raw", CardFile.GetFileDialogFilter(1));
            Assert.StartsWith("Split card bin", CardFile.GetFileDialogFilter(0));
        }
    }
}
