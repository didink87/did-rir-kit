# DID Curved Steel Plate RIR Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:subagent-driven-development. Implementers: Sonnet. Reviewers (per task and final): **Opus** (user request). Steps use checkbox (`- [ ]`) syntax.

**Goal:** Pelat baja lengkung dari surface, berlubang menurut plane, dan baut lama yang bisa menembusnya.

**Architecture:** Geometri dibangun dengan RhinoCommon di proyek GH, dikonversi RIR (`GeometryEncoder.ToSolid`) lalu ditaruh di DirectShape lewat `SteelDirectShape` yang sudah ada. Solid tanpa lubang disimpan (feet, JSON RhinoCommon) di skema ES baru; baut menghitung rentang [masuk, keluar] dari situ dan Core menggabungkannya dengan rentang pelat datar.

**Tech Stack:** C# 12, net8.0-windows, Revit 2026, Rhino 8, Rhino.Inside.Revit.

**Spec:** `docs/superpowers/specs/2026-12-02-curved-steel-plate-design.md`

## Global Constraints

- `DID.RirKit.Core` tanpa RhinoCommon/RevitAPI; `DID.RirKit.Revit` tanpa RhinoCommon.
- Input, GUID, perilaku komponen lama untuk pelat datar tidak berubah; signature baut/angkur pelat datar identik byte demi byte.
- Dilarang: API Advance Steel / Steel Connections.
- Default: tebal 10 mm, lubang Ø18 mm, justifikasi 0.
- Tab `DID`, panel `Struktur`. Nama komponen `DID Curved Steel Plate RIR`, nickname `S-CPlate`.
- Kategori, nama tipe `DID PL t`, Comments: lewat `SteelDirectShape.CreateOrUpdate(..., SteelKind.Plate, ..., plateRecord: string.Empty)`.
- Uji hidup hanya di dokumen uji (`Project1`). Jangan menutup/membunuh Revit. Merge, deploy, push menunggu izin user.

## Review Focus

- Nilai slider antara yang tak sah (tebal > radius lengkung, lubang kena tepi): pelat lama tetap ada + warning (Task 5, e2e g1).
- Plane lubang jauh dari surface atau sejajar permukaan: error menyebut indeks lubang (Task 4 uji H2/H3).
- Dokumen Rhino cm vs feet Revit: grip baut benar setelah serialisasi (Task 6 uji grip).
- Pelat terlipat (silinder > 180°): lubang dan baut hanya mengenai tembusan terdekat (Task 4 uji H4).
- Surface dengan normal terbalik (face reversed): sisi tebal konsisten dengan aturan normal (Task 4 uji N1).

---

### Task 1: Gerbang hidup (dikerjakan controller, bukan subagent)

**Files:** Create `tests/live/curved-plate-spike.md`.

- [x] Offset + lubang + `ToSolid` pada 5 surface (selesai 2026-12-02: semua solid, selisih volume 0–0,34%, pelana 2,08%; JSON 19–55 KB).
- [ ] Jalankan di konteks API Revit (Revit MCP atau `RhinoInside.Revit.Revit.EnqueueIdlingAction`) pada `Project1`, dalam transaksi yang di-rollback: material per face lewat `GeometryEncoder.Context.MaterialId`; DirectShape `OST_StructConnectionPlates` berisi solid; `SetShape` mempertahankan ID; field ES string 300 KB tersimpan dan terbaca; selidiki selisih volume pelana.
- [ ] Tulis hasil; bila material atau DirectShape gagal, STOP dan tanya user.

### Task 2: Core — gabungan rentang

**Files:** Create `src/DID.RirKit.Core/FastenerSpans.cs`; Modify `FastenerPlacement.cs`; Test `tests/DID.RirKit.Core.Tests/FastenerSpansTests.cs`.

