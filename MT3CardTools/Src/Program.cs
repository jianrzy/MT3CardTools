using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using System.Diagnostics;
using System.IO;

using MT3CardTools.Src.CardTools;
using MT3CardTools.Src.Forms;
using MT3CardTools.Src.Interface;
using MT3CardTools.Src.Helpers;
using MT3CardTools.Src.Logging;
using System.Runtime.InteropServices;

namespace MT3CardTools.Src
{
    static class Program
    {
        [DllImport("kernel32.dll")]
        static extern bool AttachConsole(int dwProcessId);
        private const int ATTACH_PARENT_PROCESS = -1;

        static string[] args = Environment.GetCommandLineArgs();

        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main()
        {
            if (!Debugger.IsAttached)
            {
                Application.ThreadException += new ThreadExceptionEventHandler(Application_ThreadException);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                AppDomain.CurrentDomain.UnhandledException += new UnhandledExceptionEventHandler(CurrentDomain_UnhandledException);
            }

            if (args.Contains("-log"))
                Log.LogToFile = true;

            // Command line tools that don't need any UI
            if (args.Length > 1 && (args[1] == "-fix" || args[1] == "-diff"))
            {
                Environment.ExitCode = Cli.Run(args.Skip(1).ToArray());
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Log.Info($"Main: argc:{args.Length},argv:{string.Join(" ", args)}");

            var rest = args.Skip(1).ToList();
            rest.RemoveAll(a => a == "-log");  // already handled above
            if (rest.RemoveAll(a => a == "-console") > 0 && !Debugger.IsAttached)
                Log.Warn("Main: -console unimplemented!");  // TODO

            if (rest.Count == 0)
            {
                Application.Run(new frmMain());
                return;
            }

            var forms = new List<Form>();
            foreach (var arg in rest)
            {
                Form frm = null;
                if (arg.StartsWith("-"))
                {
                    switch (arg)
                    {
                        case "-reader": frm = new frmCardReaderInterface(); break;
                        case "-generator": frm = new frmCardGenerator(); break;
                        case "-keyextract": frm = new frmKeyExtractor(); break;
                        default:
                            Log.Warn($"Main: Unknown option {arg} ignored");
                            break;
                    }
                }
                else if (File.Exists(arg))
                    frm = CardWindows.CreateCardWindow(arg);  // null when the card can't be opened
                else
                    Log.Warn($"Main: File not found: {arg}");
                if (frm != null)
                    forms.Add(frm);
            }
            if (forms.Count == 0)
            {
                Msg.Error("Nothing to open.\r\n\r\nUsage: MT3CardTools [-log] [-reader] [-generator] [-keyextract] [card files...]\r\n" +
                          "       MT3CardTools -fix <card> <output>\r\n" +
                          "       MT3CardTools -diff <cardA> <cardB>");
                return;
            }
            Application.Run(new MultiFormContext(forms.ToArray()));
        }

        static void HandleException(Exception e)
        {
            Log.Error($"HandleException: {e.Message}");
            if (Msg.Error("An error occured and the application will have to close.\nWould you like to see more details?"
                , MessageBoxButtons.YesNo, "An error occured!") == DialogResult.Yes)
                Msg.Exception(e, "Error report");
            if (Msg.Question("Would you like to attempt to continue?\nProgram stability is not guarenteed beyond this point. You should save and restart the program as soon as possible."
                , MessageBoxButtons.YesNo, "Continue execution?") == DialogResult.No)
                Environment.Exit(-1);
        }

        static void Application_ThreadException(object sender, ThreadExceptionEventArgs args) => HandleException(args.Exception);
        static void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs args) => HandleException((Exception)args.ExceptionObject);
    }
}
