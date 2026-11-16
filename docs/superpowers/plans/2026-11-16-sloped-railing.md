# DID Sloped Railing RIR Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Komponen Grasshopper `DID Sloped Railing RIR` (tab `DID`) yang membuat railing Revit dari kurva Rhino **dengan mempertahankan ketinggian Z kurva**, sehingga railing bisa miring, naik-turun, dan melengkung — termasuk kurva non-planar (3D).

**Architecture:** Mengikuti tiga lapis RIR Kit. `Core` menambah `RailPath` (logika jalur murni, diuji xUnit). `Revit` menambah `RailingFactory` (Revit API, feet, diuji langsung lewat Revit MCP tanpa restart). `GH` menambah `AddSlopedRailing : ElementTrackerComponent` plus `RailPathBuilder` yang memecah kurva apa pun menjadi garis dan busur yang diterima Revit.

**Tech Stack:** C# 12, .NET 8 (`net8.0-windows`), Revit 2026 API, RhinoCommon + Grasshopper (Rhino 8.24), RhinoInside.Revit 1.35.9540 (commit `8d2191f5`), xUnit, Revit MCP.

**Spec:** bagian *Spesifikasi* di bawah (permintaan user 2026-11-16). Baca juga `docs/PRINSIP-RIR.md` sebelum mengerjakan lapis Revit atau GH.

## Spesifikasi

Permintaan user: "plugin sederhana untuk menambahkan sloped railing berdasarkan curve, baik curve biasa maupun non planar (miring), sehingga railing bisa tercipta pada bidang miring. Input curve, input type yang memilih family railing yang di-load di Revit, output railing yang bisa sloped. Jika memungkinkan support curve lengkung. Posisi di tab DID, nama DID Sloped Railing RIR."

Latar belakang yang sudah diperiksa (2026-11-16):

- RIR 1.35 terpasang sudah punya `Add Railing` (`RailingByCurve`, kategori `Revit › Architecture`). Komponen itu memanggil `curve.ProjectToPlane(levelPlane)` sehingga **railing selalu datar**. Upstream terbaru (`AddRailing.cs`) masih sama. Komponen ini mengisi celah itu; ia **bukan** port, ditulis sendiri.
- Revit API: `Railing.Create(Document, CurveLoop, ElementId typeId, ElementId levelId)`, `Railing.SetPath(CurveLoop)`, `Railing.GetPath()`, `Railing.Flip()`, `Railing.Flipped`. Kelompok tipe bawaan `ElementTypeGroup.StairsRailingType`. Parameter `STAIRS_RAILING_BASE_LEVEL_PARAM`, `STAIRS_RAILING_HEIGHT_OFFSET`.
- **Belum diketahui** (dijawab Task 1): apakah Revit mempertahankan Z kurva jalur railing, apakah Z `GetPath()` absolut atau relatif terhadap level + offset, apakah busur miring dan jalur tertutup diterima.

Perilaku yang diminta:

1. Input `Curve` (satu kurva → satu railing): garis, polyline, polycurve, busur, lingkaran/kurva tertutup, NURBS, kurva datar maupun miring maupun non-planar.
2. Input `Type`: tipe railing yang ada di dokumen Revit; kosong → tipe railing bawaan dokumen.
3. Output `Railing`: elemen railing yang mengikuti Z kurva.
4. Kurva yang bukan garis/busur diubah menjadi rangkaian garis dan busur dalam toleransi.

## Global Constraints