**Produces:**
- `public readonly record struct AxisSpan(double From, double To)` — parameter sepanjang sumbu satuan dari titik input.
- `FastenerSpans.Frame(Vec3 point, Vec3 axis, IReadOnlyList<AxisSpan> spans) : (FastenerFrame Frame, double Grip)` — origin = point + axis·max(To), grip = max(To) − min(From). `ArgumentException` bila kosong, sumbu nol, atau `To <= From`.
- `FastenerPlacement.SpanThroughPlate(Vec3 point, Vec3 unitAxis, PlateRecord plate, int index, double tol) : AxisSpan` — pesan error lama dipertahankan.
- `FastenerPlacement.ThroughPlates` tetap bertanda tangan sama, memakai dua fungsi di atas.

- [ ] Sebelum mengubah apa pun, tambah uji `Flat_signature_unchanged`: untuk (a) dua pelat bertumpuk dengan celah 5 mm dan (b) pelat miring 30° dengan sumbu Z, `SteelSignature.Fastener("bolt", frame, d, grip, 0, 1e-3)` sama dengan string literal yang direkam dari kode sekarang.
- [ ] Uji `Frame_merges_gap`: spans (0,1),(3,4), axis Z → origin z=4, grip 4. `Frame_rejects_empty_and_inverted`.
- [ ] Gagal → implement → `dotnet test tests/DID.RirKit.Core.Tests` semua lolos (≥ 130) → commit.

### Task 3: Revit — penyimpanan pelat lengkung

**Files:** Create `src/DID.RirKit.Revit/CurvedPlateSource.cs`; Test `tests/DID.RirKit.LiveTests/CurvedPlateSourceTests.cs`.

**Produces:** `CurvedPlateSource.Write(Element e, string payload)`, `bool TryRead(Element e, out string payload)`, `void Clear(Element e)`; skema `DID_RirKit_CurvedPlate`, GUID `6F0B2C41-9D57-4E0B-9C3A-2B7E5D1A8F64`, field `Payload`, `Version` (int = 1). Pola sama dengan `SteelSource.cs`.

- [ ] Uji hidup `CurvedSource_RoundTrip_300KB` (string 300 000 karakter) dan `CurvedSource_Absent_False`. Bila Task 1 menemukan batas lebih kecil: `Write` memecah ke field array; catat. Commit.

### Task 4: GH — geometri pelat lengkung (RhinoCommon saja)

**Files:** Create `src/DID.RirKit.GH/Support/CurvedPlateGeometry.cs`, `CurvedPlatePayload.cs`; Test `tests/live/curved-geometry.csx` (dijalankan lewat Rhino MCP dengan assembly hasil build dimuat).

**Produces** (satuan model, `tol` = toleransi dokumen):
- `static CurvedPlate Build(Brep surface, double thickness, int justification, bool flip, IReadOnlyList<Plane> holePlanes, IReadOnlyList<double> diameters, double tol)`; `sealed record CurvedPlate(Brep Solid, Brep Unholed, Brep Base)`. Gagal = `ArgumentException` (pesan menyebut `Hole {i}` untuk lubang).
- `static string CurvedPlatePayload.Serialize(Brep unholed, Brep orientedBase, double modelToFeet)`; `static (Brep Unholed, Brep Base) Parse(string)` — hasil dalam **feet**.
- `static string Signature(Brep surface, double thickness, int justification, bool flip, IReadOnlyList<Plane>, IReadOnlyList<double>, long materialId, double tol)` — `"cplate|"` + SHA-256 dari data terkuantisasi (titik kontrol + bobot + knot NURBS tiap face, titik sampel tepi trim, plane, angka). Tidak memakai serialisasi biner Rhino.
- `static AxisSpan Span(Brep unholedFeet, Point3d point, Vector3d unitAxis, double tol)` — pasangan masuk/keluar `Intersection.CurveBrep`/`RayShoot` yang terdekat dengan `point`; tak ada → `ArgumentException("The fastener axis misses the curved plate.")`.
- `static Vector3d NormalNear(Brep orientedBase, Point3d point)`.

