using System;
using System.IO;
using System.Linq;
using Xunit;

using MT3CardTools.Src.CardTools;
using MT3CardTools.Src.Helpers.Nam;
using MT3CardTools.Src.Logging;

namespace MT3CardTools.Tests
{
    /// <summary>
    /// Uses throw-away test keys, never real game keys. Cards built here are only valid for these keys.
    /// </summary>
    public class CardTests
    {
        public CardTests()
        {
            var rnd = new Random(1234);
            byte[] Bytes(int n) { var b = new byte[n]; rnd.NextBytes(b); return b; }
            var s = MT3CardTools.Properties.Settings.Default;
            s.Data1Key = Convert.ToBase64String(Bytes(8));
            s.Data2KeyTable = Convert.ToBase64String(Bytes(112));
            s.MacKeyTable = Convert.ToBase64String(Bytes(128));
        }

        static byte[] Filled(int n, byte seed) => Enumerable.Range(0, n).Select(i => (byte)(seed + i)).ToArray();

        static Card MakeCard(Card.EVersion v = Card.EVersion.v386_EXP) =>
            new Card(v) { Data1 = Filled(56, 3), Data2 = Filled(120, 77) };

        [Fact]
        public void Crc16_MatchesStandardCheckValue()
        {
            // CRC-16/CCITT-FALSE check value
            Assert.Equal((ushort)0x29B1, NamSum.Calculate(System.Text.Encoding.ASCII.GetBytes("123456789")));
        }

        [Fact]
        public void Des_RoundTrips()
        {
            var key = Filled(8, 9);
            var iv = NamDES.GenerateIV();
            var plain = Filled(56, 1);
            var enc = NamDES.Encrypt(key, iv, plain);
            Assert.NotEqual(plain, enc);
            Assert.Equal(plain, NamDES.Decrypt(key, iv, enc));
        }

        [Fact]
        public void Mac_IsEightBytesAndKeyDependent()
        {
            var data = Filled(197, 5);
            var a = NamSHA1MAC.Sign(data, Filled(8, 1));
            var b = NamSHA1MAC.Sign(data, Filled(8, 2));
            Assert.Equal(8, a.Mac.Length);
            Assert.True(a.Equals(NamSHA1MAC.Sign(data, Filled(8, 1))));
            Assert.False(a.Equals(b));
        }

        [Fact]
        public void Card_WriteThenRead_RoundTrips()
        {
            var card = MakeCard();
            card.Write();
            Assert.Equal(Card.RAW_SIZE, card.RawData.Length);

            var back = new Card(card.RawData);
            back.Read();
            Assert.True(back.HasCorrectMac);
            Assert.True(back.HasCorrectSum);
            Assert.Equal(Card.EVersion.v386_EXP, back.Version);
            Assert.Equal(card.Data1, back.Data1);
            Assert.Equal(card.Data2, back.Data2);
        }

        [Fact]
        public void Card_Tampering_IsDetected()
        {
            var card = MakeCard();
            card.Write();
            var raw = (byte[])card.RawData.Clone();
            raw[100] ^= 0xFF;
            var back = new Card(raw);
            back.Read();
            Assert.False(back.HasCorrectMac && back.HasCorrectSum);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(206)]
        [InlineData(208)]
        public void Card_Read_RejectsWrongSize(int size)
        {
            var card = new Card(new byte[size]);
            Assert.Throws<InvalidDataException>(() => card.Read());
        }

        [Fact]
        public void Family_MappingCoversEverySupportedVersion()
        {
            foreach (Card.EVersion v in Enum.GetValues(typeof(Card.EVersion)))
            {
                var family = Card.GetFamily(v);
                if (v == Card.EVersion.v307 || v == Card.EVersion.v322_EXP || v == Card.EVersion.v322_JPN)
                    Assert.Equal(Card.ECardFamily.Unsupported, family);
                else
                    Assert.NotEqual(Card.ECardFamily.Unsupported, family);
            }
        }

        [Fact]
        public void IsJapanese_DetectsRegion()
        {
            Assert.True(Card.IsJapanese(Card.EVersion.v386_JPN));
            Assert.True(Card.IsJapanese(Card.EVersion.v363_JPN_LOC_TEST_A));
            Assert.False(Card.IsJapanese(Card.EVersion.v386_EXP));
        }

        [Fact]
        public void Log_DoesNotThrowOnBracesInMessage()
        {
            var ex = Record.Exception(() => Log.Info("path C:\\cards\\{weird}.bin"));
            Assert.Null(ex);
        }
    }
}