- Kerja di worktree `C:\Users\LEGION\Documents\Grasshopper Plugins\RirKit-railing`, branch `feat/sloped-railing` (bercabang dari `feat/rir-kit-v1` @ `611350b`). **Jangan** menyentuh checkout `RirKit` (ada draf `AddPipeConnection.cs` milik pekerjaan lain). Jangan push ke GitHub.
- Referensi DLL dan aturan lapis sama dengan rencana `docs/superpowers/plans/2026-11-15-rir-kit.md` bagian Global Constraints: `Core` tanpa Rhino/GH/Revit; `Revit` tanpa GH/RhinoInside, semua panjang feet, tidak membuat `Transaction`; `GH` semua panjang satuan model Rhino, konversi hanya lewat `GeometryEncoder`/`GeometryDecoder`.
- Komponen: kelas `AddSlopedRailing`, nama `"DID Sloped Railing RIR"`, nickname `"S-Rail"`, kategori `"DID"`, sub-kategori `"Arsitektur"`, GUID `B7D4F394-7B8A-46CC-A877-C92FD4EFA360` (jangan diganti). Kategori `"DID"` adalah keputusan user 2026-11-16 (komponen lama tetap di `"RI Tools"`).
- Deskripsi input, pesan, dan komentar kode dalam bahasa Inggris; dokumen (`PRINSIP-RIR.md`, README) dalam bahasa Indonesia.
- Validasi input melempar `RhinoInside.Revit.GH.Exceptions.RuntimeException` (public di 1.35; item lain tetap jalan), seperti `AddSlopedFloor`.
- Uji langsung tidak boleh meninggalkan elemen di dokumen Revit: semuanya lewat `LiveRunner` (SubTransaction + RollBack). Panggil Revit MCP dan Rhino MCP **bergantian**, jangan paralel.
- Uji langsung dijalankan dengan `tools/live-test.ps1 -Filter <teks>` lalu menempel potongan C# yang dicetaknya ke `mcp__revit__send_code_to_revit`.
- Commit setelah tiap task, pesan berakhiran baris `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

1. **Solve ulang tanpa perubahan mengganti railing** (ElementId berubah atau `SetPath` dipanggil terus sehingga Revit menandai dokumen berubah) → harus `Unchanged`. Dipatok `Railing_Update_SamePath_Unchanged` (Task 3) dan langkah e2e Task 5.
2. **Railing turun/naik dua kali lipat** karena Z jalur dan `STAIRS_RAILING_HEIGHT_OFFSET` dihitung ganda → Z jalur hasil sama dengan Z kurva input. Dipatok `Railing_SlopedLine_KeepsZ` dan `Railing_PathBelowLevel_KeepsZ` (Task 3).
3. **Kurva NURBS/heliks dengan ribuan segmen pendek** (toleransi terlalu kecil) → segmen tidak lebih pendek dari `ShortCurveTolerance` dan jumlah segmen ≤ 500; bila lebih, error yang menyuruh menaikkan `Tolerance`. Dipatok `Validate_*` di `RailPathTests` (Task 2).
4. **Segmen vertikal** (kurva naik tegak lurus) → error yang menyebut nomor segmennya, bukan exception Revit. Dipatok `FirstVertical_*` (Task 2).
5. **Kurva dengan celah/self-loop pada polycurve** → error "not continuous" alih-alih railing terpotong diam-diam. Dipatok `IsContinuous_Gap_False` (Task 2) dan `Create_Discontinuous_Throws` (Task 3).

---

### Task 1: Spike — perilaku Z railing di Revit hidup

**Model:** Sonnet 5.5

**Files:**
- Modify: `docs/PRINSIP-RIR.md` (bagian 6, sub-bagian baru `### Railing`)
- Create: `tests/live/railing-spike.md` (kode yang dijalankan + keluaran mentah)

Prasyarat: Revit 2026 terbuka dengan proyek berisi minimal satu tipe railing (mis. `Project1`). Bila `mcp__revit__send_code_to_revit` gagal tersambung, **berhenti** dan minta user membuka Revit + Revit MCP.

- [ ] **Step 1: Jalankan probe** lewat `mcp__revit__send_code_to_revit`. Variabel template: `document` (sudah di dalam transaksi). Setiap kasus di dalam `SubTransaction` yang selalu `RollBack()`. Level = level terendah, `z0 = level.Elevation`, satuan mm → feet (`/304.8`). Untuk tiap kasus catat: berhasil/exception (tipe + pesan); `rail.get_BoundingBox(null)` Min.Z/Max.Z (mm, relatif `z0`); Z awal/akhir tiap kurva `GetPath()` (mm, relatif `z0`); nilai `STAIRS_RAILING_HEIGHT_OFFSET` dan `STAIRS_RAILING_BASE_LEVEL_PARAM`; `Flipped`. Kasus:
  - A `flat`: garis (0,0,0)→(0,5000,0).
  - B `sloped line`: garis (0,0,0)→(0,5000,1000).
  - C `mixed`: (0,0,0)→(0,3000,600)→(3000,3000,600)→(3000,6000,1500).
  - D `tilted arc`: `Arc.Create((0,0,0),(4000,4000,800),(1172,2828,400))`.
  - E `horizontal arc`: busur yang sama dengan Z semua 0.
  - F `helix polyline`: 72 garis heliks radius 1000, naik 1500 dalam satu putaran.
  - G `closed`: persegi 3000×3000 datar, tertutup.
  - H `below level`: kasus B digeser −500 mm (seluruh jalur di bawah level).
  - I `offset effect`: kasus B, lalu set `STAIRS_RAILING_HEIGHT_OFFSET` = 300 mm, `Regenerate`, catat ulang bbox dan `GetPath()`.
  - J `setpath`: buat kasus A, lalu `SetPath` dengan jalur kasus B, `Regenerate`, catat.
  - K `default type`: `document.GetDefaultElementTypeId(ElementTypeGroup.StairsRailingType)` dan daftar semua `RailingType` (Id, FamilyName, Name).
- [ ] **Step 2: Tentukan hasil** dan tulis satu baris keputusan di `tests/live/railing-spike.md`:
  - **Z-ABSOLUT**: kasus B bbox naik ≥ 900 mm dan Z `GetPath()` = Z input (±1 mm) dengan offset 0.
  - **Z-RELATIF(rumus)**: bbox naik ≥ 900 mm tetapi Z `GetPath()` bergeser; tuliskan rumus persisnya, mis. `Z_path = Z_abs − (elevLevel + offset)`, dibuktikan oleh kasus H dan I.
  - **DATAR**: bbox kasus B naik < 900 mm. → **Berhenti. Laporkan ke controller/user; jangan lanjut ke Task 2.** Rencana ini mengandaikan Revit menerima jalur 3D.
  - Catat juga: busur miring (D) diterima ya/tidak; jalur tertutup (G) diterima ya/tidak; F berhasil ya/tidak dan berapa ms.
