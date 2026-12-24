using System.Drawing;
using System.Windows.Forms;

namespace PdfCad
{
    // Layar pembuka singkat; gambarnya tertanam di dalam exe.
    internal sealed class Splash : Form
    {
        public Splash()
        {
            using (var stream = typeof(Splash).Assembly.GetManifestResourceStream("splash.png"))
            using (var source = new Bitmap(stream))
                // Disalin, karena GDI+ butuh aliran sumber tetap terbuka selama gambar aslinya dipakai.
                BackgroundImage = new Bitmap(source);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = BackgroundImage.Size;
            ShowInTaskbar = false;
            TopMost = true;

            var timer = new Timer { Interval = 1200 };
            timer.Tick += (s, e) => { timer.Dispose(); Close(); };
            Shown += (s, e) => timer.Start();
            Click += (s, e) => Close();
        }
    }
}
