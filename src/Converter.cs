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

        // area == null berarti frame dan kop dipertahankan.
        public static void Convert(string pdf, int page, string target, Area? area, Area ink, double scale)
        {
            string extension = Path.GetExtension(target).ToLowerInvariant();
            if (extension != ".dwg" && extension != ".dxf")
                throw new InvalidOperationException("Format keluaran harus .dwg atau .dxf.");

            string work = Path.Combine(Path.GetTempPath(), "pdfcad_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                string source = Path.Combine(work, "in.pdf");
                File.Copy(pdf, source);
                string result = Path.Combine(work, "result" + extension);
                string imageList = Path.Combine(work, "images.txt");
                string imageFolder = Ascii(Path.GetFileNameWithoutExtension(target)) + "_images";

                string log = RunScript(work, BuildScript(source, page, result, imageList, imageFolder,
                                                         Path.Combine(work, "images"), area, ink, scale));
                if (!File.Exists(result))
                {
                    string saved = Path.Combine(Path.GetTempPath(), "pdfcad_log.txt");
                    File.WriteAllText(saved, log, Encoding.UTF8);
                    throw new InvalidOperationException("Halaman " + page + " gagal dikonversi. Log: " + saved);
                }

                CopyImages(imageList, Path.Combine(Path.GetDirectoryName(Path.GetFullPath(target)), imageFolder));
                File.Copy(result, target, true);
            }
            finally
            {
                try { Directory.Delete(work, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private static List<string> BuildScript(string source, int page, string result, string imageList,
                                                string imageFolder, string imageWork, Area? area, Area ink, double scale)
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
            lines.Add("(if s (repeat (sslength s) (setq def (cdr (assoc 340 (entget (ssname s i)))) d (entget def) path (cdr (assoc 1 d))) (if (/= (substr path 1 1) \".\") (progn (write-line path f) (entmod (subst (cons 1 (strcat \".\\\\" + imageFolder + "\\\\\" (vl-filename-base path) (vl-filename-extension path))) (assoc 1 d) d)))) (setq i (1+ i))))");
            lines.Add("(close f)");

            lines.Add("_.SAVEAS");
            if (result.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase))
                lines.AddRange(new[] { "DXF", "16" });
            else
                lines.Add("2018");
            lines.Add("\"" + result + "\"");
            lines.Add("(mapcar 'setvar (list " + variables + ") old)");
            lines.Add("_.QUIT");
            lines.Add("_Y");
            return lines;
        }

        private static string RunScript(string work, List<string> lines)
        {
            string script = Path.Combine(work, "run.scr");
            File.WriteAllLines(script, lines, Encoding.Default);

            var info = new ProcessStartInfo(FindAutoCad(), "/s \"" + script + "\"")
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