- [ ] **Step 3: Tulis `### Railing` di `docs/PRINSIP-RIR.md` §6**, tiap butir bertanda **[U]**: aturan Z yang ditemukan, efek `STAIRS_RAILING_HEIGHT_OFFSET`, busur miring, jalur tertutup, `SetPath` pada jalur 3D, kelompok tipe bawaan, dan bahwa `Add Railing` RIR 1.35 memproyeksikan kurva ke level [S].
- [ ] **Step 4: Commit** `docs: railing spike results` (sertakan rencana ini bila belum ter-commit).

---

### Task 2: Core — `RailPath`

**Model:** Sonnet 5.5

**Files:**
- Create: `src/DID.RirKit.Core/RailPath.cs`
- Test: `tests/DID.RirKit.Core.Tests/RailPathTests.cs`

**Interfaces:**
- Consumes: `Vec3` (sudah ada: `X,Y,Z`, operator `-`, `Length`, `Unit()`, `Cross`, `Dot`, `Vec3.UnitZ`), `SlopeMath.Format(double)`.
- Produces (namespace `DID.RirKit.Core`, satuan bebas — pemanggil konsisten):
  ```csharp
  public enum SegKind { Line, Arc }
  public readonly record struct PathSeg(SegKind Kind, Vec3 Start, Vec3 Mid, Vec3 End); // Mid = titik tengah busur; untuk garis = (Start+End)/2
  public static class RailPath
  {
      public const int MaxSegments = 500;
      public static bool IsContinuous(IReadOnlyList<PathSeg> segs, double tol);              // End[i]≈Start[i+1]
      public static bool IsClosed(IReadOnlyList<PathSeg> segs, double tol);                   // End[last]≈Start[0], ≥2 seg
      public static int FirstVertical(IReadOnlyList<PathSeg> segs, double angleTol);          // indeks segmen yang tali busurnya vertikal, -1 bila tidak ada
      public static int FirstShort(IReadOnlyList<PathSeg> segs, double minLength);            // indeks segmen dengan tali busur < minLength, -1
      public static bool SameAs(IReadOnlyList<PathSeg> a, IReadOnlyList<PathSeg> b, double tol); // jumlah, Kind, Start/Mid/End sama dalam tol
      public static double MaxRiseOverRun(IReadOnlyList<PathSeg> segs);                       // maks |ΔZ|/run tali busur; 0 bila kosong
      public static string Summary(IReadOnlyList<PathSeg> segs);                              // "<n> seg · " + SlopeMath.Format(MaxRiseOverRun)
      public static string? Validate(IReadOnlyList<PathSeg> segs, double tol, double minLength, double angleTol); // null = valid, selain itu pesan error
  }
  ```
- Pesan `Validate` (persis, urutan pemeriksaan ini): kosong → `"Curve produced no railing segments."`; `> MaxSegments` → `"Curve needs <n> segments (max 500). Increase 'Tolerance'."`; tidak kontinu → `"Curve is not continuous. Join it into one curve without gaps."`; `FirstShort ≥ 0` → `"Segment <i> is shorter than Revit's short-curve tolerance."`; `FirstVertical ≥ 0` → `"Segment <i> is vertical. A railing cannot run straight up."`. Indeks `<i>` mulai dari 0.

- [ ] **Step 1: Tulis uji yang gagal** di `RailPathTests.cs` (helper `L(a,b)` membuat `PathSeg` garis):
  - `IsContinuous_Polyline_True`: tiga garis bersambung → `true`.
  - `IsContinuous_Gap_False`: celah 0,01 dengan tol 0,001 → `false`.
  - `IsClosed_Square_True`, `IsClosed_Open_False`.
  - `FirstVertical_UpSegment_ReturnsIndex`: segmen ke-1 (0,0,0)→(0,0,3) → `1`; landai 45° → `-1`.
  - `FirstShort_ReturnsIndex`: segmen panjang 0,0005 dengan minLength 0,001 → indeksnya.
  - `SameAs_WithinTol_True`, `SameAs_DifferentKind_False`, `SameAs_DifferentCount_False`, `SameAs_MovedMid_False` (busur dengan Mid bergeser 0,01, tol 0,001).
  - `MaxRiseOverRun_MixedPath`: datar + (0,0,0)→(0,10,2) → `0.2` (presisi 12).
  - `Summary_TwoSegments`: `"2 seg · 11.31° · 20.0%"`.
  - `Validate_Empty`, `Validate_TooMany` (501 segmen), `Validate_Gap`, `Validate_Short`, `Validate_Vertical`, `Validate_Ok_ReturnsNull` — masing-masing memeriksa pesan persis di atas.
- [ ] **Step 2:** `dotnet test tests/DID.RirKit.Core.Tests` → gagal build (`RailPath` belum ada).
- [ ] **Step 3:** Implementasikan `RailPath.cs`. Vertikal: `Math.Abs(chord.Unit().Dot(Vec3.UnitZ)) > Math.Cos(angleTol)`.
- [ ] **Step 4:** `dotnet test tests/DID.RirKit.Core.Tests` → semua lulus (34 lama + yang baru).
- [ ] **Step 5: Commit** `feat(core): rail path validation and comparison`.


---

## Revisi 2026-11-16 — pendekatan host strip (menggantikan Task 3–5 lama)

