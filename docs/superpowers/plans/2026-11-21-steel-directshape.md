# DID Steel (DirectShape) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking. Subagent: Sonnet.

**Goal:** Tiga komponen GH `DID Steel Plate RIR`, `DID Steel Bolts RIR`, `DID Steel Anchors RIR` yang membuat pelat, baut, dan angkur sebagai DirectShape Revit, tanpa API Advance Steel.

**Architecture:** Tiga lapis RIR Kit. `Core` (murni, xUnit): `PlateOutline` dan `FastenerFrame` dipulihkan dari `e992813`, ditambah `SteelShapes` (ukuran baut/angkur, heksagon, muka pelat), `PlateRecord` (serialisasi data pelat), `FastenerPlacement` (grip melewati pelat), `SteelSignature`. `Revit` (feet, tanpa Transaction sendiri): `SteelSolids` (Solid dari Core), `SteelDirectShape` (buat/perbarui DS + tipe), `SteelSource` (Extensible Storage). `GH`: 3 `ElementTrackerComponent` memakai `ReconstructElement` standar (DirectShape bisa di-pin, jadi tracking manual lama tidak perlu).

**Tech Stack:** C# 12, .NET 8 (`net8.0-windows`), Revit 2026 API, RhinoCommon + Grasshopper (Rhino 8), RhinoInside.Revit 1.35.9540, xUnit, Revit MCP.

**Spec:** `docs/superpowers/specs/2026-11-21-steel-directshape-design.md`

## Global Constraints

- Worktree `../RirKit-steel-ds`, branch `feat/steel-ds` dari `main` (e48d49d). Spec dan plan ini ada di checkout `main` sebagai file untracked; Task 1 menyalinnya ke worktree dan meng-commit-nya di sana.
- **Dilarang**: referensi atau `Assembly.LoadFrom` ke apa pun di `C:\Program Files\Autodesk\Revit 2026\AddIns\SteelConnections\`, `FabricationTransaction`, dan namespace `Autodesk.AdvanceSteel.*`. `csproj` tidak boleh mendapat referensi baru.
- Aturan lapis: `Core` tanpa Rhino/GH/Revit; `Revit` tanpa GH/RhinoInside, semua panjang **feet**, tidak membuat `Transaction`; `GH` semua panjang dalam satuan model Rhino, konversi hanya lewat `GeometryEncoder.ToInternalLength` / `GeometryDecoder.ToModelLength`.
- Error input = `RhinoInside.Revit.GH.Exceptions.RuntimeException` (bukan `ArgumentException`). Core boleh melempar `ArgumentException`; GH menangkapnya dan melempar ulang sebagai `RuntimeException` dengan pesan yang sama.
- Komponen (tab `DID`, panel `Struktur`, `GH_Exposure.primary`):

  | Kelas | Nama | Nickname | GUID |
  | --- | --- | --- | --- |
  | `AddSteelPlate` | `DID Steel Plate RIR` | `S-Plate` | `D978BBF8-28B4-449E-BA3F-91419565F3F6` |
  | `AddSteelBolts` | `DID Steel Bolts RIR` | `S-Bolt` | `D8ACAF2A-1847-409B-8D47-36A46A1F9AB0` |
  | `AddSteelAnchors` | `DID Steel Anchors RIR` | `S-Anchor` | `30AA885D-0710-413B-B7D2-52670A9233D9` |

- Schema Extensible Storage `DID_RirKit_SteelDsSource`, GUID `713B34A6-FEA8-4A45-AA4D-12E9C918B875`, dua field string: `Signature` dan `Plate` (kosong untuk baut/angkur). Pola sama dengan `RailingSource.cs` (Lookup dulu, baru build).
- Default (mm): tebal pelat 10, lubang Ø18, baut Ø16, angkur Ø20 dengan panjang 400.
- Nama tipe DirectShapeType (angka dibulatkan ke mm bulat, culture invariant): pelat `DID PL {t}`, baut `DID Bolt M{d}`, angkur `DID Anchor M{d} L{L}`.
- Uji hidup: `tools/live-test.ps1 -Filter <teks>`, lalu potongan C#-nya ditempel ke `mcp__revit__send_code_to_revit`. Setiap uji berjalan di `SubTransaction` + `RollBack` (0 elemen tersisa). Revit MCP dan Rhino MCP dipanggil **bergantian**, tidak paralel.
- Kriteria wajib dari PRINSIP-RIR §8.4: recompute tanpa perubahan input tidak mengubah ElementId apa pun.

## Review Focus

1. **Lubang di luar pelat atau di tepi** → error per item yang menyebut indeks lubang, bukan Solid rusak. Diuji `Plate_HoleOutside_Throws` (Task 4) dan `Validate_HoleOutside_*` (Task 2).
2. **Baut miring terhadap pelat** (`Direction` tidak sejajar normal) → grip dihitung dari perpotongan sumbu dengan setiap muka pelat. Bila sumbu sejajar bidang pelat, keluar error yang jelas. Diuji `ThroughPlates_TiltedAxis_*` dan `ThroughPlates_AxisInPlane_Throws` (Task 2).
3. **Pelat host diganti atau dihapus** → baut/angkur membaca ulang `PlateRecord` setiap solve. Elemen bukan pelat DID menghasilkan error "Host must be a plate made by DID Steel Plate RIR". Diuji `Source_NonDidElement_ReturnsFalse` (Task 3).
4. **Satuan ganda** (feet dikira mm) → dimensi dibaca balik lewat bounding box: `Plate_Thickness_Exact`, `Bolt_Dimensions_Exact` (Task 3).
5. **Ubah tebal lalu kembali** → ElementId tetap, geometri ikut berubah, dan nama tipe ikut berubah. Diuji `DirectShape_Update_KeepsId` (Task 3) dan langkah e2e Task 5.

---

### Task 1: Worktree, pulihkan Core lama, spike DirectShape (GERBANG)

**Files:**
- Restore dari `e992813`: `src/DID.RirKit.Core/PlateOutline.cs`, `src/DID.RirKit.Core/FastenerFrame.cs`, `tests/DID.RirKit.Core.Tests/PlateOutlineTests.cs`, `tests/DID.RirKit.Core.Tests/FastenerFrameTests.cs`, `src/DID.RirKit.GH/Resources/SteelPlate.png`, `SteelBolts.png`, `SteelAnchors.png`
- Create: `tests/live/steel-ds-spike.md`
- Modify: `docs/PRINSIP-RIR.md` (bagian 6: sub-bagian baru `### Steel as DirectShape`, butir bertag `[U]`)

