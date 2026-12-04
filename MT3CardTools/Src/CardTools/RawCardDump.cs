using System;
using System.IO;
using System.Linq;
using System.Text;

namespace MT3CardTools.Src.CardTools
{
    /// <summary>
    /// Reads the text ".RAW" magnetic stripe dumps ([SETUP] / [DATA]) that some game dumps use for virtual
    /// cards and turns them into the regular 207 byte card layout used everywhere else.
    ///
    /// Layout, worked out from sample cards:
    ///  - every [DATA] line is one track: a track marker character followed by 144 hex digits (72 bytes, 576 bits)
    ///  - the bit stream is stored backwards, so reverse the whole bit string first
    ///  - the card data starts right after the first run of eight 1-bits and is 69 bytes (552 bits) long,
    ///    each byte read least significant bit first
    ///  - track 1 + track 2 + track 3 = 207 bytes, the same layout as a split-track card
    /// No encryption keys are involved. The card checksum is verified, so a stream that was decoded
    /// wrongly (or a layout this code does not know) is rejected instead of producing garbage.
    /// </summary>
    public static class RawCardDump
    {
        public const int TrackCount = 3;
        public const int TrackBytes = 69;
        const int SENTINEL_BITS = 8;

        public static bool IsRawFile(string fileName) =>
            string.Equals(Path.GetExtension(fileName), ".raw", StringComparison.OrdinalIgnoreCase);

        /// <summary>Decodes the contents of a .RAW file into the 207 byte card.</summary>
        /// <exception cref="InvalidDataException">The file is not a (valid) .RAW card dump.</exception>
        public static byte[] Decode(byte[] fileBytes)
        {
            if (fileBytes == null || fileBytes.Length == 0)
                throw new InvalidDataException("The file is empty.");
            var text = Encoding.GetEncoding("ISO-8859-1").GetString(fileBytes).Replace("\r", "");
            const string marker = "[DATA]\n";
            var idx = text.IndexOf(marker, StringComparison.Ordinal);
            if (idx < 0)
                throw new InvalidDataException("This is not a .RAW card dump (no [DATA] section found).");
            var lines = text.Substring(idx + marker.Length).Split('\n').Where(l => l.Trim().Length > 0).ToList();
            if (lines.Count < TrackCount)
                throw new InvalidDataException($"Expected {TrackCount} tracks in [DATA], but found {lines.Count}.");

            var card = new byte[Card.RAW_SIZE];
            for (int t = 0; t < TrackCount; t++)
            {
                // the first character of a line is a track marker, the rest is hex
                var track = DecodeTrack(ParseHex(lines[t].Substring(1).Trim(), t + 1), t + 1);
                Buffer.BlockCopy(track, 0, card, t * TrackBytes, TrackBytes);
            }
            if (!Card.HasValidChecksum(card))
                throw new InvalidDataException("The decoded card failed its checksum. The dump is damaged, " +
                    "or it uses a layout this tool does not know.");
            return card;
        }

        /// <summary>Decodes one raw track (the bytes behind a hex line) into its 69 data bytes.</summary>
        public static byte[] DecodeTrack(byte[] raw, int trackNumber = 0)
        {
            var nbits = raw.Length * 8;
            var bits = new bool[nbits];
            for (int i = 0; i < nbits; i++)
                bits[i] = ((raw[i / 8] >> (7 - i % 8)) & 1) != 0;   // most significant bit first
            Array.Reverse(bits);                                    // the stream is stored backwards

            int start = -1, run = 0;
            for (int i = 0; i < nbits; i++)
            {
                run = bits[i] ? run + 1 : 0;
                if (run == SENTINEL_BITS)
                {
                    start = i + 1;
                    break;
                }
            }
            var label = trackNumber > 0 ? $"Track {trackNumber}: " : "";
            if (start < 0)
                throw new InvalidDataException($"{label}start sentinel (eight 1-bits) not found.");
            if (start + TrackBytes * 8 > nbits)
                throw new InvalidDataException($"{label}too short, data would run past the end of the track.");

            var data = new byte[TrackBytes];
            for (int b = 0; b < TrackBytes; b++)
                for (int k = 0; k < 8; k++)
                    if (bits[start + b * 8 + k])
                        data[b] |= (byte)(1 << k);                  // least significant bit first
            return data;
        }

        static byte[] ParseHex(string hex, int track)
        {
            if (hex.Length == 0 || hex.Length % 2 != 0)
                throw new InvalidDataException($"Track {track}: the hex data has an invalid length.");
            var bytes = new byte[hex.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
            {
                int hi = HexValue(hex[2 * i]), lo = HexValue(hex[2 * i + 1]);
                if (hi < 0 || lo < 0)
                    throw new InvalidDataException($"Track {track}: the hex data contains invalid characters.");
                bytes[i] = (byte)(hi << 4 | lo);
            }
            return bytes;
        }

        static int HexValue(char c) =>
            c >= '0' && c <= '9' ? c - '0' :
            c >= 'A' && c <= 'F' ? c - 'A' + 10 :
            c >= 'a' && c <= 'f' ? c - 'a' + 10 : -1;

        /// <summary>
        /// Converts a .RAW dump to a regular .bin card next to it and returns the path of that .bin.
        /// The .RAW file is never modified. If the .bin already exists with identical contents it is reused,
        /// if it exists with different contents a numbered name is used, so nothing is overwritten.
        /// </summary>
        public static string ImportToBin(string rawFileName, out bool created)
        {
            var card = Decode(File.ReadAllBytes(rawFileName));
            var dir = Path.GetDirectoryName(Path.GetFullPath(rawFileName));
            var stem = Path.GetFileNameWithoutExtension(rawFileName);
            var trimmed = stem.TrimEnd('_');            // dumps are named like "card_DX__.RAW"
            if (trimmed.Length > 0)
                stem = trimmed;

            var candidate = Path.Combine(dir, stem + ".bin");
            for (int n = 2; File.Exists(candidate) && !File.ReadAllBytes(candidate).SequenceEqual(card); n++)
                candidate = Path.Combine(dir, $"{stem}_{n}.bin");
            created = !File.Exists(candidate);
            if (created)
                CardFile.WriteCardBytes(candidate, card);
            return candidate;
        }
    }
}