**Status:** Task 1 selesai (`b9337ee`), hasil **DATAR**: `Railing.Create`/`SetPath` menolak jalur yang tidak horizontal; Z jalur diabaikan. Task 2 selesai (`1022acf`). User memilih pendekatan **host strip otomatis** (2026-11-16).

**Bukti dari uji controller (Project1, semua SubTransaction di-rollback, jumlah railing 0 sebelum/sesudah):**

- Railing datar + `rail.HostId = floor.Id` pada lantai miring (`Floor.Create` dengan slope arrow, naik 1000 mm) → bbox railing 0..2100 mm (railing tipe "1100mm" ikut miring).
- Strip lantai **poligonal** lebar 200 mm sepanjang seperempat lingkaran r = 3000 mm (8 dan 2 segmen), sudut-sudut batasnya di-`ModifySubElement` ke Z naik linear 0→1200 atau naik-turun → railing poligonal ber-host bbox 0..2300 mm. Stabil di semua percobaan, dengan atau tanpa `AddPoints` di garis tengah.
- Strip berbatas **busur** + railing busur: hasil tidak konsisten (sering tetap datar 0..1100) → **jangan pakai busur**; semua jalur dan batas strip berupa garis.
- `SlabShapeEditor` Revit 2026: `Enable()`, lalu **`Regenerate()` dan ambil ulang `floor.GetSlabShapeEditor()`** sebelum membaca `SlabShapeVertices` (editor lama memberi 0 verteks). `ModifySubElement(vertex, offset)` = offset dari muka atas lantai; `AddPoint(XYZ)`/`AddPoints(IList<XYZ>)` memakai Z **absolut**. `DrawPoint` tidak ada.
- Menghapus host **ikut menghapus railing**-nya. Maka saat host diganti, railing dipindah ke host baru lebih dulu, baru host lama dihapus.

**Architecture (revisi):** Kurva Rhino → polyline 3D dalam toleransi. Revit membuat (1) **lantai strip** tipis di sepanjang proyeksi denah polyline, sudut-sudutnya di-shape-edit ke Z polyline, dan (2) **railing datar** pada level yang di-host ke strip itu sehingga mengikuti Z. Dua output: `Railing` dan `Host`. Idempotensi lewat tanda tangan (hash input) di Extensible Storage railing.

**Global Constraints tambahan:**

- Skema Extensible Storage `DID_RirKit_RailingSource` GUID `295D615A-603F-4782-AC4B-7A610D333B68` (jangan diganti), satu field `string` bernama `Signature`.
- Host: lantai non-struktural, tipe bawaan = `FloorType` non-foundation dengan `GetCompoundStructure()?.GetWidth()` terkecil (seri: `Name` Ordinal), komentar `ALL_MODEL_INSTANCE_COMMENTS` = `"DID Sloped Railing host"`.
- Lebar strip bawaan 100 mm (dalam satuan model Rhino di GH: `GeometryDecoder.ToModelLength(100 / 304.8)`).
- Busur tidak pernah dikirim ke Revit oleh komponen ini.

**Review Focus tambahan:**

1. Host diganti saat input berubah → railing **tidak ikut terhapus** (dipindah ke host baru sebelum host lama dihapus). Dipatok `Rehost_KeepsRailing_WhenOldHostDeleted` (Task 4).
2. Tikungan tajam membuat strip miter memanjang → miter dibatasi 4 × setengah lebar. Dipatok `Edges_SharpTurn_MiterClamped` (Task 3).
3. Kurva yang menumpuk di denah (heliks > 1 putaran) → error jelas. Dipatok di Task 5 (validasi GH) dan langkah e2e.

---

### Task 3: Core — `StripMath` dan `RailSignature`

**Model:** Sonnet 5.5

**Files:**
- Create: `src/DID.RirKit.Core/StripMath.cs`, `src/DID.RirKit.Core/RailSignature.cs`
- Test: `tests/DID.RirKit.Core.Tests/StripMathTests.cs`, `tests/DID.RirKit.Core.Tests/RailSignatureTests.cs`

**Interfaces:**
- Consumes: `Vec3`.
- Produces (namespace `DID.RirKit.Core`):
  ```csharp
  public static class StripMath
  {
      public const double MiterLimit = 4.0; // × halfWidth
      // Left = plan direction rotated +90° (CCW seen from +Z). Edge points keep the Z of their center point.
      // Open: one left/right point per center point, ends perpendicular to the end segment.
      // Closed (center[0] is NOT repeated at the end): every vertex mitered, including vertex 0.
      // Throws ArgumentException("Segment <i> has no length in plan.") when a segment's XY length <= 1e-9;
      // ArgumentException("A strip needs at least 2 points.") when < 2 points (closed: "A closed strip needs at least 3 points." when < 3).
      public static (Vec3[] Left, Vec3[] Right) Edges(IReadOnlyList<Vec3> center, double halfWidth, bool closed);
  }
  public static class RailSignature
  {
      // Each value rounded to (long)Math.Round(v / quantum) (so -0 == 0), joined with ';', SHA-256 of UTF-8, first 16 hex chars, upper case.
      public static string Of(IEnumerable<double> values, double quantum);
  }
  ```
  Miter pada verteks: arah = jumlah normal kiri kedua segmen yang bertemu, dinormalisasi; panjang = `halfWidth / cos(θ/2)` dengan θ sudut belok; bila panjang > `MiterLimit × halfWidth`, pakai `MiterLimit × halfWidth`.

