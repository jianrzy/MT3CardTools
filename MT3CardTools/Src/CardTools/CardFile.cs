using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.IO;

using MT3CardTools.Src.Interface;
using MT3CardTools.Src.CardTools.Objects;

namespace MT3CardTools.Src.CardTools
{
    public class CardFile : IDisposable
    {
        const int TRACK_SIZE = 0x45;

        const int RECENT_CARDS_SIZE = 10;

        public enum ECardType
        {
            SingleFile,
            TrackSplit,
            Invalid
        }

        public string FileName { get; protected set; }
        public ECardType CardType { get; }
        public Card BaseCard { get; }

        private List<FileStream> CardLocks { get; } = new List<FileStream>();

        public CardFile(string fileName)
        {
            CardType = DetermineCardType(ref fileName);
            FileName = fileName;
            try
            {
                using (var ms = new MemoryStream())
                using (var bw = new BinaryWriter(ms))
                {
                    switch (CardType)
                    {
                        case ECardType.SingleFile:
                            if (!File.Exists(FileName))
                                throw new FileNotFoundException($"Card does not exist at path {FileName}");
                            bw.Write(File.ReadAllBytes(FileName));
                            CardLocks.Add(File.OpenRead(FileName));
                            break;
                        case ECardType.TrackSplit:
                            for (int i = 0; i < 3; i++)
                            {
                                var trackFileName = $"{FileName}.track_{i}";
                                if (!File.Exists(trackFileName))
                                    throw new FileNotFoundException($"Card track does not exist at path {trackFileName}");
                                bw.Write(File.ReadAllBytes(trackFileName));
                                CardLocks.Add(File.OpenRead(trackFileName));
                            }
                            break;
                        default:
                            throw new Exception($"Unknown ECardType {CardType}");
                    }
                    bw.Flush();
                    BaseCard = new Card(ms.ToArray());
                    BaseCard.Read();
                    if (!BaseCard.HasCorrectMac)
                        Msg.Warning("This card has an incorrect MAC! Data may have been corrupted or damaged.");
                    else
                    {
                        if (!BaseCard.HasCorrectSum)
                            Msg.Warning("This card has an incorrect checksum! Data may have been corrupted or damaged.");
                    }
                }
            }
            catch
            {
                // Don't leave half-opened files locked when construction fails.
                UnlockAllCards();
                throw;
            }
            // Only remember cards that actually loaded.
            AddFileToRecents(fileName);
        }

        public CardFile(string fileName, Card.EVersion version)
        {
            FileName = fileName;
            CardType = FileName.Contains(".track_") ? ECardType.TrackSplit : ECardType.SingleFile;
            BaseCard = new Card(version);
            AddFileToRecents(fileName);
        }

        public CardFile(CardFile parent, string fileName, Card.EVersion version)
        {
            FileName = fileName;
            CardType = FileName.Contains(".track_") ? ECardType.TrackSplit : ECardType.SingleFile;
            BaseCard = parent.BaseCard;
            AddFileToRecents(fileName);
        }

        public void Save() => Save(FileName);

        /// <summary>Car id stored in the card, read with the layout matching its version (null if unsupported).</summary>
        public byte? GetCarId()
        {
            switch (Card.GetFamily(BaseCard.Version))
            {
                case Card.ECardFamily.V337: return BaseCard.GetObject<Card_v337>().Data_2.Car;
                case Card.ECardFamily.V363: return BaseCard.GetObject<Card_v363>().Data_2.Car;
                case Card.ECardFamily.V386: return BaseCard.GetObject<Card_v386>().Data_2.Car;
                default: return null;
            }
        }

        public void Save(string fileName)
        {
            if (!Properties.Settings.Default.CardEditor_HideUnsupportedCarsWarning &&
                !Card.IsJapanese(BaseCard.Version))
            {
                var car = GetCarId();
                if (car.HasValue && car.Value < 15)
                    Msg.Warning("The selected car will cause the card to not work unless your game is modified to both allow cards with this car and you have restored the required files!\r\n\r\n" +
                         "This card likely will not load.");
            }
            fileName = fileName.Replace(".track_0", "");
            BaseCard.Write();
            if (BaseCard.RawData == null || BaseCard.RawData.Length != Card.RAW_SIZE)
                throw new InvalidDataException($"Refusing to save: card data is {BaseCard.RawData?.Length ?? 0} bytes, expected {Card.RAW_SIZE}.");
            UnlockAllCards();
            switch (CardType)
            {
                case ECardType.SingleFile:
                    SafeWrite(fileName, BaseCard.RawData);
                    CardLocks.Add(File.OpenRead(fileName));
                    break;
                case ECardType.TrackSplit:
                    using (var ms = new MemoryStream(BaseCard.RawData))
                    using (var br = new BinaryReader(ms))
                    {
                        for (int i = 0; i < 3; i++)
                        {
                            var trackFileName = $"{fileName}.track_{i}";
                            SafeWrite(trackFileName, br.ReadBytes(TRACK_SIZE));
                            CardLocks.Add(File.OpenRead(trackFileName));
                        }
                    }
                    break;
                default:
                    throw new Exception($"Unknown ECardType {CardType}");
            }
        }

