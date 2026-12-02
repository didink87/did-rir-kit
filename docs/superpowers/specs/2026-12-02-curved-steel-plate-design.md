# DID Curved Steel Plate RIR — Design

Tanggal: 2026-12-02. Lanjutan `2026-11-21-steel-directshape-design.md` (RirKit, tab `DID`, panel `Struktur`).

## Maksud

User membuat pelat baja melengkung (termasuk permukaan tak rata) dari surface di Grasshopper. Lubang dan baut harus mengikuti bidang lengkung itu, diarahkan oleh plane yang user ambil dari face surface (mis. komponen Plane Surface / surface frame), sehingga arahnya sesuai face.

## Tujuan

- Komponen baru `DID Curved Steel Plate RIR`: surface → pelat solid bertebal, dengan lubang bulat berdiameter yang bisa diatur.
- Solid dibangun di Grasshopper/Rhino, lalu dikirim ke Revit sebagai DirectShape. Solidnya juga keluar sebagai output geometri Grasshopper.
- Komponen `DID Steel Bolts RIR` yang **lama** menerima pelat lengkung sebagai host. User menyambung `Deconstruct Plane` → Origin ke `Point`, Z-Axis ke `Direction`.
- Recompute tanpa perubahan input tidak mengubah ElementId; perubahan memperbarui elemen di tempat.

## Bukan tujuan

- Angkur pada pelat lengkung (komponen angkur menolak pelat lengkung dengan pesan jelas).
- Mengubah input, GUID, atau perilaku komponen lama untuk pelat datar.
- Data fabrikasi, bentangan (unroll) pelat, lubang slot/bentuk bebas, kepala baut yang mengikuti kelengkungan.

## Anti-tujuan

- Revit hang/crash. API Advance Steel / Steel Connections dilarang.
- Duplikat atau elemen yatim saat recompute. Jumlah item ke komponen yang sudah hidup tidak boleh diam-diam menggeser elemen.
- File `.gh` dan pelat lama berhenti bekerja.

## Constraint

- Revit 2026, Rhino 8 di dalam Revit, net8.0-windows. `DID.RirKit.Core` tidak mereferensi RhinoCommon.
- Skema Extensible Storage yang sudah ada (GUID 713B34A6-…) tidak bisa diberi field baru, dan `PlateRecord.Parse` hanya menerima 4 bagian. Pelat lengkung butuh penyimpanan sendiri (skema baru).
- Deploy butuh restart Revit. Hanya dengan izin user; user punya pekerjaan terbuka. Jangan menutup/membunuh instance Revit milik user.
- Pelajaran RIR ada di `PRINSIP-RIR` (tracking elemen DirectShape, pinned, dsb.).

## Pendekatan

| | Cara | Plus | Minus |
|---|---|---|---|
| A (dipilih) | Solid ditebalkan dan dilubangi di Rhino, dikonversi RIR ke solid Revit; mesh sebagai cadangan bila konversi gagal | halus, volume benar, surface sulit tetap ada hasil | dua jalur uji |
| B | selalu mesh | paling tahan | bersegi, bukan solid |
| C | solid saja | paling sederhana | surface rumit bisa gagal total |

Dipilih A: user memilih solid yang dibangun di Grasshopper dari surface. Cadangan mesh adalah keputusan Claude (bisa dibuang). Membangun penebalan freeform langsung di API Revit ditolak karena tidak praktis.

## Komponen pelat

Input: `Document` (opsional); `Surface` (item: satu surface/face, datar atau lengkung, boleh trimmed — lubang trim bawaan tetap jadi bukaan; polysurface yang tersambung boleh bila bisa ditebalkan menjadi satu solid); `Thickness` (default 10 mm); `Justification` (0 Bottom, 1 Center, 2 Top; default 0, relatif terhadap normal surface); `Flip` (membalik normal); `Holes` (Plane, list, opsional); `Hole Diameter` (list, opsional, default 18 mm; satu nilai untuk semua atau satu per lubang); `Material` (opsional).

Output: `Plate` (elemen); `Geometry` (Brep pelat jadi, satuan model).