- [ ] **Step 1: Tulis uji yang gagal:**
  - `Edges_Straight_OffsetsBothSides`: center (0,0,0),(10,0,2), hw 1 → Left (0,1,0),(10,1,2); Right (0,-1,0),(10,-1,2).
  - `Edges_LTurn_Miter`: (0,0,0),(10,0,0),(10,10,5), hw 1 → Left[1] = (9,1,0), Right[1] = (11,-1,0); Left[2] = (9,10,5).
  - `Edges_Closed_Square`: (0,0,0),(10,0,0),(10,10,0),(0,10,0) closed, hw 1 → Left[0] = (1,1,0), Right[0] = (-1,-1,0), panjang array 4.
  - `Edges_SharpTurn_MiterClamped`: (0,0,0),(10,0,0),(0,1,0), hw 1 → jarak plan Left[1] dan Right[1] ke (10,0) ≤ 4 + 1e-9.
  - `Edges_ZeroPlanSegment_Throws`: (0,0,0),(0,0,3) → pesan `"Segment 0 has no length in plan."`.
  - `Edges_TooFewPoints_Throws`: satu titik → `"A strip needs at least 2 points."`.
  - `Signature_SameWithinQuantum`: [1.0, 2.0] vs [1.0004, 1.9996], q 0.001 → sama.
  - `Signature_DiffersWhenValueChanges`: [1.0, 2.0] vs [1.0, 2.01] → beda.
  - `Signature_NegativeZero_EqualsZero`; `Signature_Format`: cocok `^[0-9A-F]{16}$`.
- [ ] **Step 2:** `dotnet test tests/DID.RirKit.Core.Tests` → gagal build.
- [ ] **Step 3:** Implementasikan kedua kelas.
- [ ] **Step 4:** `dotnet test tests/DID.RirKit.Core.Tests` → semua lulus (52 lama + baru).
- [ ] **Step 5: Commit** `feat(core): strip edges and rail signature`.

---

### Task 4: Revit — `SlopedRailingFactory` dan `RailingSource`

**Model:** Sonnet 5.5

**Files:**
- Create: `src/DID.RirKit.Revit/SlopedRailingFactory.cs`, `src/DID.RirKit.Revit/RailingSource.cs`
- Modify: `tests/DID.RirKit.LiveTests/Fixtures.cs` (tambah `RailingTypeNamed(Document doc, string name)`)
- Modify: `docs/PRINSIP-RIR.md` §6 `### Railing`: ganti butir 6 (keliru: "hanya lewat tangga/ramp atau family") dengan temuan host di bagian *Bukti* revisi ini, bertanda **[U]**.
- Test: `tests/DID.RirKit.LiveTests/SlopedRailingTests.cs`

**Interfaces:**
- Consumes: `StripMath.Edges`, `RailPath.Validate`, `PathSeg`, `SegKind` (Core).
- Produces (namespace `DID.RirKit.Revit`, feet, Z absolut):
  ```csharp
  public sealed record SlopedRailingSpec(
      IReadOnlyList<XYZ> Center, bool Closed, double HalfWidth,
      ElementId RailingTypeId, ElementId HostTypeId, ElementId LevelId, string Signature);

  public static class SlopedRailingFactory
  {
      public const string HostComment = "DID Sloped Railing host";
      public static ElementId DefaultRailingTypeId(Document doc);  // GetDefaultElementTypeId(StairsRailingType); invalid → RailingType pertama urut Name Ordinal; tidak ada → InvalidElementId
      public static ElementId ThinnestFloorTypeId(Document doc);   // aturan di Global Constraints tambahan; tidak ada → InvalidElementId
      public static string? Validate(Document doc, SlopedRailingSpec spec); // RailPath.Validate atas segmen garis Center (tertutup: + segmen penutup), tol = VertexTolerance, minLength = ShortCurveTolerance, angleTol = AngleTolerance; null = valid
      public static Floor CreateHost(Document doc, SlopedRailingSpec spec);
      public static Railing CreateRailing(Document doc, SlopedRailingSpec spec, Floor host);
      public static void Rehost(Railing railing, SlopedRailingSpec spec, Floor host);
  }
  public static class RailingSource
  {
      public static void Write(Element railing, string signature);
      public static bool TryRead(Element railing, out string signature);
  }
  ```
