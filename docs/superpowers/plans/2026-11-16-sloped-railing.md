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

### Task 3: Revit — `RailingFactory`

**Model:** Sonnet 5.5

**Files:**
- Create: `src/DID.RirKit.Revit/RailingFactory.cs`
- Modify: `tests/DID.RirKit.LiveTests/Fixtures.cs` (tambah `AnyRailingType`)
- Test: `tests/DID.RirKit.LiveTests/RailingTests.cs`

**Interfaces:**
- Consumes: `RailPath`, `PathSeg`, `SegKind` (Task 2); aturan Z dari `docs/PRINSIP-RIR.md` §6 Railing (Task 1).
- Produces (namespace `DID.RirKit.Revit`, semua panjang feet, **koordinat Z absolut model** di semua parameter dan nilai balik):
  ```csharp
  public enum RailingUpdate { Unchanged, Updated, Failed }
  public static class RailingFactory
  {
      public static ElementId DefaultTypeId(Document doc);   // GetDefaultElementTypeId(StairsRailingType); bila invalid → RailingType pertama urut Name (Ordinal); bila tidak ada → InvalidElementId
      public static PathSeg ToSeg(Curve c);                    // Line → Line; Arc → Arc (Mid = Evaluate(0.5, true)); lainnya → ArgumentException
      public static IList<Curve> GetPathAbsolute(Railing r);   // GetPath() dikonversi ke Z absolut menurut aturan Task 1
      public static Railing Create(Document doc, IList<Curve> path, ElementId typeId, ElementId levelId);
      public static RailingUpdate TryUpdate(Railing r, IList<Curve> path, ElementId typeId, ElementId levelId);
  }
  ```
- `Create`: lempar `ArgumentException` bila `RailPath.Validate(segs, doc.Application.VertexTolerance, doc.Application.ShortCurveTolerance, doc.Application.AngleTolerance)` tidak null (pesannya diteruskan), atau bila jalur tertutup dan Task 1 mencatat jalur tertutup ditolak (`"Closed curves are not supported by Revit railings. Split the curve."`). Jalur dikonversi ke Z yang diharapkan Revit menurut aturan Task 1, `Railing.Create`, lalu set `STAIRS_RAILING_BASE_LEVEL_PARAM` = level dan `STAIRS_RAILING_HEIGHT_OFFSET` sesuai aturan Task 1 sehingga `GetPathAbsolute` = `path`.
- `TryUpdate` (urutan): `r` tidak valid → `Failed`. Tipe beda → `Element.IsValidType` lalu `ChangeTypeId` (gagal → `Failed`). Level beda → set parameter level (dan offset sesuai aturan). `RailPath.SameAs(GetPathAbsolute(r) → segs, path → segs, VertexTolerance)` → bila sama dan tipe/level tidak berubah kembalikan `Unchanged` **tanpa** memanggil `SetPath`; selain itu `SetPath` lalu `Updated`. Exception Revit dari `SetPath` → `Failed`.
- Fixture: `public static RailingType AnyRailingType(Document doc)` — `RailingType` pertama urut `Name` Ordinal, atau `LiveAssertException("fixture: document has no railing type")`.