        /// <summary>
        /// Writes via a temp file so a crash mid-write cannot corrupt the card, and keeps the previous
        /// version as "&lt;file&gt;.bak" (only if the option is enabled, default on).
        /// </summary>
        static void SafeWrite(string path, byte[] data)
        {
            var tmp = path + ".tmp";
            File.WriteAllBytes(tmp, data);
            if (File.Exists(path))
            {
                if (BackupEnabled)
                    File.Copy(path, path + ".bak", true);
                File.Delete(path);
            }
            File.Move(tmp, path);
        }

        static bool BackupEnabled
        {
            get
            {
                try { return Properties.Settings.Default.CardEditor_BackupOnSave; }
                catch { return true; }
            }
        }

        public void UpdateFileName(string fileName) => FileName = fileName;

        public static ECardType DetermineCardType(ref string fileName)
        {
            if (fileName.Contains(".track_"))
            {
                //if (!fileName.Contains(".track_0"))
                //    return ECardType.Invalid;
                fileName = fileName.Substring(0, fileName.IndexOf(".track_"));
                return ECardType.TrackSplit;
            }
            return ECardType.SingleFile;
        }

        void AddFileToRecents(string fileName)
        {
            if (Properties.Settings.Default.RecentCards == null)
                Properties.Settings.Default.RecentCards = new System.Collections.Specialized.StringCollection();
            if (Properties.Settings.Default.RecentCards.Contains(fileName))
                Properties.Settings.Default.RecentCards.Remove(fileName);
            Properties.Settings.Default.RecentCards.Insert(0, fileName);
            if (Properties.Settings.Default.RecentCards.Count > RECENT_CARDS_SIZE)
                Properties.Settings.Default.RecentCards.RemoveAt(Properties.Settings.Default.RecentCards.Count - 1);
            Properties.Settings.Default.Save();
        }

        void UnlockAllCards()
        {
            for (int i=0; i<CardLocks.Count; i++)
            {
                CardLocks[i].Close();
            }
            CardLocks.Clear();
        }

        public void Close() => UnlockAllCards();

        /// <summary>
        /// Reads the 207 card bytes from a .bin, a set of split track files or a text .RAW dump.
        /// Needs no encryption keys and changes nothing about the data.
        /// </summary>
        public static byte[] ReadCardBytes(string fileName)
        {
            if (RawCardDump.IsRawFile(fileName))
                return RawCardDump.Decode(File.ReadAllBytes(fileName));

            byte[] data;
            if (DetermineCardType(ref fileName) == ECardType.TrackSplit)
            {
                using (var ms = new MemoryStream())
                {
                    for (int i = 0; i < 3; i++)
                    {
                        var trackFileName = $"{fileName}.track_{i}";
                        if (!File.Exists(trackFileName))
                            throw new FileNotFoundException($"Card track does not exist at path {trackFileName}");
                        var track = File.ReadAllBytes(trackFileName);
                        if (track.Length != TRACK_SIZE)
                            throw new InvalidDataException($"Track file {trackFileName} must be {TRACK_SIZE} bytes, but is {track.Length}.");
                        ms.Write(track, 0, track.Length);
                    }
                    data = ms.ToArray();
                }
            }
            else
            {
                if (!File.Exists(fileName))
                    throw new FileNotFoundException($"Card does not exist at path {fileName}");
                data = File.ReadAllBytes(fileName);
            }
            if (data.Length != Card.RAW_SIZE)
                throw new InvalidDataException($"Card data must be exactly {Card.RAW_SIZE} bytes, but got {data.Length}.");
            return data;
        }

        /// <summary>
        /// Writes 207 card bytes as a single file, or as three track files when the name contains ".track_".
        /// Uses the same safe write (temp file, optional .bak) as saving a card.
        /// </summary>
        public static void WriteCardBytes(string fileName, byte[] data)
        {
            if (data == null || data.Length != Card.RAW_SIZE)
                throw new InvalidDataException($"Card data must be exactly {Card.RAW_SIZE} bytes, but got {(data == null ? 0 : data.Length)}.");
            if (DetermineCardType(ref fileName) == ECardType.TrackSplit)
            {
                for (int i = 0; i < 3; i++)
                {
                    var track = new byte[TRACK_SIZE];
                    Buffer.BlockCopy(data, i * TRACK_SIZE, track, 0, TRACK_SIZE);
                    SafeWrite($"{fileName}.track_{i}", track);
                }
            }
            else
                SafeWrite(fileName, data);
        }

        public void Dispose() => Close();

        /// <summary>
        /// Builds a file dialog filter. The default type decides the first entry (0 = split tracks, 1 = single .bin);
        /// includeRaw adds the text .RAW dumps, which can be opened and converted but never saved to.
        /// </summary>
        public static string GetFileDialogFilter(int defaultType, bool includeRaw = false)
        {
            const string bin = "Card bin (*.bin)|*.bin";
            const string split = "Split card bin (*.track_0)|*.track_0";
            var filter = defaultType == 0 ? split + "|" + bin : bin + "|" + split;
            if (includeRaw)
                filter += "|Raw card dump (*.raw)|*.raw";
            if (Properties.Settings.Default.CardEditor_AllowAllFiles)
                filter += "|All Files (*.*)|*.*";
            return filter;
        }
        public static string GetFileDialogFilter() => GetFileDialogFilter(Properties.Settings.Default.CardEditor_DefaultType);
    }
}