Aturan:
- Normal = normal surface; bila rata-rata Z-nya negatif dibalik (selaras pelat datar), lalu `Flip`. Kasus tegak: ikut surface.
- Lubang: silinder bersumbu Z plane, berpusat di titik tembus sumbu pada surface (titik tembus terdekat dari origin plane). Silinder hanya cukup panjang untuk menembus tebal di tempat itu, tidak memotong bagian lain pelat yang terlipat. Sumbu tak menembus surface, terlalu miring (>75° dari normal), atau lubang memotong tepi pelat → error yang menyebut indeks lubang.
- Tebal terlalu besar untuk kelengkungan (offset memotong diri / bukan solid valid) → error, tidak membuat elemen rusak.
- Konversi solid Revit gagal → mesh DirectShape + warning. Konverter RIR bisa diam-diam menghasilkan mesh tanpa exception, jadi deteksi dengan memeriksa apakah hasilnya `Solid`.
- Input ada tetapi geometri gagal (offset, boolean, lubang kena tepi) → elemen lama **dipertahankan** + warning (pola Stairs, PRINSIP-RIR). Elemen dihapus hanya bila input dikosongkan. (Keputusan Claude.)
- Kategori, nama tipe `DID PL t`, Comments, material: sama dengan pelat datar.

## Penyimpanan

Skema ES baru pada pelat lengkung: solid pelat **tanpa lubang** (cukup untuk menghitung titik masuk/keluar sepanjang sumbu, termasuk bila sumbu lewat lubang) beserta tebal dan normal acuan, plus signature. Bentuk serialisasi diserahkan ke builder, dengan syarat: disimpan dalam **feet** (bukan satuan model Rhino), bertahan setelah simpan/buka ulang dokumen Revit, dan batas ukuran field ES diverifikasi (bukan diasumsikan) untuk surface rumit. Field signature tetap ditulis di skema lama dengan field `Plate` kosong.

## Baut pada pelat lengkung

- Input lama tidak berubah. `Connect` boleh berisi pelat datar, lengkung, atau campuran.
- Tiap pelat memberi rentang [masuk, keluar] sepanjang garis (Point, Direction); grip = rentang gabungan; kepala di sisi +Direction, seperti sekarang.
- Pada permukaan terlipat, dipakai tembusan yang terdekat dengan Point.
- `Direction` kosong dan pelat pertama lengkung → normal pelat di titik permukaan terdekat dari `Point`.
- Perpotongan garis dengan solid dan serialisasi Brep berada di proyek GH; Core hanya gabungan interval dan validasi angka.
- Komponen angkur memeriksa skema pelat lengkung secara eksplisit supaya pesannya jelas.
- Sumbu meleset dari pelat → error seperti pelat datar.
- Kepala dan mur tetap datar; sedikit celah/tembus pada kelengkungan tajam diterima.

## Recompute

Signature pelat berasal dari data geometri input yang dikuantisasi (bentuk surface, trim, plane, diameter, tebal, justifikasi, flip, material). Syarat: stabil untuk input sama antar solve dan antar sesi; berubah bila geometri berubah lebih dari toleransi. Signature baut tidak diubah formatnya: ia mengikuti frame dan grip hasil hitungan.

## Task 1: gerbang uji hidup (dokumen uji, bukan file kerja user)

Sebelum komponen GH apa pun: tebalkan + lubangi surface lengkung ganda di Rhino; konversi lewat RIR (pakai fallback bawaan `GeometryEncoder` bila ada); pastikan material bisa dibawa; masukkan ke DirectShape `OST_StructConnectionPlates` sebagai solid; `SetShape` mempertahankan ID; tulis ES, simpan, buka ulang, baca. Bila ada yang gagal, berhenti dan kembali ke user (khususnya bila material tidak bisa dipasang di jalur solid).

## Kriteria selesai

- Uji Core untuk logika yang bebas Rhino (gabungan rentang grip, validasi angka); 130+ uji lama tetap lolos.
- Uji hidup di Revit pada dokumen uji, surface: datar, silinder, pelana (lengkung ganda), bergelombang tak beraturan, trimmed dengan bukaan. Untuk tiap: solid valid, lubang di posisi dan arah benar, baut grip ≈ tebal/cos(sudut), recompute ID sama, ubah tebal ID sama.
- Pelat datar + baut + angkur lama tetap lolos regresi.
- Signature baut/angkur pada pelat datar identik byte demi byte dengan versi sekarang (uji Core).

## Proses

Plan → implementasi subagent Sonnet → review spec & kode oleh agent Opus per task dan review akhir Opus (permintaan user). Branch `feat/curved-plate`, worktree `RirKit-curved`. Merge, deploy, dan push menunggu izin user.

## Sisa untuk builder

Penamaan internal, GUID komponen baru, ikon, teks error, cara sampling signature, format serialisasi.