- `CreateHost`: `Validate` tidak null → `ArgumentException(pesan)`. `StripMath.Edges(Center sebagai Vec3, HalfWidth, Closed)`. Loop batas: terbuka = Left[0..n] lalu Right[n..0]; tertutup = dua loop (Left dan Right). Semua titik loop diproyeksikan ke Z = `minZ` (Z terendah Center). `Floor.Create(doc, loops, HostTypeId, LevelId)` (non-struktural); `FLOOR_HEIGHTABOVELEVEL_PARAM` = `minZ − level.Elevation`; komentar = `HostComment`; `Regenerate`; `GetSlabShapeEditor().Enable()`; `Regenerate`; **ambil ulang editor**; tiap verteks → titik edge (Left/Right) terdekat menurut XY → `ModifySubElement(v, z − minZ)`; `Regenerate`. Verteks tanpa titik edge dalam `VertexTolerance × 10` → `InvalidOperationException("Host vertex has no matching strip point.")`.
- `CreateRailing`: jalur = garis-garis Center dengan Z = `level.Elevation` (tertutup: + segmen penutup) → `Railing.Create(doc, loop, RailingTypeId, LevelId)`; `STAIRS_RAILING_HEIGHT_OFFSET` = 0; `HostId = host.Id`; `RailingSource.Write(railing, Signature)`; `Regenerate`.
- `Rehost`: tipe beda → `ChangeTypeId`; `STAIRS_RAILING_BASE_LEVEL_PARAM` = level; `SetPath` (jalur seperti `CreateRailing`); `HostId = host.Id`; `RailingSource.Write`; `Regenerate`.
- `RailingSource`: pola `src/DID.RirKit.Revit/PipeSource.cs` (`Schema.Lookup` dulu, `SchemaBuilder` bila belum ada), nama/GUID di Global Constraints tambahan, `AccessLevel.Public` baca/tulis.

- [ ] **Step 1: Tulis uji langsung yang gagal** di `SlopedRailingTests.cs` (pola `FloorTests`; level terendah; tipe railing `"1100mm"` lewat `Fixtures.RailingTypeNamed`; host tipe `ThinnestFloorTypeId`; half width 100 mm; `H` = tinggi bbox railing datar tipe yang sama yang dibuat di uji itu; tol 20 mm):
  - `Sloped_Straight_FollowsRise`: (0,0,0)→(0,5000,1000) → bbox railing Max.Z − level ≈ 1000 + H; `railing.HostId == host.Id`.
  - `Sloped_PolylineArc_FollowsRise`: 8 garis seperempat lingkaran r 3000, Z linear 0→1200 → Max ≈ 1200 + H.
  - `Sloped_UpDown_FollowsPeak`: 8 garis seperempat lingkaran, Z = 1200·sin(π·i/8) → Max ≈ 1200 + H.
  - `Sloped_Closed_Square`: persegi 3000 tertutup, Z sudut 0, 0, 600, 600 → railing dan host valid, Max ≈ 600 + H.
  - `Sloped_BelowLevel`: lurus (0,0,−500)→(0,5000,500) → bbox railing Min.Z − level ≈ −500, Max ≈ 500 + H.
  - `Rehost_KeepsRailing_WhenOldHostDeleted`: buat host A + railing; buat host B dari jalur lain; `Rehost(railing, specB, B)`; `doc.Delete(A.Id)`; `Regenerate` → railing masih valid, `HostId == B.Id`.
  - `Source_RoundTrip`: `Write` lalu `TryRead` → sama; railing tanpa data → `false`.
  - `Validate_Vertical_Message`: Center (0,0,0),(0,0,1000 mm) → `"Segment 0 is vertical. A railing cannot run straight up."`.
  - `ThinnestFloorType_IsFloorType`: hasilnya `FloorType` non-foundation.
- [ ] **Step 2:** `tools/live-test.ps1 -Filter "Sloped_|Rehost_|Source_RoundTrip|Validate_Vertical|ThinnestFloorType"` → gagal build.
- [ ] **Step 3:** Implementasikan `RailingSource`, `SlopedRailingFactory`, fixture; perbarui PRINSIP.
- [ ] **Step 4:** Jalankan filter yang sama lewat Revit MCP → `TOTAL 9 PASS 9 FAIL 0`. Bila sebuah bbox gagal, catat angka mentahnya di laporan sebelum mengubah apa pun.
- [ ] **Step 5:** Seluruh uji langsung (`tools/live-test.ps1` tanpa filter) → tidak ada regresi; jumlah `Railing` dan `Floor` di dokumen sebelum = sesudah.
- [ ] **Step 6: Commit** `feat(revit): sloped railing via shaped host strip`.

---

### Task 5: GH — komponen `DID Sloped Railing RIR`

**Model:** Sonnet 5.5

**Files:**
- Create: `src/DID.RirKit.GH/Components/AddSlopedRailing.cs`

