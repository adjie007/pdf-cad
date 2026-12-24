using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.Data.Pdf;
using Windows.Foundation;
using Windows.Storage;
using Windows.Storage.Streams;

namespace PdfCad
{
    internal sealed class Rendered : IDisposable
    {
        public Bitmap Image;
        public double WidthMm, HeightMm;
        public int PageCount;
        public Area Ink;

        public void Dispose() { Image.Dispose(); }
    }

    // Pratinjau memakai perender PDF bawaan Windows, tanpa pustaka tambahan.
    internal static class PdfPage
    {
        private const uint RenderWidth = 1600;

        public static async Task<Rendered> Render(string path, int page)
        {
            StorageFile file = await Wait(StorageFile.GetFileFromPathAsync(Path.GetFullPath(path)));
            PdfDocument document = await Wait(PdfDocument.LoadFromFileAsync(file));
            if (page < 1 || page > document.PageCount)
                throw new InvalidOperationException("PDF ini hanya punya " + document.PageCount + " halaman.");

            using (global::Windows.Data.Pdf.PdfPage source = document.GetPage((uint)(page - 1)))
            using (var stream = new InMemoryRandomAccessStream())
            {
                var options = new PdfPageRenderOptions { DestinationWidth = RenderWidth };
                await Wait(source.RenderToStreamAsync(stream, options));
                var png = new byte[stream.Size];
                using (var reader = new DataReader(stream.GetInputStreamAt(0)))
                {
                    await Wait<uint>(reader.LoadAsync((uint)png.Length));
                    reader.ReadBytes(png);
                }
                using (var memory = new MemoryStream(png))
                using (var loaded = new Bitmap(memory))
                {
                    var result = new Rendered
                    {
                        Image = loaded.Clone(new Rectangle(0, 0, loaded.Width, loaded.Height), PixelFormat.Format24bppRgb),
                        // Ukuran halaman dari Windows dalam satuan 1/96 inci.
                        WidthMm = source.Size.Width * 25.4 / 96.0,
                        HeightMm = source.Size.Height * 25.4 / 96.0,
                        PageCount = (int)document.PageCount
                    };
                    result.Ink = InkBounds(result);
                    return result;
                }
            }
        }

        // Adaptor await untuk operasi WinRT; compiler bawaan Windows tidak bisa memakai milik .NET.
        private static Task<T> Wait<T>(IAsyncOperation<T> operation)
        {
            var source = new TaskCompletionSource<T>();
            operation.Completed = (o, status) =>
            {
                if (status == AsyncStatus.Completed) source.SetResult(o.GetResults());
                else source.SetException(o.ErrorCode ?? new OperationCanceledException());
            };
            return source.Task;
        }

        private static Task Wait(IAsyncAction action)
        {
            var source = new TaskCompletionSource<bool>();
            action.Completed = (a, status) =>
            {
                if (status == AsyncStatus.Completed) source.SetResult(true);
                else source.SetException(a.ErrorCode ?? new OperationCanceledException());
            };
            return source.Task;
        }

        private static Func<int, int, int> Lightness(Bitmap image)
        {
            var data = image.LockBits(new Rectangle(0, 0, image.Width, image.Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            var bytes = new byte[data.Stride * image.Height];
            Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
            int stride = data.Stride;
            image.UnlockBits(data);
            return (x, y) =>
            {
                int i = y * stride + x * 3;
                return (bytes[i] + bytes[i + 1] + bytes[i + 2]) / 3;
            };
        }

        // Kotak terkecil yang memuat semua isi halaman.
        private static Area InkBounds(Rendered page)
        {
            int width = page.Image.Width, height = page.Image.Height;
            Func<int, int, int> light = Lightness(page.Image);
            int left = width, right = 0, top = height, bottom = 0;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    if (light(x, y) >= 240) continue;
                    left = Math.Min(left, x);
                    right = Math.Max(right, x + 1);
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y + 1);
                }
            if (right <= left || bottom <= top)
                throw new InvalidOperationException("Halaman ini kosong.");
            return new Area
            {
                Left = left * page.WidthMm / width,
                Right = right * page.WidthMm / width,
                Top = (height - top) * page.HeightMm / height,
                Bottom = (height - bottom) * page.HeightMm / height
            };
        }

        // Area gambar = bingkai terdalam. Hanya garis yang hampir setinggi halaman dihitung,
        // agar garis tabel dan isi foto tidak ikut.
        public static Area DetectArea(Rendered page)
        {
            int width = page.Image.Width, height = page.Image.Height;
            Func<int, int, int> light = Lightness(page.Image);

            // Cari garis vertikal bingkai dari tengah ke luar; ujung garis itu menentukan atas dan bawah.
            int left = 0, right = width, top = 0, bottom = height;
            for (int x = width / 2; x >= 0; x--)
            {
                int start, end;
                if (LongestRun(height, y => light(x, y) < 210, out start, out end) <= height * 0.9) continue;
                left = x; top = start; bottom = end;
                break;
            }
            for (int x = width / 2; x < width; x++)
            {
                int start, end;
                if (LongestRun(height, y => light(x, y) < 210, out start, out end) <= height * 0.9) continue;
                right = x;
                if (left == 0) { top = start; bottom = end; }
                break;
            }

            return new Area
            {
                Left = left * page.WidthMm / width,
                Right = right * page.WidthMm / width,
                Top = (height - top) * page.HeightMm / height,
                Bottom = (height - bottom) * page.HeightMm / height
            };
        }

        // Panjang deret gelap terpanjang, dengan toleransi celah 3 piksel.
        private static int LongestRun(int length, Func<int, bool> dark, out int start, out int end)
        {
            int best = 0, from = -1, last = -1;
            start = end = 0;
            for (int i = 0; i < length; i++)
            {
                if (!dark(i)) continue;
                if (from < 0 || i - last > 4) from = i;
                last = i;
                if (i - from + 1 > best) { best = i - from + 1; start = from; end = i; }
            }
            return best;
        }
    }
}
