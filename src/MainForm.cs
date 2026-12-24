using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PdfCad
{
    internal sealed class Preview : Control
    {
        public Preview()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Color.FromArgb(138, 138, 138);
            Cursor = Cursors.Cross;
        }
    }

    internal sealed class MainForm : Form
    {
        private readonly Preview preview = new Preview { Dock = DockStyle.Fill };
        private readonly NumericUpDown pageBox = new NumericUpDown { Minimum = 1, Maximum = 9999, Width = 70 };
        private readonly Label total = new Label { AutoSize = true, Margin = new Padding(3, 7, 3, 0) };
        private readonly RadioButton remove = new RadioButton { Text = "Hapus", AutoSize = true, Checked = true };
        private readonly RadioButton keep = new RadioButton { Text = "Pertahankan", AutoSize = true };
        private readonly RadioButton dwg = new RadioButton { Text = "DWG", AutoSize = true, Checked = true };
        private readonly RadioButton dxf = new RadioButton { Text = "DXF", AutoSize = true };
        private readonly TextBox scaleBox = new TextBox { Text = "1", Width = 60 };
        private readonly Label status = new Label { AutoSize = true, Text = "Pilih file PDF atau arsip (ZIP, RAR, 7z) untuk memulai." };
        private readonly ProgressBar progress = new ProgressBar { Width = 140, Style = ProgressBarStyle.Marquee, Visible = false };
        private readonly List<Control> busyControls = new List<Control>();

        private string pdf;
        private string extracted;   // folder sementara berisi PDF dari arsip
        private Rendered page;
        private int shownPage;
        private Area area, detected;
        private Point? dragStart;
        private Point dragEnd;
        private bool busy;

        public MainForm()
        {
            Text = "Pdf CAD " + Updater.Current.ToString(3);
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.Dpi;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Size = new Size(1100, 800);
            MinimumSize = new Size(900, 560);
            StartPosition = FormStartPosition.CenterScreen;

            var open = Button("Buka...", (s, e) => OpenPdf());
            var show = Button("Tampilkan", async (s, e) => await LoadPage());
            var file = Row(open, Caption("Halaman"), pageBox, show, total);

            var reset = Button("Deteksi ulang area", (s, e) => { area = detected; preview.Invalidate(); });
            // Tiap kelompok radio punya panel sendiri supaya pilihannya tidak saling membatalkan.
            var options = Row(Caption("Frame + kop"), Row(remove, keep), reset,
                              Caption("Format"), Row(dwg, dxf), Caption("Faktor skala"), scaleBox);
            busyControls.Add(options);
            busyControls.Add(file);

            var one = Button("Ekspor halaman ini...", async (s, e) => await ExportOne());
            var all = Button("Ekspor semua halaman...", async (s, e) => await ExportAll());
            var actions = Row(progress, one, all);
            actions.Dock = DockStyle.Right;
            busyControls.Add(actions);
            status.Location = new Point(8, 12);
            var footer = new Panel { Dock = DockStyle.Bottom, Height = 44 };
            footer.Controls.Add(status);
            footer.Controls.Add(actions);

            file.Dock = DockStyle.Top;
            options.Dock = DockStyle.Top;
            Controls.Add(preview);
            Controls.Add(options);
            Controls.Add(file);
            Controls.Add(footer);

            remove.CheckedChanged += (s, e) => preview.Invalidate();
            preview.Paint += PaintPreview;
            preview.MouseDown += (s, e) =>
            {
                if (page != null && remove.Checked && !busy && e.Button == MouseButtons.Left) dragStart = dragEnd = e.Location;
            };
            preview.MouseMove += (s, e) => { if (dragStart.HasValue) { dragEnd = e.Location; preview.Invalidate(); } };
            preview.MouseUp += EndDrag;
            Shown += async (s, e) => await CheckUpdate();
            FormClosing += (s, e) =>
            {
                if (busy && MessageBox.Show(this, "Konversi masih berjalan. Tutup aplikasi?", "Tutup",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.No) e.Cancel = true;
            };
            FormClosed += (s, e) => Delete(extracted);
        }

        private static FlowLayoutPanel Row(params Control[] controls)
        {
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Padding = new Padding(2) };
            row.Controls.AddRange(controls);
            return row;
        }

        private static Label Caption(string text)
        {
            return new Label { Text = text, AutoSize = true, Margin = new Padding(14, 7, 3, 0) };
        }

        private static Button Button(string text, EventHandler click)
        {
            var button = new Button { Text = text, AutoSize = true };
            button.Click += click;
            return button;
        }

        private void SetBusy(bool value, string message)
        {
            busy = value;
            progress.Visible = value;
            foreach (var control in busyControls)
                foreach (Control child in control.Controls)
                    if (child != progress) child.Enabled = !value;
            if (message != null) status.Text = message;
        }

        private void Fail(Exception error)
        {
            SetBusy(false, "Gagal.");
            MessageBox.Show(this, error.Message, "Gagal", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private void OpenPdf()
        {
            using (var dialog = new OpenFileDialog { Filter = Archive.Filter, Title = "Pilih PDF atau arsip" })
            {
                if (dialog.ShowDialog(this) == DialogResult.OK) OpenPath(dialog.FileName);
            }
        }

        public async void OpenPath(string path)
        {
            if (busy) return;
            if (!Archive.IsArchive(path))
            {
                Delete(extracted);
                extracted = null;
                await SetPdf(path, Path.GetFileName(path));
                return;
            }

            string folder = Path.Combine(Path.GetTempPath(), "pdfcad_arsip_" + Guid.NewGuid().ToString("N"));
            SetBusy(true, "Mengekstrak " + Path.GetFileName(path) + "...");
            ArchivedPdf chosen = null;
            try
            {
                var files = await Task.Run(() => Archive.Extract(path, folder));
                SetBusy(false, "");
                chosen = files.Count == 1 ? files[0] : Choose(files);
            }
            catch (Exception error) { Fail(error); }

            if (chosen == null)
            {
                Delete(folder);
                return;
            }
            Delete(extracted);
            extracted = folder;
            await SetPdf(chosen.Path, Path.GetFileName(path) + " > " + chosen.Name);
        }

        private ArchivedPdf Choose(List<ArchivedPdf> files)
        {
            using (var dialog = new Form
            {
                Text = "Pilih PDF di dalam arsip", Font = Font, Size = new Size(560, 420),
                StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false,
                MinimizeBox = false, MaximizeBox = false, ShowIcon = false
            })
            {
                var list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true };
                foreach (var file in files) list.Items.Add(file);
                list.SelectedIndex = 0;
                var ok = new Button { Text = "Buka", AutoSize = true, DialogResult = DialogResult.OK };
                var cancel = new Button { Text = "Batal", AutoSize = true, DialogResult = DialogResult.Cancel };
                var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
                buttons.Controls.Add(cancel);
                buttons.Controls.Add(ok);
                list.DoubleClick += (s, e) => dialog.DialogResult = DialogResult.OK;
                dialog.Controls.Add(list);
                dialog.Controls.Add(buttons);
                dialog.AcceptButton = ok;
                dialog.CancelButton = cancel;
                return dialog.ShowDialog(this) == DialogResult.OK ? (ArchivedPdf)list.SelectedItem : null;
            }
        }

        private static void Delete(string folder)
        {
            if (folder == null) return;
            try { Directory.Delete(folder, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private async Task SetPdf(string path, string label)
        {
            pdf = path;
            Text = "Pdf CAD " + Updater.Current.ToString(3) + " : " + label;
            pageBox.Maximum = 9999;
            pageBox.Value = 1;
            total.Text = "";
            await LoadPage();
        }

        private async Task LoadPage()
        {
            if (busy || pdf == null) return;
            int number = (int)pageBox.Value;
            SetBusy(true, "Memuat halaman " + number + "...");
            try
            {
                if (page != null) { page.Dispose(); page = null; }
                preview.Invalidate();
                Rendered rendered = await PdfPage.Render(pdf, number);
                detected = area = await Task.Run(() => PdfPage.DetectArea(rendered));
                page = rendered;
                // Lepaskan dokumen PDF dan buffer render sekarang, bukan menunggu GC berikutnya.
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                shownPage = number;
                pageBox.Maximum = rendered.PageCount;
                total.Text = "dari " + rendered.PageCount;
                SetBusy(false, "Halaman " + number + " siap. Seret di pratinjau untuk mengubah area.");
                preview.Invalidate();
            }
            catch (Exception error) { Fail(error); }
        }

        private RectangleF ImageBounds()
        {
            float zoom = Math.Min((preview.Width - 16f) / page.Image.Width, (preview.Height - 16f) / page.Image.Height);
            float w = page.Image.Width * zoom, h = page.Image.Height * zoom;
            return new RectangleF((preview.Width - w) / 2, (preview.Height - h) / 2, w, h);
        }

        private void PaintPreview(object sender, PaintEventArgs e)
        {
            if (page == null) return;
            var bounds = ImageBounds();
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            e.Graphics.DrawImage(page.Image, bounds);
            if (!remove.Checked) return;
            using (var pen = new Pen(Color.FromArgb(224, 0, 0), 2))
            {
                if (dragStart.HasValue)
                {
                    var a = dragStart.Value;
                    e.Graphics.DrawRectangle(pen, Math.Min(a.X, dragEnd.X), Math.Min(a.Y, dragEnd.Y),
                                             Math.Abs(a.X - dragEnd.X), Math.Abs(a.Y - dragEnd.Y));
                    return;
                }
                float sx = (float)(bounds.Width / page.WidthMm), sy = (float)(bounds.Height / page.HeightMm);
                e.Graphics.DrawRectangle(pen, bounds.Left + (float)area.Left * sx, bounds.Bottom - (float)area.Top * sy,
                                         (float)(area.Right - area.Left) * sx, (float)(area.Top - area.Bottom) * sy);
            }
        }

        private void EndDrag(object sender, MouseEventArgs e)
        {
            if (!dragStart.HasValue) return;
            Point start = dragStart.Value;
            dragStart = null;
            // Klik tanpa seretan tidak mengubah area.
            if (page != null && Math.Abs(e.X - start.X) > 8 && Math.Abs(e.Y - start.Y) > 8)
            {
                var b = ImageBounds();
                Func<int, double> mmX = x => Math.Max(0, Math.Min(1, (x - b.Left) / b.Width)) * page.WidthMm;
                Func<int, double> mmY = y => Math.Max(0, Math.Min(1, (b.Bottom - y) / b.Height)) * page.HeightMm;
                area = new Area
                {
                    Left = mmX(Math.Min(start.X, e.X)),
                    Right = mmX(Math.Max(start.X, e.X)),
                    Bottom = mmY(Math.Max(start.Y, e.Y)),
                    Top = mmY(Math.Min(start.Y, e.Y))
                };
            }
            preview.Invalidate();
        }

        private bool TryScale(out double scale)
        {
            bool ok = double.TryParse(scaleBox.Text.Trim().Replace(',', '.'), NumberStyles.Float,
                                      CultureInfo.InvariantCulture, out scale)
                      && scale >= 0.0001 && scale <= 1000000;
            if (!ok)
                MessageBox.Show(this, "Faktor skala harus angka antara 0,0001 dan 1000000.", "Skala",
                                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return ok;
        }

        private string Extension
        {
            get { return dxf.Checked ? "dxf" : "dwg"; }
        }

        private async Task ExportOne()
        {
            if (busy) return;
            if (page == null) { status.Text = "Tampilkan satu halaman dulu."; return; }
            double scale;
            if (!TryScale(out scale)) return;

            string kind = Extension, target;
            using (var dialog = new SaveFileDialog
            {
                Filter = kind.ToUpperInvariant() + "|*." + kind,
                DefaultExt = kind,
                FileName = Path.GetFileNameWithoutExtension(pdf) + "_hal" + shownPage + "." + kind
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                target = dialog.FileName;
            }

            string source = pdf;
            int number = shownPage;
            Area? crop = remove.Checked ? area : (Area?)null;
            Area ink = page.Ink;
            SetBusy(true, "Mengonversi dengan AutoCAD...");
            try
            {
                await Task.Run(() => Converter.Convert(source, number, target, crop, ink, scale));
                SetBusy(false, "Tersimpan: " + target);
            }
            catch (Exception error) { Fail(error); }
        }

        // Tiap halaman memakai area deteksi otomatisnya, bukan kotak yang digambar manual.
        private async Task ExportAll()
        {
            if (busy) return;
            if (page == null) { status.Text = "Buka PDF dulu."; return; }
            double scale;
            if (!TryScale(out scale)) return;

            string folder, kind = Extension, source = pdf;
            using (var dialog = new FolderBrowserDialog { Description = "Folder untuk file " + kind.ToUpperInvariant() })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                folder = dialog.SelectedPath;
            }

            int count = page.PageCount;
            var targets = new string[count];
            var existing = new List<int>();
            for (int i = 0; i < count; i++)
            {
                string name = Path.GetFileNameWithoutExtension(source) + "_hal" + (i + 1).ToString("00");
                targets[i] = Path.Combine(folder, name + "." + kind);
                // Folder gambar ikut dihitung karena isinya juga bisa tertimpa.
                if (File.Exists(targets[i]) || Directory.Exists(Path.Combine(folder, name + "_images"))) existing.Add(i);
            }
            bool overwrite = false;
            if (existing.Count > 0)
            {
                var answer = MessageBox.Show(this,
                    existing.Count + " dari " + count + " halaman sudah ada di folder ini.\n\n" +
                    "Ya: timpa.\nTidak: lewati yang sudah ada.\nBatal: tidak mengekspor.",
                    "File sudah ada", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (answer == DialogResult.Cancel) return;
                overwrite = answer == DialogResult.Yes;
            }
            int skipped = overwrite ? 0 : existing.Count;
            bool crop = remove.Checked;
            var failed = new List<string>();
            SetBusy(true, "Memulai ekspor...");
            for (int number = 1; number <= count; number++)
            {
                if (!overwrite && existing.Contains(number - 1)) continue;
                status.Text = "Mengekspor halaman " + number + " dari " + count + "...";
                try
                {
                    Area? chosen = null;
                    Area ink;
                    using (Rendered rendered = await PdfPage.Render(source, number))
                    {
                        ink = rendered.Ink;
                        if (crop) chosen = PdfPage.DetectArea(rendered);
                    }
                    int current = number;
                    string target = targets[number - 1];
                    await Task.Run(() => Converter.Convert(source, current, target, chosen, ink, scale));
                }
                catch (Exception error) { failed.Add("Halaman " + number + ": " + error.Message); }
            }
            SetBusy(false, "Selesai: " + (count - failed.Count - skipped) + " dari " + count + " halaman" +
                           (skipped > 0 ? " (" + skipped + " dilewati)" : "") + " di " + folder);
            if (failed.Count > 0)
                MessageBox.Show(this, string.Join("\n", failed.GetRange(0, Math.Min(10, failed.Count))),
                                "Sebagian gagal", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private async Task CheckUpdate()
        {
            Updater.RemoveOldVersion();
            Release release;
            // Tanpa internet aplikasi tetap dipakai seperti biasa.
            try { release = await Updater.Check(); }
            catch (Exception) { return; }
            if (release == null || busy) return;

            if (MessageBox.Show(this, "Versi " + release.Version.ToString(3) + " tersedia. Pasang sekarang?", "Pembaruan",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            SetBusy(true, "Mengunduh pembaruan...");
            try
            {
                await Updater.Install(release);
                SetBusy(false, null);
                Close();
            }
            catch (Exception error) { Fail(error); }
        }
    }
}
