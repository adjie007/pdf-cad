using System;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace PdfCad
{
    internal static class Program
    {
        // Tanpa argumen membuka jendela. Mode baris perintah:
        //   PdfCAD.exe --convert input.pdf halaman keluaran.dwg [--keep]
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length >= 4 && args[0] == "--convert") return Convert(args);

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var splash = new Splash()) splash.ShowDialog();
            var form = new MainForm();
            if (args.Length == 1 && File.Exists(args[0])) form.Shown += (s, e) => form.OpenPath(args[0]);
            Application.Run(form);
            return 0;
        }

        private static int Convert(string[] args)
        {
            try
            {
                int page = int.Parse(args[2], CultureInfo.InvariantCulture);
                Area? area = null;
                Area ink;
                using (Rendered rendered = PdfPage.Render(args[1], page).GetAwaiter().GetResult())
                {
                    ink = rendered.Ink;
                    if (Array.IndexOf(args, "--keep") < 0) area = PdfPage.DetectArea(rendered);
                }
                if (area.HasValue)
                    Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "area {0:0.0} {1:0.0} {2:0.0} {3:0.0}",
                        area.Value.Left, area.Value.Bottom, area.Value.Right, area.Value.Top));
                Converter.Convert(args[1], page, Path.GetFullPath(args[3]), area, ink, 1.0);
                Console.WriteLine("ok " + args[3]);
                return 0;
            }
            catch (Exception error)
            {
                Console.WriteLine("gagal: " + error.Message);
                return 1;
            }
        }
    }
}
