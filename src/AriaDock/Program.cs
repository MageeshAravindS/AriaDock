using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace AriaDock {
    static class Program {
        [STAThread]
        static void Main(string[] args) {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // Developer utility used by the build to verify that the window lays out and
            // paints without a human present. "--demo" fills the queue with sample rows.
            if (args.Length > 0 && args[0] == "--screenshot") {
                Screenshot(args);
                return;
            }
            if (args.Length > 0 && args[0].StartsWith("chrome-extension://", StringComparison.Ordinal)) {
                EdgeHost.Run();
                return;
            }
            string initialSource = null;
            if (args.Length > 0) {
                AriaDock.Core.DownloadSource source;
                string error;
                if (AriaDock.Core.DownloadSource.TryCreate(args[0], true, false, out source, out error) &&
                    source.Kind == AriaDock.Core.SourceKind.Magnet) {
                    initialSource = source.Value;
                }
            }
            Application.Run(new DownloadManager(true, initialSource));
        }

        static void Screenshot(string[] args) {
            string path = args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "ariadock.png");
            bool demo = args.Length > 2 && args[2] == "--demo";
            try {
                using (var form = new DownloadManager(false)) {
                    form.SuppressBrowserRegistration = true;
                    form.PersistSettings = false;
                    form.Show();
                    Application.DoEvents();
                    if (demo) form.PopulateDemo();
                    System.Threading.Thread.Sleep(700);
                    Application.DoEvents();
                    form.Refresh();
                    Size size = form.ClientSize;
                    using (var bitmap = new Bitmap(size.Width, size.Height)) {
                        form.DrawToBitmap(bitmap, new Rectangle(0, 0, size.Width, size.Height));
                        bitmap.Save(path, ImageFormat.Png);
                    }
                    form.Close();
                }
            } catch (Exception ex) {
                try { File.WriteAllText(path + ".error.txt", ex.ToString()); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                Environment.ExitCode = 1;
            }
        }
    }
}
