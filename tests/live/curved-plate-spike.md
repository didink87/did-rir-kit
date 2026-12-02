# Curved plate — gerbang uji hidup (2026-12-02)

Revit 2026.3, Rhino 8 di dalam Revit (cm). Dijalankan di dokumen latar belakang baru (`NewProjectDocument`), `Project1` tidak diubah.
**Hasil: LOLOS.**

| Uji | Hasil |
|---|---|
| Offset + 3 lubang + `GeometryEncoder.ToSolid`: datar, silinder, pelana, bergelombang, trimmed | semua `Solid`; selisih volume 0–0,34%, pelana ±2–2,5%; JSON tanpa lubang 19–55 KB |
| Material | 6/6 face memakai material (pelana, bergelombang) |
| DirectShape `OST_StructConnectionPlates` | kategori sah, `IsValidShape` true, geometri `Solid` |
| `SetShape` ulang | ElementId tetap, volume berubah |
| ES string 300 000 dan 2 000 000 | tersimpan dan terbaca; tidak perlu dipecah |
| Commit → SaveAs → Close → Open | DirectShape, ES (300 000) dan solid terbaca |

## Catatan untuk Task 5
- Material: `GeometryEncoder+Context` (tipe non-publik RIR) → `Push(Document)` statis, set field `MaterialId`, `Dispose` lewat cast `IDisposable`, lalu `ToSolid(Brep)`. Hanya lewat refleksi; rapuh terhadap versi RIR. Bila refleksi gagal: warning, jangan crash.
- Volume pelana di Revit lebih kecil ±2,5% dari Rhino (hanya memengaruhi schedule; grip baut dihitung dari Brep Rhino). Tidak diselidiki lebih lanjut.

## Menjalankan uji hidup selama Revit MCP `send_code` timeout
Muat DLL uji dari `run_csharp` dengan `AssemblyLoadContext` milik RhinoInside.Revit, nama assembly unik, jalankan lewat `RhinoInside.Revit.Revit.EnqueueIdlingAction` (non-publik), tulis hasil ke file.
