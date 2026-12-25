<img src="assets/logo.png" alt="Logo Pdf CAD" width="96">

# Pdf CAD

Aplikasi Windows untuk mengubah halaman PDF vektor menjadi DWG atau DXF, dengan pilihan menghapus frame dan kop.

## Kebutuhan

- Windows 10/11 64-bit
- AutoCAD 2017 atau lebih baru (diuji dengan 2018)

## Memakai

Unduh `PdfCAD-Setup.exe` dari halaman Releases untuk memasang, atau `PdfCAD.exe` untuk langsung dijalankan tanpa instalasi.

1. Klik **Buka**, pilih PDF atau arsip ZIP, RAR, atau 7z. Jika arsip berisi beberapa PDF, pilih salah satunya. Lalu pilih halaman dan klik **Tampilkan**.
2. Frame + kop: pilih **Hapus** atau **Pertahankan**. Kotak merah menunjukkan area yang disimpan; seret di pratinjau untuk menggantinya.
3. Pilih DWG atau DXF, lalu klik **Ekspor halaman ini**, atau **Ekspor pilihan ke 1 file** untuk menaruh halaman terpilih (awalnya semua) berjajar dalam satu DWG/DXF.

Untuk mengekspor sebagian halaman ke satu file, isi kolom **Halaman diekspor** (misalnya `1,3,5-8`) atau centang halaman yang sedang tampil, lalu klik **Ekspor pilihan ke 1 file**.

Panel kiri bisa disembunyikan atau ditampilkan lewat tombol ☰ di pojok kiri atas, atau **Ctrl+B**.

## Catatan

- Ekspor pilihan ke 1 file memakai area deteksi otomatis per halaman.
- Gambar raster disimpan di folder `<nama file>_images`; pindahkan bersama file CAD-nya.
- Faktor skala 1 berarti milimeter (ukuran kertas, atau skala ukur yang dibawa PDF).
- PDF hasil scan tidak didukung.
- Arsip berkata sandi tidak didukung. RAR dan 7z dibaca dengan `tar.exe` bawaan Windows, atau 7-Zip / WinRAR bila terpasang.

## Pembaruan otomatis

Saat dibuka, atau saat tombol **Periksa pembaruan** diklik, aplikasi memeriksa rilis terbaru di GitHub. Jika ada versi baru, ia menawarkan untuk memasangnya, memeriksa hash SHA-256 unduhan, lalu membuka ulang.

## Merilis versi baru

Buat tag `vX.Y.Z` lalu push. GitHub Actions membuat `.exe` dan menempelkannya ke rilis.

Build lokal (opsional): `pip install -r requirements.txt`, lalu `./build.ps1 -Version 1.0.0`. Menjalankan dari sumber: `python src/main.py`.

## Komponen pihak ketiga

Lihat [THIRD_PARTY.md](THIRD_PARTY.md).

## Lisensi

[MIT](LICENSE).

## Merek dagang

Autodesk, AutoCAD, dan DWG adalah merek dagang milik Autodesk, Inc. DWG adalah format file asli AutoCAD. Proyek ini tidak berafiliasi dengan, dan tidak didukung atau disahkan oleh, Autodesk. Aplikasi ini memerlukan AutoCAD berlisensi yang dipasang sendiri oleh pengguna.