Aturan: normal = normal face (hormati `OrientationIsReversed`); bila rata-rata Z sampel < −1e-9 dibalik; lalu `flip`. Justifikasi 0/1/2 relatif normal itu; 1/2 dicapai dengan offset surface dahulu. Satu atau `holes.Count` diameter, selain itu error. Lubang: tembusan sumbu plane pada base terdekat dari origin; sudut sumbu–normal > 75° error; jarak ke tepi naked < radius error; silinder dari −(t_lokal/cos + r) sampai sama di sisi lain, boolean difference harus menghasilkan tepat satu solid. Offset harus satu Brep `IsSolid && IsValid`, orientasi keluar, dan tebal ≥ radius lengkung minimum sisi cekung → error.

- [ ] Uji (tulis dulu): `G1` datar 100×60, t=1 → volume 6000 ±0,1%; `G2` silinder/pelana/bergelombang/trimmed → solid; `N1` face dibalik memberi bbox sama; `H1` 3 lubang Ø1,8 mengurangi volume; `H2` plane sejajar permukaan → "Hole 0"; `H3` plane di luar surface → "Hole 0"; `H4` silinder 270°: satu lubang hanya menembus satu dinding (face bertambah sekali); `T1` t=60 pada radius 40 → error; `P1` payload cm→feet: `Span` pada datar t=1 cm = 1/30.48 ft ±1e-6; `S1` signature sama untuk duplikat, beda bila titik kontrol digeser 1 cm.
- [ ] Implement → uji lolos → build Release → commit.

### Task 5: GH — komponen `DID Curved Steel Plate RIR`

**Files:** Create `src/DID.RirKit.GH/Components/AddCurvedSteelPlate.cs`, `Resources/CurvedSteelPlate.png` (via `tools/make-icons.ps1`).

**Consumes:** Task 3, 4. GUID `7C1E4B9A-52D3-4F18-A6B0-93D2C8E7F145`.
Input: Document, Surface (`Param_Brep` item), Thickness T, Justification J, Flip F, Holes H (`Param_Plane` list), Hole Diameter HD (`Param_Number` list), Material M. Output: Plate P (`RirParams.GraphicalElement`), Geometry G (`Param_Brep`).

Aturan: pola `AddSteelPlate.cs`. Input `Surface` kosong → hapus (return null). Input ada tetapi gagal → tulis ulang `old` + warning berakhiran `The existing plate was kept.` (tanpa `old`: error). Solid: `GeometryEncoder.ToSolid` dengan material sesuai temuan Task 1; hasil null → mesh (`TessellatedShapeBuilder`) + warning `Sent as mesh.`. Setelah `CreateOrUpdate`, `CurvedPlateSource.Write`. `IsUnchanged` → `old` tanpa tulis; Geometry tetap keluar.

- [ ] Build Release, 0 error → commit.

### Task 6: Baut menerima pelat lengkung

**Files:** Modify `src/DID.RirKit.GH/Components/AddSteelFastenerBase.cs`.

**Consumes:** Task 2, 3, 4.

Aturan: host dibaca sebagai datar (`SteelSource.TryReadPlate`) atau lengkung (`CurvedPlateSource.TryRead`); selain itu pesan lama. Semua datar → jalur lama `ThroughPlates` tanpa perubahan. Ada lengkung → span per host + `FastenerSpans.Frame`. `Direction` kosong dan host pertama lengkung → `NormalNear`. Angkur + host lengkung → `RuntimeException("Anchors do not support curved plates yet.")`.

- [ ] Build, uji Core lolos → commit.

### Task 7: Deploy gerbang, e2e GH, dokumen

**Files:** Create `tests/live/gh-e2e-curved-plate.md`; Modify `README.md`, `docs/PRINSIP-RIR.md`.

- [ ] Minta izin user: deploy + restart Revit (catatan: `main` memuat stairs yang belum di-deploy).
- [ ] e2e: (a) 5 surface; (b) lubang sesuai plane; (c) baut grip = t/cos ±0,1 mm; (d) recompute ID sama; (e) ubah tebal ID sama; (f) pelat datar+baut+angkur lama; (g1) tebal tak sah → pelat tetap + warning; (h) cabut Surface → terhapus.
- [ ] Review akhir Opus → commit → lapor; merge/push menunggu izin.