- [ ] **Step 1:** `git worktree add ../RirKit-steel-ds -b feat/steel-ds main`. Salin spec + plan ini ke worktree. Lalu `git checkout e992813 -- <7 file di atas>`. Bila `.csproj` GH memakai `EmbeddedResource` per file, tambahkan 3 PNG mengikuti pola ikon lain.
- [ ] **Step 2:** `dotnet test tests/DID.RirKit.Core.Tests`. Expected: semua lolos, termasuk `PlateOutlineTests` dan `FastenerFrameTests`.
- [ ] **Step 3:** Spike lewat Revit MCP (pakai `SubTransaction` + `RollBack`; log per langkah ke file scratchpad). Catat jawabannya di `steel-ds-spike.md`:

  | # | Pertanyaan | Dipakai oleh |
  | --- | --- | --- |
  | Q1 | `DirectShape.IsValidCategoryId` untuk `OST_StructConnectionPlates`, `OST_StructConnectionBolts`, `OST_StructConnectionAnchors`, `OST_StructConnections`, `OST_GenericModel` | `SteelCategories` |
  | Q2 | `DirectShape.CreateElement` + `SetShape(solid)` lalu `SetShape` lagi dengan solid lain: ElementId sama? bbox ikut berubah setelah `Regenerate`? | `SteelDirectShape.CreateOrUpdate` |
  | Q3 | `DirectShapeType.Create(doc, name, catId)` + `ds.ChangeTypeId(typeId)` (atau `ds.SetTypeId`): diterima? Nama tipe muncul di `ELEM_TYPE_PARAM`/`SYMBOL_NAME_PARAM`? | `SteelDirectShape` |
  | Q4 | `ds.Pinned = true` diterima? | tracking RIR |
  | Q5 | `BooleanOperationsUtils.ExecuteBooleanOperation(plate, cylinder, Difference)` untuk pelat miring 30° dan pelat tegak | `SteelSolids.Plate` |
  | Q6 | `new SolidOptions(materialId, ElementId.InvalidElementId)` di `CreateExtrusionGeometry`: material tampil di DS? | input Material |
  | Q7 | Entity Extensible Storage bisa ditulis ke DirectShape? | `SteelSource` |