**Interfaces:**
- Consumes: `SlopedRailingFactory`, `SlopedRailingSpec`, `RailingSource` (Task 4); `RailSignature`, `RailPath` (Core); `Inputs`, `Tolerances` (`Support`); pola tracking dua posisi dari `AddCapOpenEnds.cs` (`UpdateDocument` + `Params.ReadTrackedElement`/`WriteTrackedElement`).
- `AddSlopedRailing : ElementTrackerComponent` — nama/nickname/kategori/sub-kategori/GUID di Global Constraints; deskripsi `"Adds a Railing that follows the curve in 3D by hosting it on a thin shaped floor strip. Accepts straight, curved and non-planar curves."`.
  - Input:
    | Nama | Nick | Param | Relevansi | Deskripsi |
    | --- | --- | --- | --- | --- |
    | `Document` | `DOC` | `RirParams.Document` | Occasional, Optional | `"Document to add the railing to. Empty uses the active Revit document"` |
    | `Curve` | `C` | `Param_Curve` | Binding | `"Railing path. Its Z is kept, so sloped, curved and non-planar curves give sloped railings"` |
    | `Type` | `T` | `RirParams.ElementType`, `SelectedBuiltInCategory = OST_StairsRailing` | Primary, Optional | `"Railing type loaded in Revit. Empty uses the document's default railing type"` |
    | `Level` | `L` | `RirParams.Level` | Primary, Optional | `"Base level. Empty uses the level nearest to the lowest point of the curve"` |
    | `Host Width` | `W` | `Param_Number` | Occasional, Optional | `"Width of the floor strip the railing is hosted on. Empty means 100 mm"` |
    | `Host Type` | `HT` | `RirParams.ElementType`, `SelectedBuiltInCategory = OST_Floors` | Occasional, Optional | `"Floor type of the host strip. Empty uses the thinnest floor type"` |
    | `Flipped` | `F` | `Param_Boolean` | Occasional, Optional | `"Flips the railing to the other side of its path. Empty means false"` |
    | `Tolerance` | `Tol` | `Param_Number` | Occasional, Optional | `"Maximum deviation when the curve is converted to straight segments. Empty means 10 mm"` |
  - Output: `Railing`/`R` `RirParams.GraphicalElement` `"Sloped railing element"`; `Host`/`H` `RirParams.GraphicalElement` `"Floor strip hosting the railing"`.
  - `TrySolveInstance`: dokumen lewat `TryGetDocumentOrCurrent`; lalu satu `UpdateDocument(doc.Value, () => …)`:
    1. Baca dua posisi tracking: `Params.ReadTrackedElement("Railing", doc, out Railing? oldRail)`, `Params.ReadTrackedElement("Host", doc, out Floor? oldHost)`.
    2. Kurva kosong → tulis `null` ke kedua posisi, return. Kurva tidak valid → `RuntimeException("Curve is not valid.")`.
    3. `tol` = input atau `GeometryDecoder.ToModelLength(10 / 304.8)`, minimal `Tolerances.Vertex(document)`. Polyline: `curve.ToPolyline(0, 0, 0.1, 0, 0, tol, Tolerances.ShortCurve(document), 0, true)` → `TryGetPolyline`; gagal → `RuntimeException("Curve could not be converted to straight segments.")`. Kurva tertutup → buang titik terakhir yang sama dengan titik pertama, `closed = true`.
    4. Denah menumpuk: `Rhino.Geometry.Intersect.Intersection.CurveSelf(Curve.ProjectToPlane(curve, Plane.WorldXY), tol).Count > 0` → `RuntimeException("Curve overlaps itself in plan. Split it into pieces that do not overlap in plan view.")`.
    5. Tipe railing: bukan `RailingType` → `$"Type '{type.Nomen}' is not a railing type."`; kosong → `DefaultRailingTypeId`, invalid → `"The document has no railing type. Load a railing family first."`. Host Type: bukan `FloorType` → `$"Host Type '{t.Nomen}' is not a floor type."`; kosong → `ThinnestFloorTypeId`, invalid → `"The document has no floor type for the host strip."`. Level: `RirParams.Level.GetDataOrDefault(this, DA, "Level", out level, doc, bbox.Min.Z)`.
    6. `Center` = titik polyline → `GeometryEncoder.ToInternalLength` per koordinat (feet). `HalfWidth` = `ToInternalLength(width) / 2`. `Signature = RailSignature.Of([koordinat Center..., HalfWidth, closed ? 1 : 0, railingTypeId, hostTypeId, levelId (sebagai double dari .Value)], doc.Application.VertexTolerance)`.
    7. `SlopedRailingFactory.Validate` tidak null → `RuntimeException(pesan)`.
    8. Bila `oldRail` dan `oldHost` valid, `RailingSource.TryRead(oldRail, out s) && s == Signature`, dan `oldRail.HostId == oldHost.Id` → pakai keduanya tanpa perubahan. Selain itu: `host = CreateHost`; `oldRail` valid → `Rehost(oldRail, spec, host)`, `rail = oldRail`; selain itu `rail = CreateRailing`. `ArgumentException`/`InvalidOperationException` → `RuntimeException(e.Message)`.
    9. `Flipped` (kosong = false) ≠ `rail.Flipped` → `rail.Flip()`.
    10. Tulis **Railing dulu lalu Host**: `Params.WriteTrackedElement("Railing", doc, rail)`, `Params.WriteTrackedElement("Host", doc, host)` (host lama terhapus oleh tracking setelah railing pindah). `DA.SetData` keduanya. `Message = RailPath.Summary(segmen garis Center dalam feet)`.
  - `Exposure` = `GH_Exposure.primary`.

- [ ] **Step 1:** Implementasikan komponen.
- [ ] **Step 2:** `dotnet build DID.RirKit.sln -c Debug` → 0 error, tidak ada warning baru; `dotnet test tests/DID.RirKit.Core.Tests` → lulus.
- [ ] **Step 3:** Periksa lewat reflection/`mcp__rea__inspect_managed_members` bahwa `DID.RirKit.gha` memuat `DID.RirKit.GH.Components.AddSlopedRailing` dengan GUID di atas; catat di pesan commit.
- [ ] **Step 4: Commit** `feat(gh): DID Sloped Railing RIR component`.

---

### Gerbang user (sebelum Task 6)