- [ ] **Step 1: Tulis uji langsung yang gagal** di `RailingTests.cs` (pola `FloorTests`: `[LiveTest] public static void M(Document doc)`, helper mm→feet, `doc.Regenerate()` sebelum mengukur, Z diukur dari `GetPathAbsolute` relatif `level.Elevation`, tol 1 mm):
  - `Railing_Flat_KeepsZ`: garis datar Z=0 → Z awal/akhir 0.
  - `Railing_SlopedLine_KeepsZ`: (0,0,0)→(0,5000,1000) → Z akhir 1000; bbox Max.Z − Min.Z ≥ 900 mm.
  - `Railing_Mixed_KeepsEachZ`: jalur kasus C Task 1 → keempat titik Z sesuai.
  - `Railing_Arc_KeepsMid`: busur miring kasus D (atau busur datar kasus E bila Task 1 mencatat busur miring ditolak) → `ToSeg` jalur hasil `Kind == Arc` dan Mid Z = input Mid Z.
  - `Railing_PathBelowLevel_KeepsZ`: kasus H → Z awal −500, akhir +500.
  - `Railing_Update_SamePath_Unchanged`: `Create` lalu `TryUpdate` jalur sama → `Unchanged`, Id sama.
  - `Railing_Update_NewPath_Updated`: `TryUpdate` dengan jalur miring lain → `Updated`, Id sama, Z akhir baru.
  - `Railing_Update_ChangeType`: hanya bila dokumen punya ≥2 tipe (selain itu lulus dengan catatan `"skipped: one railing type"`) → `Updated`, `GetTypeId()` = tipe baru.
  - `Create_Discontinuous_Throws`: dua garis dengan celah 50 mm → `ArgumentException` berpesan `"Curve is not continuous. Join it into one curve without gaps."`.
  - `DefaultTypeId_IsRailingType`: hasilnya elemen `RailingType`.
- [ ] **Step 2:** `tools/live-test.ps1 -Filter Railing` → gagal build (`RailingFactory` belum ada).
- [ ] **Step 3:** Implementasikan `RailingFactory.cs` dan `Fixtures.AnyRailingType`. Komentar kelas mengutip aturan Z dari PRINSIP §6 Railing.
- [ ] **Step 4:** `tools/live-test.ps1 -Filter "Railing_|Create_Discontinuous|DefaultTypeId"` → tempel ke Revit MCP. Expected: `TOTAL 10 PASS 10 FAIL 0`.
- [ ] **Step 5:** Jalankan seluruh uji langsung (`tools/live-test.ps1` tanpa filter) → tidak ada regresi; hitung `Railing` di dokumen sebelum dan sesudah via `send_code_to_revit` → sama.
- [ ] **Step 6: Commit** `feat(revit): railing factory with absolute-Z path`.

---

### Task 4: GH — `RailPathBuilder` dan komponen `DID Sloped Railing RIR`

**Model:** Sonnet 5.5

**Files:**
- Create: `src/DID.RirKit.GH/Support/RailPathBuilder.cs`
- Create: `src/DID.RirKit.GH/Components/AddSlopedRailing.cs`

**Interfaces:**
- Consumes: `RailingFactory`, `RailingUpdate` (Task 3); `RailPath`, `PathSeg` (Task 2); `Inputs`, `Tolerances`, `Conversions` (sudah ada di `Support`).
- Produces:
  ```csharp
  static class RailPathBuilder
  {
      // Rhino model units in, Rhino model units out. Never projects: Z is kept.
      public static List<Curve> Build(Curve curve, double tolerance, double angleTolerance, double minLength, bool allowTiltedArcs);
  }
  ```
  Algoritme `Build`: (1) `curve.Simplify(CurveSimplifyOptions.All & ~CurveSimplifyOptions.Merge, tolerance, angleTolerance) ?? curve`; (2) pecah dengan `DuplicateSegments()` (kurva tunggal → dirinya); (3) tiap segmen: linear dalam `tolerance` → `LineCurve`; `TryGetArc(out arc, tolerance)` dan (`allowTiltedArcs` atau normal busur sejajar Z dalam `angleTolerance`) → `ArcCurve`; lingkaran penuh → dua `ArcCurve` setengah; selain itu `ToArcsAndLines(tolerance, angleTolerance, minLength, 0)` lalu ulangi aturan busur pada tiap potongan, dan busur yang tidak boleh diganti `ToPolyline(0, 0, angleTolerance, 0, 0, tolerance, minLength, 0, true)` menjadi garis-garis. Hasil berurutan dari awal kurva ke akhir.
