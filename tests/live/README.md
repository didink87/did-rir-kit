# Uji langsung di Revit (live tests)

Uji lapis `Revit` dijalankan di Revit 2026 yang **sedang hidup**, lewat Revit MCP, tanpa restart.
Proyek `tests/DID.RirKit.LiveTests` menyertakan source `DID.RirKit.Core` dan `DID.RirKit.Revit`
langsung (tanpa ProjectReference), jadi hasil build adalah **satu DLL**.

## Cara menjalankan

1. Di folder repo:

   ```powershell
   powershell -ExecutionPolicy Bypass -File tools\live-test.ps1 -Filter Smoke
   ```

   Skrip mem-build ke `tests/DID.RirKit.LiveTests/bin/live/` dengan nama assembly unik
   `DIDLive_<yyyyMMddHHmmss>`, lalu mencetak potongan C#.
2. Tempel potongan itu apa adanya ke `mcp__revit__send_code_to_revit`.
3. Hasilnya berupa baris `PASS nama` / `FAIL nama: pesan`, diakhiri `TOTAL n PASS m FAIL k`.

Setelah mengubah kode, ulangi langkah 1 dan 2. DLL dimuat dengan `Assembly.Load(byte[])`, sehingga
file tidak terkunci dan nama assembly yang baru membuat Revit memuat versi baru tanpa restart.
Jangan menyalin DLL ke folder instalasi atau add-in Revit/Rhino.

## Menulis uji

```csharp
[LiveTest]
public static void Nama_Uji(Document doc) { ... }   // pakai Fixtures.AssertTrue / AssertNear
```

`-Filter` mencocokkan bagian nama metode (peka huruf besar-kecil); filter kosong menjalankan semua.

## Aturan rollback

- Template `send_code_to_revit` sudah berada di dalam transaksi (`document.IsModifiable == true`).
  `LiveRunner` membungkus **setiap** uji dalam `SubTransaction` yang **selalu di-RollBack**, juga bila
  uji gagal atau melempar exception; uji lain tetap berjalan.
- Bila `IsModifiable` ternyata `false`, runner membuka `Transaction` sendiri dan me-RollBack-nya di akhir.
- Uji tidak boleh membuat `Transaction` sendiri, menyimpan, menutup, atau membuka dokumen.
- Setelah menambah uji yang membuat elemen, cek tidak ada jejak: hitung elemen
  (`FilteredElementCollector`) sebelum dan sesudah lewat `send_code_to_revit`; jumlahnya harus sama.

## Larangan dan batas waktu

- **Jangan memanggil Revit MCP dan Rhino MCP bersamaan.** Rhino berjalan di proses Revit yang sama;
  panggilan serentak membuat salah satunya timeout. Panggil bergantian.
- Jangan memanggil `mcp__revit__say_hello` (membuka dialog modal yang menahan Revit).
- Satu panggilan MCP punya batas waktu. Bila satu run mendekati timeout, pecah dengan `-Filter`
  (misalnya per kelas atau per awalan nama uji). Bila timeout terjadi, tunggu lalu coba sekali lagi
  dengan filter yang lebih sempit; jangan mengulang terus-menerus.
- Setiap build menambah satu assembly ke proses Revit (tidak bisa dibongkar). Ini wajar untuk sesi
  uji; restart Revit sesekali bila sesi sangat panjang.
