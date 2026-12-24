using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace PdfCad
{
    internal sealed class ArchivedPdf
    {
        public string Name;   // lokasi di dalam arsip, untuk ditampilkan
        public string Path;   // salinan hasil ekstrak

        public override string ToString() { return Name; }
    }

    // Mengekstrak hanya file PDF dari arsip ke folder sementara.
    internal static class Archive
    {
        private const int MaxFiles = 500;
        private const long MaxBytes = 2L * 1024 * 1024 * 1024;

        public const string Filter = "PDF atau arsip|*.pdf;*.zip;*.rar;*.7z|PDF|*.pdf|Arsip|*.zip;*.rar;*.7z";

        public static bool IsArchive(string path)
        {
            string extension = System.IO.Path.GetExtension(path).ToLowerInvariant();
            return extension == ".zip" || extension == ".rar" || extension == ".7z";
        }

        public static List<ArchivedPdf> Extract(string archive, string destination)
        {
            archive = System.IO.Path.GetFullPath(archive);
            Directory.CreateDirectory(destination);
            var found = System.IO.Path.GetExtension(archive).ToLowerInvariant() == ".zip"
                ? ExtractZip(archive, destination)
                : ExtractWithTool(archive, destination);
            if (found.Count == 0)
                throw new InvalidOperationException("Tidak ada file PDF di dalam arsip ini.");
            return found.OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private static List<ArchivedPdf> ExtractZip(string archive, string destination)
        {
            var found = new List<ArchivedPdf>();
            long total = 0;
            using (ZipArchive zip = ZipFile.OpenRead(archive))
            {
                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    if (!entry.FullName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) continue;
                    total += entry.Length;
                    CheckLimits(found.Count + 1, total);

                    // Jalur di dalam arsip tidak dipakai untuk menulis, hanya nama filenya.
                    string name = entry.FullName.Split('/', '\\').Last();
                    foreach (char bad in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(bad, '_');
                    string folder = System.IO.Path.Combine(destination, found.Count.ToString());
                    Directory.CreateDirectory(folder);
                    string target = System.IO.Path.Combine(folder, name);
                    try { entry.ExtractToFile(target); }
                    catch (InvalidDataException)
                    {
                        throw new InvalidOperationException("Arsip tidak bisa dibaca. Arsip berkata sandi belum didukung.");
                    }
                    found.Add(new ArchivedPdf { Name = entry.FullName, Path = target });
                }
            }
            return found;
        }

        // RAR dan 7z dibaca tar.exe bawaan Windows, atau 7-Zip / WinRAR bila tar tidak sanggup.
        private static List<ArchivedPdf> ExtractWithTool(string archive, string destination)
        {
            string system = Environment.GetFolderPath(Environment.SpecialFolder.System);
            string programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var tools = new[]
            {
                new { Exe = System.IO.Path.Combine(system, "tar.exe"),
                      Arguments = "-xf \"{0}\" -C \"{1}\" --include \"*.[pP][dD][fF]\"" },
                new { Exe = System.IO.Path.Combine(programs, @"7-Zip\7z.exe"),
                      Arguments = "x -r -y -p- -o\"{1}\" \"{0}\" *.pdf" },
                new { Exe = System.IO.Path.Combine(programs, @"WinRAR\UnRAR.exe"),
                      Arguments = "x -r -y -p- \"{0}\" *.pdf \"{1}\\\\\"" }
            };

            int attempt = 0;
            foreach (var tool in tools.Where(t => File.Exists(t.Exe)))
            {
                // Tiap percobaan memakai folder baru supaya sisa ekstrak gagal tidak ikut terbaca.
                string folder = System.IO.Path.Combine(destination, "x" + attempt++);
                Directory.CreateDirectory(folder);
                string errors;
                if (!Run(tool.Exe, string.Format(tool.Arguments, archive, folder), out errors))
                {
                    // tar menganggap "tidak ada yang cocok" sebagai kegagalan; itu berarti arsip tanpa PDF.
                    bool noPdf = errors.Contains("Not found in archive") && !errors.Contains("ncrypt");
                    if (noPdf) return new List<ArchivedPdf>();
                    continue;
                }

                var files = Directory.GetFiles(folder, "*.pdf", SearchOption.AllDirectories);
                CheckLimits(files.Length, files.Sum(f => new FileInfo(f).Length));
                return files.Select(f => new ArchivedPdf { Name = f.Substring(folder.Length + 1), Path = f }).ToList();
            }
            throw new InvalidOperationException(
                "Arsip tidak bisa diekstrak. Arsip berkata sandi belum didukung; untuk format lain pasang 7-Zip.");
        }

        private static bool Run(string exe, string arguments, out string errors)
        {
            var info = new ProcessStartInfo(exe, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardError = true
            };
            using (var process = Process.Start(info))
            {
                // Ditutup agar permintaan kata sandi langsung gagal, bukan menunggu.
                process.StandardInput.Close();
                var output = process.StandardError.ReadToEndAsync();
                errors = "";
                if (!process.WaitForExit(300000))
                {
                    process.Kill();
                    return false;
                }
                errors = output.Result;
                return process.ExitCode == 0;
            }
        }

        private static void CheckLimits(int files, long bytes)
        {
            if (files > MaxFiles || bytes > MaxBytes)
                throw new InvalidOperationException("Arsip terlalu besar (maksimal 500 PDF atau 2 GB).");
        }
    }
}