- [ ] **Step 4: GERBANG.** Stop dan lapor ke user bila Q2, Q4, atau Q7 gagal, atau bila Revit hang. Bila Q1 menolak kategori koneksi, pakai fallback berikutnya yang diterima dan catat. Bila Q3 gagal, tipe dilewati dan ukuran ditulis ke parameter `Comments` (catat sebagai revisi di plan ini).
- [ ] **Step 5:** Tulis temuan ke PRINSIP-RIR. Commit: `docs: DirectShape steel spike, restore plate outline and fastener frame`.

### Task 2: Core — bentuk, rekaman pelat, penempatan, signature

**Files:**
- Create: `src/DID.RirKit.Core/SteelShapes.cs`, `PlateRecord.cs`, `FastenerPlacement.cs`, `SteelSignature.cs`
- Test: `tests/DID.RirKit.Core.Tests/SteelShapesTests.cs`, `PlateRecordTests.cs`, `FastenerPlacementTests.cs`, `SteelSignatureTests.cs`

**Interfaces:**
- Consumes: `Vec3`, `PlateOutline.From(IReadOnlyList<Vec3>, bool flip, double tol)`, `FastenerFrame.At/ProjectToPlane/IsInside`.
- Produces:
  - `enum PlateJustification { Bottom = 0, Center = 1, Top = 2 }`
  - `static class SteelShapes`:
    - `(double Bottom, double Top) PlateFaces(double thickness, PlateJustification j)`, berupa offset sepanjang normal dari bidang boundary. Bottom = (0, t), Center = (−t/2, t/2), Top = (−t, 0).
    - `IReadOnlyList<Vec3> Hexagon(FastenerFrame f, double acrossFlats)`, berupa 6 titik di bidang f. Titik 0 = `Origin + XAxis·acrossFlats/√3`, urutan CCW terhadap `Axis`.
  - `record BoltLayout(double HeadFrom, double HeadTo, double ShankFrom, double ShankTo, double NutFrom, double NutTo, double AcrossFlats)` + `static BoltLayout For(double d, double grip)`. Semua jarak diukur sepanjang `Axis` dari muka atas pelat pertama. Head = [0, 0,625d]; Nut = [−grip−0,8d, −grip]; Shank = [−grip−0,8d−0,3d, 0,625d]; AcrossFlats = 1,5d.
  - `record AnchorLayout(double RodFrom, double RodTo, double WasherFrom, double WasherTo, double WasherSide, double NutFrom, double NutTo, double AcrossFlats)` + `static AnchorLayout For(double d, double length, double plateThickness)`. Washer = [0, 0,3d] dengan sisi 3d; Nut = [0,3d, 1,1d]; RodTo = 1,4d; RodFrom = −(plateThickness + length); AcrossFlats = 1,5d.
  - `sealed record PlateRecord(PlateOutline Outline, double Thickness, PlateJustification Justification)` + `string Serialize()` / `static PlateRecord Parse(string)` (invariant culture, format `R`).
  - `static class FastenerPlacement`: `(FastenerFrame Frame, double Grip) ThroughPlates(Vec3 point, Vec3? axis, IReadOnlyList<PlateRecord> plates, double tol)`. Default axis = normal pelat 0. Algoritmanya: potong garis (point, axis) dengan dua bidang muka tiap pelat. `Frame.Origin` = titik pada s maksimum, `Grip` = s maks − s min. Titik yang diproyeksikan ke bidang pelat 0 harus `IsInside`.
  - `static class SteelSignature`: `string Plate(PlateRecord r, IReadOnlyList<Vec3> holes, double holeDiameter, long materialId, double tol)` dan `string Fastener(string kind, FastenerFrame f, double d, double lengthOrGrip, long materialId, double tol)`. Setiap angka dibulatkan ke kelipatan `tol`.