- `AddSlopedRailing : ElementTrackerComponent` — nama, nickname, kategori, sub-kategori, GUID di Global Constraints; deskripsi `"Adds a Railing that follows the curve in 3D, keeping its slope. Accepts straight, curved and non-planar curves."`.
  - Input:
    | Nama | Nick | Param | Akses | Relevansi | Deskripsi |
    | --- | --- | --- | --- | --- | --- |
    | `Document` | `DOC` | `RirParams.Document` | item | Occasional, Optional | `"Document to add the railing to. Empty uses the active Revit document"` |
    | `Curve` | `C` | `Param_Curve` | item | Binding | `"Railing path. Its Z is kept, so sloped, curved and non-planar curves give sloped railings"` |
    | `Type` | `T` | `RirParams.ElementType`, `SelectedBuiltInCategory = OST_StairsRailing` (properti ada di 1.35, `Parameters/ElementType.cs:27`) | item | Primary, Optional | `"Railing type loaded in Revit. Empty uses the document's default railing type"` |
    | `Level` | `L` | `RirParams.Level` | item | Primary, Optional | `"Base level. Empty uses the level nearest to the lowest point of the curve"` |
    | `Flipped` | `F` | `Param_Boolean` | item | Occasional, Optional | `"Flips the railing to the other side of its path. Empty means false"` |
    | `Tolerance` | `Tol` | `Param_Number` | item | Occasional, Optional | `"Maximum deviation when curves are converted to lines and arcs. Empty uses the Rhino document tolerance"` |
  - Output: `Railing`/`R` `RirParams.GraphicalElement`, `"Sloped railing element"`.
  - `TrySolveInstance`: `TryGetDocumentOrCurrent` → `ReconstructElement<ARDB.Architecture.Railing>(doc.Value, "Railing", old => …)`:
    1. `Curve` kosong → `return null!`. Kurva tidak valid → `RuntimeException("Curve is not valid.")`.
    2. Tipe: `Inputs.TryGet` → bila ada, `type.Value is not ARDB.Architecture.RailingType` → `RuntimeException($"Type '{type.Nomen}' is not a railing type.")`; bila kosong `RailingFactory.DefaultTypeId`, invalid → `RuntimeException("The document has no railing type. Load a railing family first.")`.
    3. Level: `RirParams.Level.GetDataOrDefault(this, DA, "Level", out level, doc, bbox.Min.Z)` (sama seperti `AddSlopedFloor`).
    4. `tolerance` = input `Tolerance` atau `Rhino.RhinoDoc.ActiveDoc?.ModelAbsoluteTolerance ?? Tolerances.Vertex(document)`, minimal `Tolerances.Vertex(document)`; `minLength = Tolerances.ShortCurve(document)`.
    5. `segments = RailPathBuilder.Build(curve, tolerance, Tolerances.Angle, minLength, allowTiltedArcs)`; `allowTiltedArcs` = hasil Task 1 kasus D sebagai konstanta bernama `TiltedArcsSupported` dengan komentar yang merujuk PRINSIP §6 Railing.
    6. `path`: tiap segmen `LineCurve lc` → `lc.Line.ToLine()`, `ArcCurve ac` → `ac.Arc.ToArc()` (ekstensi public `GeometryEncoder`, model units → feet). `RailPath.Validate` pada `path.Select(RailingFactory.ToSeg)` dengan toleransi Revit; pesan tidak null → `RuntimeException(pesan)`.
    7. `old` valid dan `RailingFactory.TryUpdate(old, path, typeId, level.Value.Id)` ≠ `Failed` → hasil = `old`. Selain itu `old.ReplaceElement(RailingFactory.Create(...), ExcludeUniqueProperties)` dengan `ExcludeUniqueProperties` = `ELEM_FAMILY_AND_TYPE_PARAM, ELEM_FAMILY_PARAM, ELEM_TYPE_PARAM, STAIRS_RAILING_BASE_LEVEL_PARAM, STAIRS_RAILING_HEIGHT_OFFSET` (daftar RIR `RailingByCurve`). `ArgumentException` dari factory → `RuntimeException(e.Message)`.
    8. `Flipped` (kosong = false) ≠ `rail.Flipped` → `rail.Flip()`.
    9. `Message = RailPath.Summary(segs)`; `DA.SetData("Railing", rail)`; kembalikan `rail`.
  - `Exposure` = `GH_Exposure.primary`.

