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
            BackColor = Theme.Canvas;
            Cursor = Cursors.Cross;
        }
    }

    internal sealed class MainForm : Form
    {
        private readonly Preview preview = new Preview { Dock = DockStyle.Fill, AllowDrop = true };
        private readonly NumericUpDown pageBox = new NumericUpDown { Minimum = 1, Maximum = 9999, Width = 80 };
        private readonly Label total = new Label { AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(8, 5, 0, 0) };
        private readonly RadioButton remove = Theme.Segment("Hapus", true);
        private readonly RadioButton keep = Theme.Segment("Pertahankan", false);
        private readonly RadioButton dwg = Theme.Segment("DWG", true);
        private readonly RadioButton dxf = Theme.Segment("DXF", false);
        private readonly TextBox scaleBox = new TextBox { Text = "1", Width = 80, BorderStyle = BorderStyle.FixedSingle };
        private readonly Label status = new Label
        {
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true,
            ForeColor = Theme.Muted, Text = "Pilih file PDF atau arsip (ZIP, RAR, 7z) untuk memulai."
        };
        private readonly ProgressBar progress = new ProgressBar { Width = 160, Dock = DockStyle.Right, Style = ProgressBarStyle.Marquee, Visible = false };
        private readonly Button updateButton = Theme.Button("Periksa pembaruan", Color.White, Theme.Ink);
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
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Color.White;
            ForeColor = Theme.Ink;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            ClientSize = new Size(1140, 760);
            MinimumSize = new Size(960, 700);
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;

            Controls.Add(preview);
            Controls.Add(BuildStatusBar());
            Controls.Add(BuildSidebar());
            Controls.Add(BuildHeader());
            ResumeLayout(false);
            PerformLayout();

            pageBox.KeyDown += async (s, e) =>
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                await LoadPage();
            };
            preview.DragEnter += (s, e) =>
            {
                if (!busy && e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
            };
            preview.DragDrop += (s, e) => OpenPath(((string[])e.Data.GetData(DataFormats.FileDrop))[0]);

            remove.CheckedChanged += (s, e) => preview.Invalidate();
            preview.Paint += PaintPreview;
            preview.MouseDown += (s, e) =>
            {
                if (page != null && remove.Checked && !busy && e.Button == MouseButtons.Left) dragStart = dragEnd = e.Location;
            };
            preview.MouseMove += (s, e) => { if (dragStart.HasValue) { dragEnd = e.Location; preview.Invalidate(); } };
            preview.MouseUp += EndDrag;
            Shown += async (s, e) => await CheckUpdate(false);
            FormClosing += (s, e) =>
            {
                if (busy && MessageBox.Show(this, "Konversi masih berjalan. Tutup aplikasi?", "Tutup",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.No) e.Cancel = true;
            };
            FormClosed += (s, e) => Delete(extracted);
        }

        private Control BuildHeader()
        {
            var header = new Panel { Dock = DockStyle.Top, Height = 64, BackColor = Theme.Navy };
            var logo = new PictureBox
            {
                Image = Icon.ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom,
                Location = new Point(18, 14), Size = new Size(36, 36)
            };
            var name = new Label
            {
                Text = "Pdf CAD", ForeColor = Color.White, AutoSize = true,
                Font = new Font("Segoe UI Semibold", 15f), Location = new Point(64, 8)
            };
            var subtitle = new Label
            {
                Text = "PDF ke DWG dan DXF", ForeColor = Color.FromArgb(185, 201, 217),
                AutoSize = true, Location = new Point(66, 38), Font = new Font("Segoe UI", 8.5f)
            };
            header.Controls.AddRange(new Control[] { logo, name, subtitle });
            return header;
        }

        private Control BuildSidebar()
        {
            var side = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(18, 16, 18, 14) };
            side.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Action<Control> add = control =>
            {
                side.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                side.Controls.Add(control);
            };

            var open = Theme.Button("Buka PDF atau arsip", Theme.Navy, Color.White);
            open.Click += (s, e) => OpenPdf();
            open.Dock = DockStyle.Top;
            add(open);

            add(Theme.Caption("Halaman"));
            var pageRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            var show = Theme.Button("Tampilkan", Color.White, Theme.Ink);
            show.Size = new Size(92, 30);
            show.Margin = new Padding(8, 0, 0, 0);
            show.Click += async (s, e) => await LoadPage();
            pageBox.Margin = new Padding(0, 3, 0, 0);
            pageRow.Controls.AddRange(new Control[] { pageBox, total, show });
            add(pageRow);

            add(Theme.Caption("Frame dan kop"));
            add(Segments(remove, keep));
            var reset = Theme.Button("Deteksi ulang area", Color.White, Theme.Ink);
            reset.Click += (s, e) => { area = detected; preview.Invalidate(); };
            reset.Dock = DockStyle.Top;
            reset.Height = 32;
            add(reset);

            add(Theme.Caption("Format keluaran"));
            add(Segments(dwg, dxf));
            add(Theme.Caption("Faktor skala"));
            add(scaleBox);

            // Baris kosong mendorong tombol ekspor ke bawah.
            side.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            side.Controls.Add(new Panel { Height = 0 });

            var one = Theme.Button("Ekspor halaman ini", Theme.Orange, Theme.Navy);
            one.Font = new Font("Segoe UI Semibold", 10f);
            one.Click += async (s, e) => await ExportOne();
            var all = Theme.Button("Ekspor semua ke 1 file", Color.White, Theme.Ink);
            all.Click += async (s, e) => await ExportAll();
            updateButton.Click += async (s, e) => await CheckUpdate(true);
            foreach (var button in new[] { one, all, updateButton })
            {
                button.Dock = DockStyle.Top;
                add(button);
            }
            add(new Label
            {
                Text = "Versi " + Updater.Current.ToString(3), ForeColor = Theme.Muted,
                AutoSize = false, Height = 20, Dock = DockStyle.Top, TextAlign = ContentAlignment.MiddleCenter
            });

            busyControls.Add(side);
            var frame = new Panel { Dock = DockStyle.Left, Width = 280 };
            frame.Controls.Add(side);
            frame.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 1, BackColor = Theme.Line });
            return frame;
        }

        private static Control Segments(RadioButton first, RadioButton second)
        {
            var row = new TableLayoutPanel { ColumnCount = 2, Height = 40, Dock = DockStyle.Top, Margin = new Padding(0) };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            first.Dock = second.Dock = DockStyle.Fill;
            first.Margin = new Padding(3, 0, 0, 6);
            second.Margin = new Padding(0, 0, 3, 6);
            row.Controls.Add(first, 0, 0);
            row.Controls.Add(second, 1, 0);
            return row;
        }

        private Control BuildStatusBar()
        {
            var bar = new Panel { Dock = DockStyle.Bottom, Height = 34, Padding = new Padding(14, 7, 14, 7) };
            bar.Controls.Add(status);
            bar.Controls.Add(progress);
            return bar;
        }

        private void SetBusy(bool value, string message)
        {
            busy = value;
            progress.Visible = value;
            foreach (var control in busyControls) control.Enabled = !value;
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
            if (page == null)
            {
                using (var title = new Font("Segoe UI Semibold", 14f))
                {
                    const TextFormatFlags centre = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter;
                    TextRenderer.DrawText(e.Graphics, "Seret file PDF, ZIP, RAR, atau 7z ke sini", title,
                        preview.ClientRectangle, Theme.Muted, centre);
                }
                return;
            }
            var bounds = ImageBounds();
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            e.Graphics.DrawImage(page.Image, bounds);
            if (!remove.Checked) return;
            using (var pen = new Pen(Theme.Orange, 3))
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

        // Semua halaman masuk satu file; tiap halaman memakai area deteksi otomatisnya.
        private async Task ExportAll()
        {
            if (busy) return;
            if (page == null) { status.Text = "Buka PDF dulu."; return; }
            double scale;
            if (!TryScale(out scale)) return;

            string kind = Extension, source = pdf, target;
            using (var dialog = new SaveFileDialog
            {
                Title = "Simpan semua halaman ke satu file",
                Filter = kind.ToUpperInvariant() + "|*." + kind,
                DefaultExt = kind,
                FileName = Path.GetFileNameWithoutExtension(pdf) + "_semua." + kind
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                target = dialog.FileName;
            }

            int count = page.PageCount;
            bool crop = remove.Checked;
            SetBusy(true, "Menyiapkan halaman...");
            try
            {
                var pages = new List<Converter.Page>();
                for (int number = 1; number <= count; number++)
                {
                    status.Text = "Membaca halaman " + number + " dari " + count + "...";
                    using (Rendered rendered = await PdfPage.Render(source, number))
                        pages.Add(new Converter.Page
                        {
                            Number = number,
                            Ink = rendered.Ink,
                            Area = crop ? PdfPage.DetectArea(rendered) : (Area?)null
                        });
                }

                Action<string> report = message => BeginInvoke((Action)(() => status.Text = message));
                var failed = await Task.Run(() => Converter.ConvertMerged(source, pages, target, scale, report));
                SetBusy(false, "Tersimpan: " + target + " (" + (count - failed.Count) + " halaman)");
                if (failed.Count > 0)
                    MessageBox.Show(this, string.Join("\n", failed.GetRange(0, Math.Min(10, failed.Count))),
                                    "Sebagian halaman tidak masuk", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception error) { Fail(error); }
        }

        // manual == true: diminta lewat tombol, jadi hasil dan kegagalannya selalu diberitahukan.
        private async Task CheckUpdate(bool manual)
        {
            if (!manual) Updater.RemoveOldVersion();
            if (busy) return;
            Release release;
            updateButton.Enabled = false;
            try { release = await Updater.Check(); }
            catch (Exception error)
            {
                // Saat dibuka tanpa internet, aplikasi tetap dipakai seperti biasa.
                if (manual)
                    MessageBox.Show(this, "Tidak bisa memeriksa pembaruan: " + error.Message, "Pembaruan",
                                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            finally { updateButton.Enabled = true; }

            if (release == null)
            {
                if (manual)
                    MessageBox.Show(this, "Anda sudah memakai versi terbaru (" + Updater.Current.ToString(3) + ").",
                                    "Pembaruan", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (busy) return;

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