- [ ] **Step 1: Tulis uji yang gagal** (xUnit, gaya `Vec3Tests`):
  - `PlateFaces_Center_IsSymmetric`: (−5, 5) untuk t=10.
  - `Hexagon_FirstCorner_OnXAxis` dan `Hexagon_AllCorners_AtCircumradius` (24/√3 untuk acrossFlats 24).
  - `Bolt_M16_Grip20`: Head [0, 10], Nut [−32,8, −20], ShankFrom −37,6, AcrossFlats 24.
  - `Bolt_ZeroDiameter_Throws`, `Bolt_ZeroGrip_Throws` (ArgumentException).
  - `Anchor_M20_L400_T20`: RodFrom −420, Washer [0, 6], sisi 60, Nut [6, 22], RodTo 28.
  - `PlateRecord_RoundTrip_Sloped30`: Parse(Serialize(x)) menghasilkan titik, normal, t, dan j yang sama.
  - `PlateRecord_Parse_Garbage_Throws`.
  - `ThroughPlates_TwoStackedPlates_GripIsSum`: pelat datar t=10 di z=0 dan pelat datar t=12 di z=10 (Bottom). Grip 22, Origin.Z 22.
  - `ThroughPlates_TiltedAxis_GripIsLonger`: sumbu miring 30° pada satu pelat t=10 menghasilkan grip 10/cos30°.
  - `ThroughPlates_AxisInPlane_Throws`.
  - `ThroughPlates_PointOutside_Throws`. Pesannya memuat "outside".
  - `Validate_HoleOutside_*`: `SteelShapes.ValidateHoles(PlateOutline o, IReadOnlyList<Vec3> holes, double holeD, double tol)` melempar error dengan indeks lubang bila pusat di luar poligon. Lubang yang menyentuh tepi (jarak pusat ke tepi < d/2) juga ditolak. Tambahkan method ini ke `SteelShapes`.
  - `Signature_SameInput_Equal`, `Signature_ThicknessChange_Differs`, `Signature_NoiseBelowTol_Equal`.
- [ ] **Step 2:** `dotnet test tests/DID.RirKit.Core.Tests --filter "FullyQualifiedName~Steel|PlateRecord|FastenerPlacement"`. Expected: gagal kompilasi.
- [ ] **Step 3:** Implementasikan keempat file sesuai Interfaces.
- [ ] **Step 4:** `dotnet test tests/DID.RirKit.Core.Tests`. Expected: semua lolos (uji lama juga).
- [ ] **Step 5:** Commit `feat(core): steel shapes, plate record, fastener placement and signature`.

### Task 3: Revit — Solid, DirectShape, Extensible Storage

**Files:**
- Create: `src/DID.RirKit.Revit/SteelSolids.cs`, `SteelDirectShape.cs`, `SteelSource.cs`
- Test: `tests/DID.RirKit.LiveTests/SteelDsTests.cs`

**Interfaces:**
- Consumes: semua yang dihasilkan Task 2, dan hasil spike Task 1 (kategori, cara set tipe).
- Produces:
  - `enum SteelKind { Plate, Bolt, Anchor }`
  - `static class SteelSolids`:
    - `Solid Plate(PlateRecord r, IReadOnlyList<XYZ> holeCenters, double holeDiameter, ElementId materialId)`. Ekstrusi loop outline yang digeser ke muka bawah sepanjang normal setebal `Thickness`, lalu `Difference` dengan silinder lubang yang lebih panjang dari tebal pelat.
    - `IList<GeometryObject> Bolt(FastenerFrame f, BoltLayout l, double d, ElementId materialId)` (kepala heksagon, silinder shank, mur heksagon).
    - `IList<GeometryObject> Anchor(FastenerFrame f, AnchorLayout l, double d, ElementId materialId)` (batang, ring persegi, mur).
    - Silinder dibuat dari ekstrusi loop dua `Arc`. Semua solid memakai `new SolidOptions(materialId, ElementId.InvalidElementId)`.
  - `static class SteelDirectShape`:
    - `ElementId CategoryFor(SteelKind k)` (konstanta dari spike Q1).
    - `string TypeName(SteelKind k, double dMm, double lengthMm)`. Format ada di Global Constraints. Untuk pelat, `dMm` = tebal.
    - `DirectShape CreateOrUpdate(Document doc, Element? old, SteelKind kind, IList<GeometryObject> shape, string typeName, string signature, string plateRecord)`. Bila `old` adalah `DirectShape` yang valid dengan kategori sama: `SetShape` + set tipe + tulis source, lalu kembalikan `old`. Selain itu: `CreateElement` baru. `ApplicationId` = `"DID.RirKit"`, `ApplicationDataId` = `kind.ToString()`.
    - `bool IsUnchanged(Element? old, string signature)`.
    - Tipe dicari dengan find-or-create berdasarkan nama + kategori (`FilteredElementCollector` `DirectShapeType`).
  - `static class SteelSource`: `void Write(Element e, string signature, string plateRecord)`, `bool TryReadSignature(Element e, out string sig)`, `bool TryReadPlate(Element e, out PlateRecord rec)`.