- [ ] **Step 1:** Implementasikan `RailPathBuilder`.
- [ ] **Step 2:** Implementasikan `AddSlopedRailing`.
- [ ] **Step 3:** `dotnet build DID.RirKit.sln -c Debug` → 0 error, tidak ada warning baru; `dotnet test tests/DID.RirKit.Core.Tests` → semua lulus.
- [ ] **Step 4:** Periksa dengan `mcp__rea__inspect_managed_members` (atau reflection) bahwa `DID.RirKit.gha` memuat `DID.RirKit.GH.Components.AddSlopedRailing` dengan GUID di atas, dan catat hasilnya di pesan commit.
- [ ] **Step 5: Commit** `feat(gh): DID Sloped Railing RIR component`.

---

### Gerbang user (sebelum Task 5)

Plugin GH baru bisa dimuat setelah deploy, dan `deploy.ps1` + Loader dibuat oleh Task 11 rencana RIR Kit (belum dikerjakan). Pilihan untuk user:

1. Gabungkan `feat/sloped-railing` ke `feat/rir-kit-v1` lalu jalankan Task 11–12 RIR Kit; Task 5 di bawah ikut dijalankan pada gerbang yang sama, **atau**
2. Tunda Task 5.

Saat lingkungan siap: Revit ditutup → `deploy.ps1` → Revit dibuka → RIR → Grasshopper dari tab Rhinoceros.

---

### Task 5: Uji ujung-ke-ujung di Grasshopper dan dokumentasi

**Model:** Sonnet 5.5

**Files:**
- Create: `tests/live/gh-e2e-railing.md`
- Modify: `docs/PRINSIP-RIR.md`, `README.md` (bila sudah ada; bila belum, catatan masuk ke Task 13 RIR Kit)
- Modify: file mana pun yang perlu diperbaiki akibat temuan

Semua langkah di `GH_Document` baru di memori (bukan canvas user) lewat `mcp__rhino__run_csharp`/`run_python`; hasil diperiksa lewat `mcp__revit__send_code_to_revit`; bergantian.

- [ ] **Step 1 — termuat:** komponen GUID `B7D4F394-…` ada di `ComponentServer.ObjectProxies`, kategori `DID`, sub-kategori `Arsitektur`, nama `DID Sloped Railing RIR`.
- [ ] **Step 2 — bentuk:** (a) garis miring 0→5000 mm naik 1000 → railing, Z jalur sesuai (±1 mm). (b) polyline naik-datar-naik (kasus C). (c) busur miring. (d) heliks Rhino (`Helix` radius 1000, pitch 1500, 1 putaran) → railing heliks, `Message` memuat jumlah segmen. (e) kurva NURBS 3D bebas.
- [ ] **Step 3 — tipe:** sambungkan `Type` ke tipe railing kedua dari komponen `Element Types` RIR → tipe berubah, ElementId sama.
- [ ] **Step 4 — idempoten:** `NewSolution(true)` dua kali → ElementId semua railing identik.
- [ ] **Step 5 — perubahan dan hapus:** geser kurva → ElementId sama, jalur baru; putuskan kabel `Curve` → railing terhapus; unpin railing di Revit lalu solve → tidak diubah, ada peringatan.
- [ ] **Step 6 — error:** kurva dengan segmen vertikal → pesan `"Segment <i> is vertical…"`; `Type` diisi tipe lantai → `"… is not a railing type."`; tidak ada exception tak tertangani.
- [ ] **Step 7:** Bersihkan elemen uji (kosongkan input dulu agar tracking menghapus), tulis `tests/live/gh-e2e-railing.md`, perbarui PRINSIP §6 Railing dengan temuan, commit `test: sloped railing GH end-to-end`.