Sama seperti versi lama: butuh `deploy.ps1` + Loader dari Task 11 RIR Kit; Revit ditutup → deploy → dibuka.

### Task 6: Uji ujung-ke-ujung di Grasshopper

Seperti Task 5 lama, dengan penyesuaian: periksa juga output `Host` (lantai strip, komentar `"DID Sloped Railing host"`); geser kurva → ElementId **railing** tetap, host berganti, tidak ada host yatim (jumlah lantai berkomentar host = jumlah railing); heliks > 1 putaran → pesan overlap.

---

### Task 7: Tipe host bawaan "DID Railing Host" dan input Host Type terlihat

**Model:** Sonnet 5.5

Permintaan user 2026-11-16: input pemilihan tipe lantai host terlihat di komponen, dan tipe lantai "kosong" bawaan yang otomatis masuk ke Revit saat komponen dipakai. Lantai adalah system family (tidak bisa `.rfa` dan tidak bisa tanpa geometri), jadi "kosong" = satu lapis setebal minimum Revit dengan material transparan.

**Bukti uji controller (dokumen `repit`, di-rollback):** `CompoundStructure.CreateSingleLayerCompoundStructure` ditolak ("wrong EndCap condition"). Yang berhasil: `ft = (FloorType)baseType.Duplicate(name)`; `cs = ft.GetCompoundStructure()`; `cs.SetLayers([new CompoundStructureLayer(CompoundStructure.GetMinimumLayerThickness(), MaterialFunctionAssignment.Structure, materialId)])`; `cs.StructuralMaterialIndex = 0`; `ft.SetCompoundStructure(cs)` → tebal 0,794 mm. `Material.Create(doc, name)` + `Transparency = 100`. Strip host dengan tipe itu: bbox lantai −0,8..1000 mm, railing ber-host 0..2100 mm (ikut miring), volume 0,00 m³.

**Files:**
- Modify: `src/DID.RirKit.Revit/SlopedRailingFactory.cs`
- Modify: `src/DID.RirKit.GH/Components/AddSlopedRailing.cs`
- Modify: `tests/DID.RirKit.LiveTests/SlopedRailingTests.cs`
- Modify: `docs/PRINSIP-RIR.md` §6 `### Railing` (butir baru bertanda **[U]**: cara membuat tipe lantai satu lapis tipis, EndCap error pada `CreateSingleLayerCompoundStructure`)

**Interfaces:**
- Produces (namespace `DID.RirKit.Revit`):
  ```csharp
  public const string HostTypeName = "DID Railing Host";
  public const string HostMaterialName = "DID Railing Host";
  // Returns the FloorType named HostTypeName, creating it (and its material) when missing. Needs an open transaction.
  // Creation: material = existing Material named HostMaterialName, else Material.Create + Transparency = 100;
  // base type = first non-foundation FloorType with a compound structure, by Name Ordinal; Duplicate(HostTypeName);
  // single Structure layer of CompoundStructure.GetMinimumLayerThickness() with that material; StructuralMaterialIndex = 0.
  // No suitable base type → InvalidOperationException("The document has no floor type to base 'DID Railing Host' on.").
  public static ElementId EnsureHostTypeId(Document doc);
  ```
- GH `AddSlopedRailing`: input `Host Type` relevansi **Primary** (bukan Occasional), deskripsi `"Floor type of the host strip. Empty uses 'DID Railing Host' (0.8 mm, transparent), created automatically"`. Bila kosong → `SlopedRailingFactory.EnsureHostTypeId(document)` (dipanggil di dalam `UpdateDocument`, sebelum tanda tangan dihitung). `ThinnestFloorTypeId` tidak lagi dipakai komponen tetapi tetap ada.

- [ ] **Step 1: Tulis uji langsung yang gagal:**
  - `EnsureHostType_CreatesOnce`: panggil dua kali → Id sama; `GetCompoundStructure().GetWidth()` ≈ `GetMinimumLayerThickness()` (1e-9 ft); material lapis 0 bernama `"DID Railing Host"` dengan `Transparency == 100`; jumlah FloorType bernama `"DID Railing Host"` = 1.
  - `EnsureHostType_ReusesExistingMaterial`: buat material `"DID Railing Host"` lebih dulu → `EnsureHostTypeId` memakainya (tidak membuat material kedua).
  - `Sloped_Straight_DidHostType`: seperti `Sloped_Straight_FollowsRise` tetapi `HostTypeId = EnsureHostTypeId(doc)` → asersi sama.
- [ ] **Step 2:** `tools/live-test.ps1 -Filter EnsureHostType` → gagal build.
- [ ] **Step 3:** Implementasikan `EnsureHostTypeId` dan perubahan GH; perbarui PRINSIP.
- [ ] **Step 4:** Jalankan filter `EnsureHostType` dan `Sloped_` lewat Revit MCP → semua PASS; lalu seluruh uji langsung → tidak ada regresi; jumlah `Railing`, `Floor`, `FloorType`, `Material` sebelum = sesudah.
- [ ] **Step 5:** `dotnet build DID.RirKit.sln -c Release` → 0 error; `dotnet test tests/DID.RirKit.Core.Tests` → lulus.
- [ ] **Step 6: Commit** `feat: default 'DID Railing Host' floor type, visible Host Type input`.
