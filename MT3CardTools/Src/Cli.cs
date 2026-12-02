using System;
using System.IO;
using System.Runtime.InteropServices;

using MT3CardTools.Src.CardTools;

namespace MT3CardTools.Src
{
    /// <summary>UI-less command line helpers: -fix and -diff.</summary>
    static class Cli
    {
        [DllImport("kernel32.dll")]
        static extern bool AttachConsole(int dwProcessId);
        const int ATTACH_PARENT_PROCESS = -1;

        public static int Run(string[] args)
        {
            AttachConsole(ATTACH_PARENT_PROCESS);  // WinExe has no console of its own
            try
            {
                if (Properties.Settings.Default.Data1Key.Length < 8 ||
                    Properties.Settings.Default.Data2KeyTable.Length < 8 ||
                    Properties.Settings.Default.MacKeyTable.Length < 8)
                {
                    Console.Error.WriteLine("Encryption keys are not set up. Run the GUI and use Tools -> Encryption key extractor first.");
                    return 2;
                }
                switch (args[0])
                {
                    case "-fix":
                        if (args.Length != 3) { Console.Error.WriteLine("Usage: -fix <card.bin> <output.bin>"); return 1; }
                        return Fix(args[1], args[2]);
                    case "-diff":
                        if (args.Length != 3) { Console.Error.WriteLine("Usage: -diff <cardA.bin> <cardB.bin>"); return 1; }
                        return Diff(args[1], args[2]);
                }
                return 1;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Error: {ex.Message}");
                return 3;
            }
        }

        static Card Load(string path)
        {
            var card = new Card(File.ReadAllBytes(path));
            card.Read();
            return card;
        }

        /// <summary>Re-signs a card: recomputes MAC and checksum and writes it to a new file.</summary>
        static int Fix(string input, string output)
        {
            var card = Load(input);
            Console.WriteLine($"Version: {card.Version}  MAC ok: {card.HasCorrectMac}  Sum ok: {card.HasCorrectSum}");
            if (card.HasCorrectMac && card.HasCorrectSum)
                Console.WriteLine("Card is already valid; writing a re-signed copy anyway.");
            card.Write();
            File.WriteAllBytes(output, card.RawData);
            Console.WriteLine($"Wrote {output}");
            return 0;
        }

        static int Diff(string a, string b)
        {
            var diffs = CardDiff.Compare(Load(a), Load(b));
            if (diffs.Count == 0)
            {
                Console.WriteLine("Cards are identical (decoded fields).");
                return 0;
            }
            foreach (var d in diffs)
                Console.WriteLine(d);
            return 4;  // non-zero so scripts can detect differences
        }
    }
}
