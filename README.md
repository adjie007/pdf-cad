<img src="assets/logo.png" alt="Logo Pdf CAD" width="96">

# Pdf CAD

Aplikasi Windows untuk mengubah halaman PDF vektor menjadi DWG atau DXF, dengan pilihan menghapus frame dan kop.

## Kebutuhan

- Windows 10/11 64-bit
- AutoCAD 2017 atau lebih baru (diuji dengan 2018)

## Memakai

Unduh `PdfCAD-Setup.exe` dari halaman Releases untuk memasang, atau `PdfCAD.exe` untuk langsung dijalankan tanpa instalasi.

1. Buka PDF, pilih halaman, klik **Tampilkan**.
2. Frame + kop: pilih **Hapus** atau **Pertahankan**. Kotak merah menunjukkan area yang disimpan; seret di pratinjau untuk menggantinya.
3. Pilih DWG atau DXF, lalu ekspor satu halaman atau semua halaman.

## Catatan

- Ekspor semua halaman memakai area deteksi otomatis per halaman.
- Gambar raster disimpan di folder `<nama file>_images`; pindahkan bersama file CAD-nya.
- Faktor skala 1 berarti milimeter (ukuran kertas, atau skala ukur yang dibawa PDF).
- PDF hasil scan tidak didukung.

## Pembaruan otomatis

Saat dibuka, aplikasi memeriksa rilis terbaru di GitHub. Jika ada versi baru, ia menawarkan untuk memasangnya, memeriksa hash SHA-256 unduhan, lalu membuka ulang.

## Merilis versi baru

Buat tag `vX.Y.Z` lalu push. GitHub Actions membuat `.exe` dan menempelkannya ke rilis.

Build lokal (opsional): `./build.ps1 -Version 1.0.0`