- [ ] **Step 1: Tulis uji hidup** (`[LiveTest]`, pola `FloorTests`, satuan feet, ukuran dari mm/304,8):
  - `SteelDs_Plate_Thickness_Exact`: pelat datar 300×200 dengan t=10. Tinggi bbox = 10 mm ± 0,01.
  - `SteelDs_Plate_Sloped30_Volume`: volume = 300·200·10 mm³ ± 0,1 %.
  - `SteelDs_Plate_TwoHoles_Volume`: volume berkurang 2·π·9²·10 ± 0,5 %.
  - `SteelDs_Plate_HoleOutside_Throws` (melalui `SteelShapes.ValidateHoles`).
  - `SteelDs_Bolt_Dimensions_Exact`: M16 dengan grip 20. Panjang bbox sepanjang Z = 0,625·16 + 20 + 0,8·16 + 0,3·16 = 47,6 mm ± 0,05.
  - `SteelDs_Anchor_Length_Exact`: M20 L400 pada pelat t=20. Panjang Z = 420 + 1,4·20 = 448 mm ± 0,05.
  - `SteelDs_DirectShape_Update_KeepsId`: create t=10 lalu `CreateOrUpdate(old)` dengan t=20. Id sama, tinggi bbox 20, nama tipe `DID PL 20`.
  - `SteelDs_Category_IsExpected` untuk ketiga jenis.
  - `SteelDs_Source_RoundTrip`, dan `Source_NonDidElement_ReturnsFalse` (pakai sebuah Wall/Level yang sudah ada).
  - `SteelDs_IsUnchanged_SameSignature_True`.
- [ ] **Step 2:** `dotnet build`. Expected: gagal (kelas belum ada).
- [ ] **Step 3:** Implementasikan ketiga file.
- [ ] **Step 4:** `tools/live-test.ps1 -Filter SteelDs_` → tempel ke Revit MCP. Expected: semua lolos dan 0 elemen tersisa. Lalu jalankan semua uji hidup (regresi pipe/duct/floor/railing) dan pastikan semuanya lolos.
- [ ] **Step 5:** Commit `feat(revit): steel plate, bolt and anchor as DirectShape`.

### Task 4: GH — tiga komponen

**Files:**
- Create: `src/DID.RirKit.GH/Components/AddSteelPlate.cs`, `AddSteelBolts.cs`, `AddSteelAnchors.cs`, `AddSteelFastenerBase.cs`
- Modify: `tools/make-icons.ps1` (blok ikon lama dari `e992813` boleh disalin) dan `README.md` (tabel komponen)

**Interfaces:**
- Consumes: Task 2 dan 3. Kerangka lama di `git show 8182021:src/DID.RirKit.GH/Components/<file>` boleh dipakai sebagai titik awal. Ganti `SteelPlateFactory`/`FastenerFactory`/`SteelSource` (AS) dengan `SteelSolids` + `SteelDirectShape` + `SteelSource` (baru), dan pakai `ReconstructElement` standar (bukan tracking manual `e992813`).
- Input (semua panjang dalam satuan model Rhino):
  - Plate: `Document` (Occasional), `Boundary` (Curve, item), `Thickness` (Primary, default 10 mm), `Justification` (int 0/1/2, Primary), `Flip` (Occasional), `Holes` (Point, list, Primary, opsional), `Hole Diameter` (Primary, default 18 mm), `Material` (`RirParams.Material`, Occasional). Output `Plate`.
  - Bolts: `Document`, `Connect` (GraphicalElement, list: pelat, dengan pelat pertama membawa kepala), `Point`, `Direction` (Occasional), `Diameter` (default 16 mm), `Material`. Output `Bolt`.
  - Anchors: `Document`, `Host` (GraphicalElement, item: base plate), `Point`, `Direction` (Occasional; default normal pelat: mur di atas, batang ke bawah; penempatan memakai `FastenerPlacement.ThroughPlates` dengan satu pelat, grip = tebal pelat), `Diameter` (default 20 mm), `Length` (default 400 mm, panjang tanam di bawah muka bawah pelat), `Material`. Output `Anchor`.
