using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace PdfCad
{
    // Area gambar dalam milimeter kertas, titik nol di kiri bawah halaman.
    internal struct Area
    {
        public double Left, Bottom, Right, Top;
    }

    // Semua pekerjaan CAD dilakukan AutoCAD Core Console lewat satu file skrip per halaman.
    internal static class Converter
    {
        // Bingkai yang menempel di tepi area tidak boleh ikut terpilih.
        private const double InsetMm = 0.7;

        public static string FindAutoCad()
        {
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Autodesk");
            string found = null;
            if (Directory.Exists(root))
            {
                found = Directory.GetDirectories(root, "AutoCAD *")
                    .Select(d => Path.Combine(d, "accoreconsole.exe"))
                    .Where(File.Exists)
                    .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                    .LastOrDefault();
            }
            if (found == null)
                throw new InvalidOperationException("AutoCAD tidak ditemukan. Butuh AutoCAD 2017 atau lebih baru.");
            return found;
        }

        // Satu halaman yang akan diekspor. Area == null berarti frame dan kop dipertahankan.
        public sealed class Page
        {
            public int Number;
            public Area? Area;
            public Area Ink;
        }

        public static void Convert(string pdf, int page, string target, Area? area, Area ink, double scale)
        {
            string extension = CheckExtension(target);
            string work = NewWorkFolder();
            try
            {
                string result = Path.Combine(work, "result" + extension);
                string imageFolder = Ascii(Path.GetFileNameWithoutExtension(target)) + "_images";
                string destination = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(target)), imageFolder);
                ConvertPage(work, pdf, new Page { Number = page, Area = area, Ink = ink }, result,
                            imageFolder, destination, null, scale);
                File.Copy(result, target, true);
            }
            finally { Remove(work); }
        }

        // Semua halaman masuk ke satu gambar, disusun dalam kisi dari kiri ke kanan, lalu ke bawah.
        // Mengembalikan daftar halaman yang gagal.
        public static List<string> ConvertMerged(string pdf, IList<Page> pages, string target, double scale,
                                                 Action<string> progress)
        {
            string extension = CheckExtension(target);
            string work = NewWorkFolder();
            try
            {
                string imageRoot = Ascii(Path.GetFileNameWithoutExtension(target)) + "_images";
                string destination = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(target)), imageRoot);
                var parts = new List<string>();
                var boxes = new List<double[]>();
                var failed = new List<string>();
                for (int i = 0; i < pages.Count; i++)
                {
                    progress("Mengonversi halaman " + pages[i].Number + " (" + (i + 1) + " dari " + pages.Count + ")...");
                    // Gambar tiap halaman diberi folder dan nama sendiri supaya tidak saling menimpa.
                    string key = "p" + pages[i].Number.ToString("000");
                    string folder = Path.Combine(work, key);
                    Directory.CreateDirectory(folder);
                    string part = Path.Combine(folder, "page.dwg");
                    try
                    {
                        boxes.Add(ConvertPage(folder, pdf, pages[i], part, imageRoot + "\\" + key,
                                              Path.Combine(destination, key), key + "_", scale));
                        parts.Add(part);
                    }
                    catch (InvalidOperationException error) { failed.Add("Halaman " + pages[i].Number + ": " + error.Message); }
                }
                if (parts.Count == 0)
                    throw new InvalidOperationException(failed.Count > 0 ? failed[0] : "Tidak ada halaman untuk diekspor.");

                progress("Menggabungkan " + parts.Count + " halaman menjadi satu file...");
                Merge(work, parts, boxes, target, extension);
                return failed;
            }
            finally { Remove(work); }
        }

        // Mengonversi satu halaman; mengembalikan batas gambar {minX, minY, maxX, maxY}.
        private static double[] ConvertPage(string work, string pdf, Page page, string result, string imageFolder,
                                            string imageDestination, string namePrefix, double scale)
        {
            string source = Path.Combine(work, "in.pdf");
            File.Copy(pdf, source);
            string imageList = Path.Combine(work, "images.txt");
            string boxFile = Path.Combine(work, "box.txt");

            string log = RunScript(work, BuildScript(source, page.Number, result, imageList, boxFile, imageFolder,
                                                     namePrefix, Path.Combine(work, "images"), page.Area, page.Ink, scale), null);
            if (!File.Exists(result) || !File.Exists(boxFile))
                Fail(log, "Halaman " + page.Number + " gagal dikonversi.");

            CopyImages(imageList, imageDestination);
            return File.ReadAllText(boxFile).Split(new[] { ' ', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                       .Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
        }

        private static void Merge(string work, List<string> parts, List<double[]> boxes, string target, string extension)
        {
            double cellWidth = boxes.Max(b => b[2] - b[0]) * 1.08, cellHeight = boxes.Max(b => b[3] - b[1]) * 1.08;
            int columns = (int)Math.Ceiling(Math.Sqrt(parts.Count));
            string result = Path.Combine(work, "merged" + extension);

            // INSUNITS 0 agar AutoCAD tidak mengubah ukuran halaman saat disisipkan.
            var lines = new List<string>
            {
                "(setq old (getvar \"FILEDIA\"))",
                "(setvar \"FILEDIA\" 0)",
                "(setvar \"INSUNITS\" 0)"
            };
            for (int i = 1; i < parts.Count; i++)
            {
                double x = boxes[0][0] + (i % columns) * cellWidth - boxes[i][0];
                double y = boxes[0][1] - (i / columns) * cellHeight - boxes[i][1];
                // Awalan * menyisipkan isi gambar sebagai objek biasa, bukan blok.
                lines.Add("(command \"_.-INSERT\" \"*" + Slash(parts[i]) + "\" \"_non\" \"" + Number(x) + "," + Number(y) + "\" 1 0)");
            }
            lines.AddRange(new[] { "(setvar \"INSUNITS\" 4)", "_.ZOOM", "_E", "_.SAVEAS" });
            lines.AddRange(SaveOptions(extension));
            lines.AddRange(new[] { "\"" + result + "\"", "(setvar \"FILEDIA\" old)", "_.QUIT", "_Y" });

            string log = RunScript(work, lines, parts[0]);
            if (!File.Exists(result)) Fail(log, "Penggabungan halaman gagal.");
            File.Copy(result, target, true);
        }

        private static string CheckExtension(string target)
        {
            string extension = Path.GetExtension(target).ToLowerInvariant();
            if (extension != ".dwg" && extension != ".dxf")
                throw new InvalidOperationException("Format keluaran harus .dwg atau .dxf.");
            return extension;
        }

        private static string[] SaveOptions(string extension)
        {
            return extension == ".dxf" ? new[] { "DXF", "16" } : new[] { "2018" };
        }

        private static string NewWorkFolder()
        {
            string work = Path.Combine(Path.GetTempPath(), "pdfcad_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            return work;
        }

        private static void Remove(string folder)
        {
            try { Directory.Delete(folder, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static void Fail(string log, string message)
        {
            string saved = Path.Combine(Path.GetTempPath(), "pdfcad_log.txt");
            File.WriteAllText(saved, log, Encoding.UTF8);
            throw new InvalidOperationException(message + " Log: " + saved);
        }

        private static List<string> BuildScript(string source, int page, string result, string imageList,
                                                string boxFile, string imageFolder, string namePrefix, string imageWork,
                                                Area? area, Area ink, double scale)
        {
            const string variables = "\"PDFIMPORTFILTER\" \"PDFIMPORTMODE\" \"PDFIMPORTIMAGEPATH\" \"CMDDIA\" \"FILEDIA\"";
            var lines = new List<string>
            {
                "(setq old (mapcar 'getvar (list " + variables + ")))",
                "(setvar \"CMDDIA\" 0)",
                "(setvar \"FILEDIA\" 0)",
                "(setvar \"PDFIMPORTFILTER\" 0)",
                "(setvar \"PDFIMPORTMODE\" 14)",
                "(setvar \"PDFIMPORTIMAGEPATH\" \"" + Slash(imageWork) + "\")",
                "_.-PDFIMPORT", "_File", "\"" + source + "\"", page.ToString(CultureInfo.InvariantCulture), "0,0", "1", "0",
                "_.ZOOM", "_E"
            };

            // Satuan hasil impor tergantung PDF-nya, jadi posisi pada halaman dipetakan lewat
            // batas isi: batas tinta di pratinjau sama dengan batas gambar di AutoCAD.
            lines.Add("(setq emin (getvar \"EXTMIN\") emax (getvar \"EXTMAX\"))");
            lines.Add("(setq kx (/ (- (car emax) (car emin)) " + Number(ink.Right - ink.Left) + ") ky (/ (- (cadr emax) (cadr emin)) " + Number(ink.Top - ink.Bottom) + "))");

            // PDFIMPORT 2018 mengubah sebagian titik sangat kecil menjadi garis panjang ke arah titik nol:
            // titik 1 dan 3 sama, titik 2 hampir sama, titik ujung tepat setengah koordinat titik 2. Buang hanya pola itu.
            lines.Add("(setq s (ssget \"_X\" '((0 . \"LWPOLYLINE\") (90 . 4) (410 . \"Model\"))) junk (ssadd) i 0)");
            lines.Add("(if s (repeat (sslength s) (setq e (ssname s i) v nil i (1+ i)) (foreach x (entget e) (if (= (car x) 10) (setq v (cons (cdr x) v)))) (setq v (reverse v) a (car v)) (if (and (equal a (cadr v) 0.05) (equal a (caddr v) 1e-6) (equal (cadddr v) (list (/ (car (cadr v)) 2.0) (/ (cadr (cadr v)) 2.0)) 1e-3) (> (distance a (cadddr v)) 1e-2)) (ssadd e junk))))");
            lines.Add("(if (> (sslength junk) 0) (command \"_.ERASE\" junk \"\"))");

            if (area.HasValue)
            {
                Area a = area.Value;
                string p1 = Map("x", a.Left + InsetMm - ink.Left) + " " + Map("y", a.Bottom + InsetMm - ink.Bottom);
                string p2 = Map("x", a.Right - InsetMm - ink.Left) + " " + Map("y", a.Top - InsetMm - ink.Bottom);
                // Sisakan objek yang menyentuh area. Gambar raster hanya terpilih lewat tepinya,
                // jadi raster juga disisakan bila titik tengahnya ada di dalam area.
                lines.Add("(setq p1 (list " + p1 + ") p2 (list " + p2 + ") all (ssget \"_X\" '((410 . \"Model\"))) keep (ssget \"_C\" p1 p2) i 0)");
                lines.Add("(if (and all keep) (repeat (sslength keep) (ssdel (ssname keep i) all) (setq i (1+ i))))");
                lines.Add("(defun mid (d) (mapcar '(lambda (o u v) (+ o (/ (+ (* u (car (cdr (assoc 13 d)))) (* v (cadr (cdr (assoc 13 d))))) 2.0))) (cdr (assoc 10 d)) (cdr (assoc 11 d)) (cdr (assoc 12 d))))");
                lines.Add("(if all (progn (setq i (1- (sslength all))) (while (>= i 0) (setq e (ssname all i) d (entget e)) (if (= (cdr (assoc 0 d)) \"IMAGE\") (progn (setq c (mid d)) (if (and (> (car c) (car p1)) (< (car c) (car p2)) (> (cadr c) (cadr p1)) (< (cadr c) (cadr p2))) (ssdel e all)))) (setq i (1- i)))))");
                lines.Add("(if (and all (> (sslength all) 0)) (command \"_.ERASE\" all \"\"))");
            }

            // PDF yang tidak membawa skala ukur masuk dalam inci; samakan ke milimeter.
            lines.Add("(setq total (* (if (< (max kx ky) 0.1) 25.4 1.0) " + Number(scale) + "))");
            lines.Add("(if (not (equal total 1.0 1e-9)) (command \"_.SCALE\" \"_ALL\" \"\" \"_non\" \"0,0\" total \"_.ZOOM\" \"_E\"))");

            // Lepaskan definisi raster yang objeknya sudah terhapus (logo di kop).
            lines.Add("(setq s (ssget \"_X\" '((0 . \"IMAGE\"))) used nil i 0 names nil)");
            lines.Add("(if s (repeat (sslength s) (setq used (cons (cdr (assoc 340 (entget (ssname s i)))) used) i (1+ i))))");
            lines.Add("(foreach x (dictsearch (namedobjdict) \"ACAD_IMAGE_DICT\") (cond ((= (car x) 3) (setq n (cdr x))) ((and (member (car x) '(350 360)) (not (member (cdr x) used))) (setq names (cons n names)))))");
            lines.Add("(foreach n names (command \"_.-IMAGE\" \"_Detach\" n))");

            // Tautan raster dibuat relatif supaya file CAD bisa dipindahkan bersama foldernya.
            lines.Add("(setq f (open \"" + Slash(imageList) + "\" \"w\") s (ssget \"_X\" '((0 . \"IMAGE\"))) i 0)");
            lines.Add("(if s (repeat (sslength s) (setq def (cdr (assoc 340 (entget (ssname s i)))) d (entget def) path (cdr (assoc 1 d))) (if (/= (substr path 1 1) \".\") (progn (write-line path f) (entmod (subst (cons 1 (strcat \".\\\\" + imageFolder.Replace("\\", "\\\\") + "\\\\\" (vl-filename-base path) (vl-filename-extension path))) (assoc 1 d) d)))) (setq i (1+ i))))");
            lines.Add("(close f)");

            if (namePrefix != null)
            {
                // Nama definisi gambar harus unik saat halaman digabung.
                lines.Add("(setq dict (cdr (assoc -1 (dictsearch (namedobjdict) \"ACAD_IMAGE_DICT\"))) names nil)");
                lines.Add("(if dict (foreach x (entget dict) (if (= (car x) 3) (setq names (cons (cdr x) names)))))");
                lines.Add("(foreach n names (dictrename dict n (strcat \"" + namePrefix + "\" n)))");
            }
            lines.Add("_.ZOOM");
            lines.Add("_E");
            lines.Add("(setq f (open \"" + Slash(boxFile) + "\" \"w\") emin (getvar \"EXTMIN\") emax (getvar \"EXTMAX\"))");
            lines.Add("(write-line (strcat (rtos (car emin) 2 6) \" \" (rtos (cadr emin) 2 6) \" \" (rtos (car emax) 2 6) \" \" (rtos (cadr emax) 2 6)) f)");
            lines.Add("(close f)");

            lines.Add("_.SAVEAS");
            lines.AddRange(SaveOptions(Path.GetExtension(result).ToLowerInvariant()));
            lines.Add("\"" + result + "\"");
            lines.Add("(mapcar 'setvar (list " + variables + ") old)");
            lines.Add("_.QUIT");
            lines.Add("_Y");
            return lines;
        }

        private static string RunScript(string work, List<string> lines, string drawing)
        {
            string script = Path.Combine(work, "run.scr");
            File.WriteAllLines(script, lines, Encoding.Default);

            var info = new ProcessStartInfo(FindAutoCad(),
                (drawing == null ? "" : "/i \"" + drawing + "\" ") + "/s \"" + script + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.Unicode,
                WorkingDirectory = work
            };
            using (var process = Process.Start(info))
            {
                var output = process.StandardOutput.ReadToEndAsync();
                if (!process.WaitForExit(600000))
                {
                    process.Kill();
                    throw new InvalidOperationException("AutoCAD tidak selesai dalam 10 menit.");
                }
                return output.Result;
            }
        }

        private static void CopyImages(string imageList, string destination)
        {
            if (!File.Exists(imageList)) return;
            foreach (string path in File.ReadAllLines(imageList, Encoding.Default))
            {
                if (!File.Exists(path)) continue;
                Directory.CreateDirectory(destination);
                File.Copy(path, Path.Combine(destination, Path.GetFileName(path)), true);
            }
        }

        // Ekspresi LISP: koordinat gambar untuk jarak (mm) dari tepi kiri atau bawah isi halaman.
        private static string Map(string axis, double offsetMm)
        {
            string origin = axis == "x" ? "(car emin)" : "(cadr emin)";
            return "(+ " + origin + " (* k" + axis + " " + Number(offsetMm) + "))";
        }

        private static string Number(double value)
        {
            return value.ToString("0.####", CultureInfo.InvariantCulture);
        }

        private static string Slash(string path)
        {
            return path.Replace('\\', '/');
        }

        // Nama folder gambar ditulis ke skrip AutoCAD, jadi hanya karakter aman.
        private static string Ascii(string name)
        {
            return new string(name.Select(c => c < 128 && (char.IsLetterOrDigit(c) || "-_. ".IndexOf(c) >= 0) ? c : '_').ToArray());
        }
    }
}