- Alur per iterasi: `ReconstructElement<ARDB.Element>(doc, output, old => …)`. Baca input; hasil Core `ArgumentException` dilempar ulang sebagai `RuntimeException`; hitung signature. Bila `SteelDirectShape.IsUnchanged(old, sig)`, kembalikan `old`. Selain itu, buat Solid dan panggil `CreateOrUpdate`. `Message` menampilkan nama tipe.
- Pelat menulis `PlateRecord.Serialize()` ke `SteelSource`. Baut/angkur membaca `SteelSource.TryReadPlate` untuk setiap host; bila gagal: `RuntimeException("Host must be a plate made by DID Steel Plate RIR.")`.

- [ ] **Step 1:** Implementasikan keempat file dan ikon.
- [ ] **Step 2:** `dotnet build -c Release`. Expected: 0 error dan 0 warning baru.
- [ ] **Step 3:** `dotnet test tests/DID.RirKit.Core.Tests`. Expected: lolos.
- [ ] **Step 4:** Commit `feat(gh): DID Steel Plate, Bolts and Anchors as DirectShape`.

### Task 5: Deploy + uji GH end-to-end (GERBANG USER)

**Files:**
- Create: `tests/live/gh-e2e-steel-ds.md`

- [ ] **Step 1:** Minta user menutup Revit, lalu jalankan `./deploy.ps1`. User membuka Revit + RIR. Hubungkan lewat skill `did-connect-rhino-inside-revit`.
- [ ] **Step 2:** Jalankan regresi dulu: `tests/live/regress-v1.gh` sesuai `regress-v1.md`. Expected: sama dengan sebelumnya.
- [ ] **Step 3:** Di dokumen GH terpisah (via `EnqueueIdlingAction`, lihat `tests/live/gh-e2e.md`), uji **satu per satu** dan catat hasil tiap langkah:
  1. Pelat datar 300×200 dengan 4 lubang. Recompute: Id sama.
  2. Ubah tebal 10→20→10. Id sama, nama tipe berubah.
  3. Pelat miring 30° dan pelat tegak.
  4. Baut melalui 2 pelat bertumpuk di 4 titik lubang. Recompute: Id sama. Grip = jumlah tebal.
  5. Angkur pada base plate di 4 titik.
  6. Cabut wire Boundary: pelat terhapus, baut error "Host…".
  7. Unpin satu baut, recompute: baut dibiarkan dengan peringatan.
  8. Hapus satu pelat di Revit, recompute: pelat dibuat lagi.
  9. Error Mode Skip: satu titik di luar pelat tidak membatalkan titik lain.
  10. Buat schedule Structural Connections: nama tipe dan jumlah benar.
- [ ] **Step 4:** Bila Revit hang atau crash di langkah mana pun: stop, catat, dan lapor ke user. Jangan lanjut.
- [ ] **Step 5:** Commit `test: GH end-to-end for steel DirectShape components`.

### Task 6: Dokumen, review, izin merge

**Files:**
- Modify: `docs/PRINSIP-RIR.md` (§10 Temuan: Advance Steel dihentikan dan alasannya; DirectShape sebagai pengganti), `README.md`

- [ ] **Step 1:** Perbarui dokumen.
- [ ] **Step 2:** Jalankan review seluruh branch (`superpowers:requesting-code-review`), lalu perbaiki temuannya.
- [ ] **Step 3:** Minta izin user untuk merge ke `main`, deploy, dan push ke GitHub `didink87/did-rir-kit`. Jangan merge tanpa izin.
