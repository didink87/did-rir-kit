# DID Steel Plate + Fasteners RIR Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Lima komponen Grasshopper di tab `DID` untuk detail struktur baja Revit: `DID Steel Plate RIR` (pelat dari boundary poligon bebas, boleh miring/tegak) dan empat komponen pengencang: `DID Steel Bolts RIR`, `DID Steel Anchors RIR`, `DID Steel Holes RIR`, `DID Shear Studs RIR`.

**Architecture:** Tiga lapis RIR Kit seperti biasa. `Core` menambah `PlateOutline` dan `FastenerFrame` (geometri murni, xUnit). `Revit` menambah `SteelApi` (satu-satunya file yang memakai API Advance Steel / Steel Fabrication milik Revit), `SteelPlateFactory`, `FastenerFactory`, `SteelSource` (tanda tangan input di Extensible Storage); semua masukan dalam feet. `GH` menambah `AddSteelPlate` dan basis `AddSteelFastenerBase` + empat turunannya, semuanya `ElementTrackerComponent`.

**Tech Stack:** C# 12, .NET 8 (`net8.0-windows`), Revit 2026 API + Steel Fabrication API (assembly di `C:\Program Files\Autodesk\Revit 2026\AddIns\SteelConnections\`), RhinoCommon + Grasshopper (Rhino 8.24), RhinoInside.Revit 1.35.9540, xUnit, Revit MCP.

**Spec:** bagian *Spesifikasi* di bawah (permintaan user 2026-11-17). **Wajib baca** `docs/PRINSIP-RIR.md` (seluruhnya) sebelum task lapis Revit atau GH, dan `docs/superpowers/plans/2026-11-16-sloped-railing.md` sebagai contoh pola komponen + uji yang sudah lolos.

## Spesifikasi

Permintaan user (2026-11-17): komponen RIR untuk detail struktural: **Steel Plate** dengan input boundary yang bisa dibuat seperti apa pun (boleh miring mengikuti permukaan tertentu, tetapi sisinya garis lurus), lalu **bolts** dalam empat jenis: bolts, anchor, holes, shear studs.

Yang sudah diperiksa saat menulis plan (2026-11-17, tanpa Revit hidup):

- Revit 2026 membuat elemen fabrikasi baja (Plate, Bolts, Anchors, Holes, Shear Studs; tab *Steel*) lewat **API Advance Steel yang tertanam di Revit**. Assembly ada di `C:\Program Files\Autodesk\Revit 2026\AddIns\SteelConnections\`:
  - `ASObjectsMgd.dll` berisi string tipe `Plate`, `SetPolygonContour`, `FinitRectScrewBoltPattern`, `CircleScrewBoltPattern`, `InfinitMidScrewBoltPattern`, `AnchorPattern`, `Connector` / `StudShearConnector`, `HoleFeature`, `GetFilerObjectByHandle`.
  - `Autodesk.SteelConnectionsDB.dll` berisi `FabricationTransaction` dan `GetFilerObjectFromReference`.
  - `ASGeometryMgd.dll` (namespace `Autodesk.AdvanceSteel.Geometry`: `Point3d`, `Vector3d`, `Polyline3d`), `ASCADLinkMgd.dll` (`Autodesk.AdvanceSteel.CADAccess`).
  - `RevitAPI.dll` punya `Autodesk.Revit.DB.Steel.SteelElementProperties` (`GetFabricationUniqueID(doc, Reference)`, `GetReference(doc, Guid)`, `GetRevitId(doc, Guid)`, `AddFabricationInformationForRevitElements(doc, ids)`).
  - Dynamo for Revit punya node `AdvanceSteel.Nodes.Plates.Plate.ByPolygon(Polygon)`: bukti API ini memang dipakai dari luar.
- Nama namespace, tanda tangan konstruktor, satuan internal Advance Steel (diduga **mm**), cara mendapat `ElementId` dari objek baru, dan perilaku rollback **belum diverifikasi**: semuanya dijawab Task 1 sebelum kode apa pun ditulis. Dekompilasi DLL Autodesk **tidak** diizinkan; pakai refleksi runtime di dalam Revit (lewat Revit MCP) dan dokumentasi publik.
- RIR 1.35 tidak punya komponen pelat/baut baja.

Perilaku yang diminta:

1. **Steel Plate**: input `Boundary` = satu kurva tertutup per pelat, semua sisi garis lurus (polyline, polycurve dari garis, atau rectangle). Bidangnya bebas: datar, miring, atau tegak. Kurva dengan busur/NURBS ditolak dengan pesan yang jelas. Input `Thickness`, `Justification` (posisi boundary terhadap tebal), `Flip` (balik arah tebal), `Material` (opsional).
2. **Pengencang**: tiap iterasi = satu `Host` + satu titik `Point` → satu elemen pengencang (pola 1 buah). Sumbu pengencang = normal pelat host (atau `Direction` bila diisi). Jenis:
   - **Bolts**: menghubungkan satu atau lebih elemen (`Connect`, list per cabang) dan otomatis melubangi semuanya. Input `Diameter`, `Standard`/`Grade` (opsional).
   - **Anchors**: ke satu host. Input `Diameter`, `Length`.
   - **Holes**: lubang tanpa baut di satu host. Input `Diameter`.
   - **Shear Studs**: ke satu host (pelat, atau balok bila Task 1 membuktikan bisa). Input `Diameter`, `Length`.
3. Solve ulang tanpa perubahan input tidak mengubah ElementId apa pun (kriteria wajib PRINSIP 8.4).

## Global Constraints

- Kerja di worktree baru `C:\Users\LEGION\Documents\Grasshopper Plugins\RirKit-steel`, branch `feat/steel-plate` dari `main` @ `8cff39c`. Jangan menyentuh checkout `RirKit` maupun `RirKit-railing`. Jangan push ke GitHub sampai Task 9 dan izin user.
- Aturan lapis: `Core` tanpa Rhino/GH/Revit; `Revit` tanpa GH/RhinoInside, semua panjang **feet**, tidak membuat `Transaction` Revit (pemanggil yang menyediakan); **hanya `SteelApi.cs` yang boleh `using Autodesk.AdvanceSteel.*` atau `RvtDwgAddon`** dan mengonversi feet ↔ satuan Advance Steel; `GH` semua panjang satuan model Rhino, konversi hanya lewat `GeometryEncoder.ToInternalLength` / `GeometryDecoder.ToModelLength`.
- Referensi assembly baja di `DID.RirKit.Revit.csproj` dan `DID.RirKit.LiveTests.csproj` memakai `HintPath` ke `C:\Program Files\Autodesk\Revit 2026\AddIns\SteelConnections\<nama>.dll` dengan `<Private>false</Private>`; `deploy.ps1` **tidak** boleh menyalin DLL Autodesk. `DID.RirKit.GH.csproj` tidak mereferensikan assembly baja.
- Nama komponen (jangan diubah; kategori `"DID"`, sub-kategori `"Struktur"`):

  | Kelas | Nama | Nickname | GUID |
  | --- | --- | --- | --- |
  | `AddSteelPlate` | `DID Steel Plate RIR` | `S-Plate` | `DBC672A7-E45F-4BF9-ADA8-AE07146D47B6` |
  | `AddSteelBolts` | `DID Steel Bolts RIR` | `S-Bolt` | `B1BF414B-2B81-48AF-A06E-E770A000E306` |
  | `AddSteelAnchors` | `DID Steel Anchors RIR` | `S-Anchor` | `89B0632A-0DF0-49F6-A05A-897D5A5010A6` |
  | `AddSteelHoles` | `DID Steel Holes RIR` | `S-Hole` | `168AD83F-B367-451B-A715-1E50ECF7AFD8` |
  | `AddShearStuds` | `DID Shear Studs RIR` | `S-Stud` | `90E1E154-3EAE-4C8A-BCDE-54FDDB8B00D2` |

- Schema Extensible Storage `DID_RirKit_SteelSource`, GUID `A275C5A8-E1EB-4452-A65F-6F3045E37666`, satu field string `Signature` (pola sama dengan `RailingSource`).
- Deskripsi input, pesan, komentar kode, README, dan `PRINSIP-RIR.md` dalam **bahasa Inggris** (dokumen repo sudah Inggris sejak v1). Laporan ke user dalam bahasa Indonesia.
- Validasi input melempar `RhinoInside.Revit.GH.Exceptions.RuntimeException`; pesan menyebut apa yang salah dan cara memperbaikinya.
- Uji langsung lewat `tools/live-test.ps1 -Filter <teks>` lalu potongan C#-nya ditempel ke `mcp__revit__send_code_to_revit`; tidak boleh meninggalkan elemen (SubTransaction + RollBack, **atau** hapus eksplisit bila Task 1 membuktikan rollback tidak membersihkan data Advance Steel). Panggil Revit MCP dan Rhino MCP **bergantian**, tidak paralel.
- Toleransi bilangan di uji Core `1e-9`; di uji langsung `0.5 mm`.
- Commit setelah tiap task, pesan berakhiran `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- Semua subagent memakai model **Sonnet 5.5** (keputusan user).

## Review Focus

1. **Pelat diganti (ElementId baru) saat hanya tebal/justifikasi/boundary bergeser** → baut yang terhubung ikut hilang atau yatim. Harapan: pelat diperbarui di tempat bila Task 1 membuktikan `SetPolygonContour`/`Thickness` bisa; baut tetap ada dan lubangnya ikut pindah. Dipatok `Plate_Update_Contour_KeepsId` dan `Bolt_SurvivesPlateUpdate` (Task 4, 5).
2. **Pelat host di-replace sehingga ElementId berubah** → komponen pengencang di hilir harus membuat ulang pengencangnya ke host baru, bukan diam-diam menahan yang lama. Tanda tangan pengencang memuat ElementId host. Dipatok `Signature_IncludesHostIds` (Task 5) dan langkah e2e (d) Task 8.
3. **Boundary miring/tegak menghasilkan pelat yang tebalnya ke arah "salah"** (masuk ke dalam permukaan) → aturan normal deterministik: normal tangan-kanan, dibalik bila `Z < 0`; `Flip` membalik akhir. Dipatok `Normal_*` (Task 2) dan `Plate_Vertical_ThicknessAlongNormal` (Task 4).
4. **Titik pengencang di luar pelat atau tidak di bidangnya** → titik diproyeksikan ke bidang pelat; di luar poligon = error per item yang menyebut indeks titik, bukan exception Advance Steel. Dipatok `Inside_*` (Task 3) dan `Fastener_PointOutside_Throws` (Task 5).
5. **Satuan ganda** (feet dianggap mm atau sebaliknya; pelat 10 mm jadi 3048 mm) → semua konversi hanya di `SteelApi`, dipatok `Plate_Thickness_Exact` dan `Bolt_Diameter_Exact` (Task 4, 5) yang membaca balik dimensi lewat bounding box Revit.

---

### Task 1: Spike — API Steel Fabrication di Revit hidup (GERBANG)

**Files:**
- Create: `tests/live/steel-spike.md` (kode yang dijalankan + keluaran mentah + jawaban Q1-Q12)
- Modify: `docs/PRINSIP-RIR.md` (bagian 6, sub-bagian baru `### Steel fabrication elements`, tiap butir bertag `[U]`)

Prasyarat: Revit 2026 terbuka dengan `Project1` (atau proyek uji lain) + Revit MCP tersambung. Bila `mcp__revit__send_code_to_revit` gagal, **berhenti** dan minta user membukanya. Tidak perlu Rhino/GH.

- [ ] **Step 1: Buat worktree dan salin plan**

```bash
cd "C:/Users/LEGION/Documents/Grasshopper Plugins/RirKit"
git worktree add "../RirKit-steel" -b feat/steel-plate main
cp docs/superpowers/plans/2026-11-17-steel-plate-fasteners.md "../RirKit-steel/docs/superpowers/plans/"
```

Expected: worktree baru di `8cff39c`, plan ada di dalamnya.

- [ ] **Step 2: Dump refleksi API dari dalam Revit**

Kirim ke Revit MCP kode yang, untuk setiap assembly yang sudah dimuat di `AppDomain.CurrentDomain` dengan nama `ASObjectsMgd`, `ASGeometryMgd`, `ASCADLinkMgd`, `Autodesk.SteelConnectionsDB`, mencetak tipe publik yang namanya cocok `Plate|Bolt|Anchor|Connector|Stud|Hole|FabricationTransaction|FilerObject|Polyline3d|Point3d|Vector3d|DatabaseManager|Units` beserta namespace, konstruktor publik, dan method/properti publiknya (bukan warisan). Simpan keluaran mentah ke `steel-spike.md`. Bila assembly belum dimuat, catat itu (artinya add-in Steel Connections dimuat malas) lalu coba `Assembly.LoadFrom` dari folder `SteelConnections`.

- [ ] **Step 3: Jawab Q1-Q12 dengan eksperimen di dalam `SubTransaction` + `RollBack`**

Tulis jawaban tiap Q sebagai satu baris "Q: … → A: … (bukti)" di `steel-spike.md`.

| Q | Pertanyaan | Mengunci keputusan apa |
| --- | --- | --- |
| Q1 | Cara membuat pelat: `FabricationTransaction` (ctor, `Commit`) + `Plate(Polyline3d, Vector3d)` (atau ctor lain) + `WriteToDb()`. Poligon persegi 300x200 mm di Z level. | `SteelApi.CreatePlate` |
| Q2 | Satuan internal Advance Steel: buat pelat 300 mm dengan angka `300` lalu bandingkan bbox Revit. | faktor konversi di `SteelApi` |
| Q3 | Cara mendapat `ElementId` Revit dari objek baru (mis. `SteelElementProperties.GetRevitId(doc, guid)` dengan guid dari handle) dan sebaliknya `FilerObject` dari `Element` (`GetFilerObjectFromReference`?). Kelas .NET dan `BuiltInCategory` elemen hasil. | `SteelApi.ToElementId`, `SteelApi.Filer` |
| Q4 | Pelat di bidang miring 30° dan tegak (XZ): diterima? Tebal ke arah normal yang diberikan? Peran `Portioning`/justifikasi (nilai untuk bawah/tengah/atas). | `SteelApi.CreatePlate`, `Justification` |
| Q5 | Update di tempat: `SetPolygonContour`, ubah `Thickness`, ubah `Portioning`; ElementId sama? Geometri ikut setelah `doc.Regenerate()`? | `SteelPlateFactory.TryUpdate` |
| Q6 | Elemen hasil menerima `SetEntity` (Extensible Storage) dan `Pinned = true`; pelat yang di-pin masih bisa diubah lewat API? | tracking RIR + `SteelSource` |
| Q7 | Bolt 1 buah di titik: kelas mana (`InfinitMidScrewBoltPattern`/`FinitRectScrewBoltPattern` 1x1/`CircleScrewBoltPattern`), arah sumbu, `Connect(FilerObject[], …)` ke 2 pelat bertumpuk, set diameter/standard/grade. Lubang otomatis muncul di kedua pelat? | `SteelApi.CreateBolt` |
| Q8 | Anchor: kelas + ctor (`AnchorPattern`), set panjang dan diameter, sambung ke 1 pelat. | `SteelApi.CreateAnchor` |
| Q9 | Hole tanpa baut: kelas + ctor. Apakah hasilnya **elemen Revit sendiri** (punya ElementId) atau hanya fitur pelat? | desain `AddSteelHoles` (lihat gerbang) |
| Q10 | Shear stud: kelas (`Connector`/`StudShearConnector`?), set panjang/diameter, sambung ke pelat; dan ke balok struktural Revit (pakai `AddFabricationInformationForRevitElements` dulu bila perlu). | host yang diizinkan `AddShearStuds` |
| Q11 | Rollback: setelah `SubTransaction.RollBack()`, apakah pelat/baut hilang dari Revit **dan** dari DB Advance Steel (cek ulang lewat `GetFilerObjectByHandle` dengan handle lama, dan jumlah elemen kategori baja)? | cara uji langsung bebas sisa |
| Q12 | Hapus elemen pelat dengan `doc.Delete(id)`: baut/anchor/stud yang terhubung ikut terhapus, tetap ada, atau jadi tidak valid? Pindah `SetPolygonContour` sehingga titik baut di luar pelat: apa yang terjadi? | Review Focus 1-2, pelepasan pendamping |

- [ ] **Step 4: Tulis bagian `### Steel fabrication elements` di `PRINSIP-RIR.md`**

Satu butir per temuan Q1-Q12, gaya sama dengan sub-bagian `### Railing` (fakta + angka bukti + tag `[U, Revit 2026]`). Sertakan tabel nama tipe/namespace/ctor yang terbukti dipakai.

- [ ] **Step 5: Commit**

```bash
git add tests/live/steel-spike.md docs/PRINSIP-RIR.md docs/superpowers/plans/2026-11-17-steel-plate-fasteners.md
git commit -m "docs: steel fabrication API spike"
```

- [ ] **Step 6: GERBANG — laporkan ke controller, berhenti**

Laporkan Q1-Q12 singkat. Controller memutuskan dengan tabel ini (dan bertanya ke user bila kolom kanan bilang begitu):

| Hasil spike | Akibat |
| --- | --- |
| Q1/Q3 gagal (tidak bisa membuat pelat atau tidak bisa mendapat ElementId) | **Stop seluruh plan**, tanya user. |
| Q6 gagal (Extensible Storage/pin ditolak) | Tracking RIR tidak bisa: **stop**, tanya user. |
| Q5 gagal (tidak bisa update di tempat) | Lanjut; `TryUpdate` selalu `false` dan Review Focus 1 berubah menjadi "baut dibuat ulang setelah pelat diganti". Catat di ledger. |
| Q9: hole bukan elemen Revit sendiri | Tanya user: (a) `AddSteelHoles` mengelola fitur lubang pada pelat host (output = host, tanda tangan lubang di `SteelSource` host), atau (b) drop Holes dari v1. |
| Q10: stud tidak bisa ke balok Revit | Lanjut dengan host pelat saja; deskripsi input menyebutnya. |
| Q11: rollback tidak membersihkan DB Advance Steel | Lanjut; semua uji langsung menghapus elemennya sendiri di blok `finally`, dan catat di Global Constraints ledger. |

Task 2 dan 3 (Core murni) boleh dikerjakan paralel dengan menunggu keputusan gerbang.

---

### Task 2: Core — `PlateOutline`

**Files:**
- Create: `src/DID.RirKit.Core/PlateOutline.cs`
- Test: `tests/DID.RirKit.Core.Tests/PlateOutlineTests.cs`

**Interfaces:**
- Consumes: `Vec3` (sudah ada: `+ - *`, `Dot`, `Cross`, `Length`, `Unit()`, `DistanceTo`).
- Produces:
  - `public sealed record PlateOutline(IReadOnlyList<Vec3> Points, Vec3 Normal)`: titik unik berurutan (tanpa titik penutup ganda, tanpa titik kolinear), `Normal` unit vector.
  - `public static PlateOutline PlateOutline.From(IReadOnlyList<Vec3> vertices, bool flip, double tolerance)`: `vertices` = titik sudut polyline tertutup (titik akhir boleh sama dengan titik awal). Melempar `ArgumentException` berpesan Inggris bila: < 3 titik unik, semua kolinear, tidak planar dalam `tolerance`, atau ada sisi lebih pendek dari `tolerance`.
  - `public static double PlateOutline.PlanarityDeviation(IReadOnlyList<Vec3> points, Vec3 normal)`: jarak maksimum titik ke bidang lewat titik pertama.

Aturan normal: normal Newell dari urutan titik (tangan kanan). Bila `normal.Z < -1e-9` dibalik (pelat di permukaan datar/miring tebal ke atas). Bila `|normal.Z| <= 1e-9` (pelat tegak) normal tangan-kanan dipertahankan. `flip` membalik hasil akhir. Urutan `Points` dibalik bersama normal sehingga tetap tangan-kanan terhadap `Normal`.

- [ ] **Step 1: Tulis uji yang gagal**

```csharp
[Fact] public void From_Square_ClosingPointDropped()  // 5 titik (titik akhir = awal) → Points.Count == 4
[Fact] public void From_CollinearMidpoint_Removed()   // persegi + titik tengah sisi → 4 titik
[Fact] public void Normal_FlatClockwise_PointsUp()     // persegi searah jarum jam di Z=0 → Normal == (0,0,1), Points dibalik jadi CCW
[Fact] public void Normal_Sloped30_PointsUpward()      // persegi di bidang miring 30° → Normal.Z == cos30 (±1e-9), > 0
[Fact] public void Normal_Vertical_KeepsRightHand()    // persegi di bidang XZ, urutan (0,0,0),(1,0,0),(1,0,1),(0,0,1) → Normal == (0,-1,0)
[Fact] public void Flip_ReversesNormal()               // kasus Normal_FlatClockwise_PointsUp dengan flip:true → Normal == (0,0,-1)
[Fact] public void From_NonPlanar_Throws()              // satu sudut naik 0.01, tolerance 0.001 → ArgumentException, pesan memuat "not planar"
[Fact] public void From_TwoPoints_Throws()              // pesan memuat "at least 3"
[Fact] public void From_AllCollinear_Throws()           // pesan memuat "collinear"
[Fact] public void From_ShortEdge_Throws()              // sisi 0.0005 < tolerance 0.001 → pesan memuat "shorter than"
[Fact] public void From_LShape_KeepsSixCorners()        // poligon L 6 sudut (non-konveks) → Points.Count == 6
```

- [ ] **Step 2: Jalankan, pastikan gagal**

Run: `dotnet test tests/DID.RirKit.Core.Tests --filter PlateOutlineTests`
Expected: FAIL (tipe `PlateOutline` belum ada).

- [ ] **Step 3: Implementasi `PlateOutline` di `src/DID.RirKit.Core/PlateOutline.cs`**

Urutan: buang titik penutup ganda → buang titik berurutan yang berjarak ≤ `tolerance` (lalu cek sisi pendek pada sisa) → normal Newell → buang titik kolinear (jarak titik ke garis tetangga ≤ `tolerance`) → cek planaritas → terapkan aturan normal + `flip`.

- [ ] **Step 4: Jalankan semua uji Core**

Run: `dotnet test tests/DID.RirKit.Core.Tests`
Expected: PASS semua (66 lama + 11 baru).

- [ ] **Step 5: Commit**

```bash
git add src/DID.RirKit.Core/PlateOutline.cs tests/DID.RirKit.Core.Tests/PlateOutlineTests.cs
git commit -m "feat(core): plate outline validation and normal rule"
```

---

### Task 3: Core — `FastenerFrame`

**Files:**
- Create: `src/DID.RirKit.Core/FastenerFrame.cs`
- Test: `tests/DID.RirKit.Core.Tests/FastenerFrameTests.cs`

**Interfaces:**
- Consumes: `PlateOutline` (Task 2), `Vec3`.
- Produces:
  - `public readonly record struct FastenerFrame(Vec3 Origin, Vec3 XAxis, Vec3 YAxis, Vec3 Axis)`: sistem koordinat ortonormal, `Axis = XAxis × YAxis`.
  - `public static FastenerFrame FastenerFrame.At(Vec3 point, Vec3 axis)`: `XAxis` = proyeksi sumbu X dunia ke bidang tegak lurus `axis`; bila `axis` sejajar X dunia (|dot| > 1 − 1e-9) pakai sumbu Y dunia. Deterministik.
  - `public static Vec3 FastenerFrame.ProjectToPlane(Vec3 point, Vec3 planeOrigin, Vec3 planeNormal)`.
  - `public static bool FastenerFrame.IsInside(PlateOutline outline, Vec3 point, double tolerance)`: titik (sudah diproyeksikan) di dalam poligon atau di tepinya dalam `tolerance`. Ray-casting pada koordinat 2D bidang pelat (pakai `At(outline.Points[0], outline.Normal)` sebagai basis 2D).

- [ ] **Step 1: Tulis uji yang gagal**

```csharp
[Fact] public void At_AxisZ_XAxisIsWorldX()        // At(p,(0,0,1)) → XAxis==(1,0,0), YAxis==(0,1,0), Axis==(0,0,1)
[Fact] public void At_AxisX_FallsBackToWorldY()     // At(p,(1,0,0)) → XAxis==(0,1,0), Axis==(1,0,0)
[Fact] public void At_Sloped_IsOrthonormal()         // axis (0,-0.5,0.866) → |X|=|Y|=1, X·Y=0, X×Y==Axis
[Fact] public void ProjectToPlane_DropsNormalComponent() // (1,2,5) ke bidang Z=0 → (1,2,0)
[Fact] public void Inside_CenterOfSquare_True()
[Fact] public void Inside_OnEdge_True()               // titik di sisi, tolerance 1e-6
[Fact] public void Inside_OutsideLNotch_False()       // titik di "takik" poligon L → false
[Fact] public void Inside_SlopedPlate_True()          // persegi di bidang miring 30°, titik tengahnya → true
```

- [ ] **Step 2: Run `dotnet test tests/DID.RirKit.Core.Tests --filter FastenerFrameTests`** — Expected: FAIL.
- [ ] **Step 3: Implementasi di `src/DID.RirKit.Core/FastenerFrame.cs`.**
- [ ] **Step 4: Run `dotnet test tests/DID.RirKit.Core.Tests`** — Expected: PASS semua.
- [ ] **Step 5: Commit** `feat(core): fastener frame and point-in-plate test`

---

### Task 4: Revit — `SteelApi` + `SteelPlateFactory` + `SteelSource`

Kerjakan **setelah** gerbang Task 1. Semua nama tipe Advance Steel diambil dari `tests/live/steel-spike.md`, bukan dari ingatan.

**Files:**
- Modify: `src/DID.RirKit.Revit/DID.RirKit.Revit.csproj`, `tests/DID.RirKit.LiveTests/DID.RirKit.LiveTests.csproj` (referensi DLL baja yang dipakai spike, `Private=false`)
- Create: `src/DID.RirKit.Revit/SteelApi.cs`, `src/DID.RirKit.Revit/SteelPlateFactory.cs`, `src/DID.RirKit.Revit/SteelSource.cs`
- Test: `tests/DID.RirKit.LiveTests/SteelPlateTests.cs`

**Interfaces:**
- Consumes: `PlateOutline`, `Vec3` (Core); temuan Q1-Q6, Q11.
- Produces (semua panjang feet, koordinat model Revit):
  - `public enum PlateJustification { Bottom = 0, Center = 1, Top = 2 }`: posisi bidang boundary terhadap tebal; `Bottom` = boundary di muka bawah, tebal ke arah `+Normal`.
  - `public sealed record SteelPlateSpec(IReadOnlyList<XYZ> Points, XYZ Normal, double Thickness, PlateJustification Justification, string? Material, string Signature)`
  - `internal static class SteelApi` — `ElementId CreatePlate(Document doc, SteelPlateSpec spec)`, `bool TryUpdatePlate(Document doc, Element plate, SteelPlateSpec spec)`, `object Filer(Document doc, Element element)` (FilerObject, bertipe `object` agar tipe Advance Steel tidak bocor), konstanta konversi feet↔satuan AS.
  - `public static class SteelPlateFactory` — `string? Validate(Document doc, SteelPlateSpec spec)` (null = valid; cek tebal > `ShortCurveTolerance`, sisi > `ShortCurveTolerance`, material ada bila diisi), `Element Create(Document doc, SteelPlateSpec spec)` (buat + tulis `SteelSource`), `bool TryUpdate(Document doc, Element old, SteelPlateSpec spec)` (true = diperbarui di tempat atau tanda tangan sama; false = pemanggil harus membuat baru), `static bool IsSteelPlate(Element e)` (dari kategori temuan Q3).
  - `public static class SteelSource` — `Write(Element e, string signature)`, `bool TryRead(Element e, out string signature)` (salin pola `RailingSource`, schema/GUID dari Global Constraints).

- [ ] **Step 1: Tambah referensi DLL dan pastikan build**

Run: `dotnet build DID.RirKit.sln -c Debug`
Expected: build sukses, 0 error; folder `bin` GH tidak berisi `AS*.dll` atau `Autodesk.SteelConnectionsDB.dll`.

- [ ] **Step 2: Tulis uji langsung yang gagal di `SteelPlateTests.cs`** (pola `[LiveTest] public static void X(Document doc)` seperti `SlopedRailingTests`)

```
Plate_Flat_BboxMatches          // persegi 300x200 di level, tebal 10 mm, Bottom → bbox 300x200x10 mm (±0.5), Min.Z = level
Plate_Thickness_Exact           // tebal 12 mm → bbox Z span 12 (±0.5)
Plate_Justification_Center      // Center → Min.Z = level − 5, Max.Z = level + 5
Plate_Sloped30_FollowsPlane     // persegi 400 di bidang miring 30° → bbox Z span ≈ 400·sin30 + 10·cos30 (±0.5)
Plate_Vertical_ThicknessAlongNormal // persegi di bidang XZ, normal (0,-1,0) → bbox Y span 10, Max.Y = 0 (±0.5)
Plate_LShape_Created            // poligon L 6 sudut → elemen dibuat, kategori sesuai Q3
Plate_Update_SameSignature_Unchanged // TryUpdate dengan spec identik → true, ElementId sama
Plate_Update_Contour_KeepsId    // geser satu sudut 50 mm → true, ElementId sama, bbox berubah 50 (±0.5) [bila Q5 gagal: ganti jadi assert TryUpdate == false]
Plate_Update_Thickness_KeepsId  // 10 → 20 mm → ElementId sama, Z span 20 [idem]
Plate_Source_RoundTrip          // SteelSource.Write lalu TryRead → signature sama
```

Bila Q11 bilang rollback tidak membersihkan DB Advance Steel, tiap uji menghapus elemen buatannya di `finally`.

- [ ] **Step 3: Jalankan, pastikan gagal**

Run: `powershell -File tools/live-test.ps1 -Filter Plate_` lalu tempel potongan ke `mcp__revit__send_code_to_revit`.
Expected: gagal kompilasi/`NotImplemented` (tipe belum ada).

- [ ] **Step 4: Implementasi `SteelApi`, `SteelSource`, `SteelPlateFactory`**

`SteelApi.CreatePlate`: konversi titik feet → satuan AS, hitung bidang boundary efektif dari `Justification` (geser `−Normal·Thickness/2` untuk `Center`, `−Normal·Thickness` untuk `Top`, **atau** pakai `Portioning` bila Q4 membuktikan setara), buat pelat sesuai Q1, ambil `ElementId` sesuai Q3. `TryUpdatePlate` memakai jalur Q5; kembalikan `false` bila Q5 gagal.

- [ ] **Step 5: Jalankan uji langsung `-Filter Plate_`**

Expected: semua `PASS`, dan setelah selesai jumlah elemen kategori pelat baja di dokumen sama dengan sebelum uji (cetak hitungan sebelum/sesudah).

- [ ] **Step 6: Jalankan uji Core + build penuh** — `dotnet test tests/DID.RirKit.Core.Tests` PASS, `dotnet build DID.RirKit.sln` 0 error.

- [ ] **Step 7: Commit** `feat(revit): steel plate factory over the steel fabrication API`

---

### Task 5: Revit — `FastenerFactory` (bolt, anchor, hole, shear stud)

**Files:**
- Modify: `src/DID.RirKit.Revit/SteelApi.cs`
- Create: `src/DID.RirKit.Revit/FastenerFactory.cs`
- Test: `tests/DID.RirKit.LiveTests/FastenerTests.cs`

**Interfaces:**
- Consumes: `SteelApi`, `SteelSource`, `SteelPlateFactory` (Task 4); `FastenerFrame` (Task 3); temuan Q7-Q12.
- Produces:
  - `public enum FastenerKind { Bolt, Anchor, Hole, ShearStud }`
  - `public sealed record FastenerSpec(FastenerKind Kind, IReadOnlyList<ElementId> Hosts, XYZ Point, XYZ Axis, double Diameter, double Length, string? Standard, string? Grade)`: `Hosts` = elemen yang disambung (≥1; hanya `Bolt` boleh >1); `Length` hanya untuk `Anchor` dan `ShearStud` (lainnya 0).
  - `public static class FastenerFactory`:
    - `string Signature(FastenerSpec spec, double quantum)` — memakai `RailSignature.Of` atas: kind, semua `Hosts` (nilai integer ElementId, urutan input), titik, sumbu, diameter, panjang, standard, grade.
    - `string? Validate(Document doc, FastenerSpec spec)` — null = valid; cek: jumlah host sesuai kind; tiap host ada dan (untuk pelat) `IsSteelPlate`, atau balok bila Q10 mengizinkan; diameter/panjang > 0; titik (diproyeksikan ke bidang pelat host pertama) berada di dalam pelat (`FastenerFrame.IsInside`), pesan memuat `"outside the plate"`.
    - `Element Create(Document doc, FastenerSpec spec, string signature)`
    - `bool IsUnchanged(Element old, string signature)` — `SteelSource.TryRead` sama dengan `signature` dan elemen masih valid.
  - `SteelApi`: `ElementId CreateBolt/CreateAnchor/CreateHole/CreateShearStud(Document, FastenerSpec)` sesuai Q7-Q10, semua memakai `FastenerFrame.At(point, axis)` untuk sistem koordinat pola.

Pengencang tidak diperbarui di tempat: tanda tangan beda → elemen baru (pemanggil GH memakai `ReplaceElement`). Ini sengaja (YAGNI); pengencang murah dibuat ulang.

Bila gerbang Task 1 memilih opsi (a) untuk Holes, `CreateHole` menambah fitur ke pelat host dan `Create` mengembalikan **host**; tanda tangan disimpan sebagai daftar di `SteelSource` host dengan prefiks `holes:`. Bila opsi (b), `FastenerKind.Hole` dan semua yang terkait Hole di plan ini dihapus.

- [ ] **Step 1: Tulis uji langsung yang gagal di `FastenerTests.cs`**

```
Bolt_TwoPlates_HolesBoth         // 2 pelat 10 mm bertumpuk, bolt M16 di tengah → elemen kategori baut ada; kedua pelat punya lubang (volume pelat berkurang ≈ π·8²·10 mm³ masing-masing, ±5%)
Bolt_Diameter_Exact              // diameter terbaca balik (parameter/AS) == 16 mm (±0.5)
Bolt_SurvivesPlateUpdate         // SteelPlateFactory.TryUpdate geser sudut jauh dari baut → baut masih valid, ElementId sama [lewati bila Q5 gagal]
Anchor_Length_Exact              // anchor Ø20 panjang 300 → bbox sepanjang sumbu ≈ 300 (±1)
Hole_NoBolt_VolumeReduced        // hole Ø18 → volume pelat berkurang, tidak ada elemen baut baru
Stud_OnPlate_Created             // stud Ø19 panjang 100 → bbox sepanjang normal ≈ 100 (±1)
Stud_OnBeam_Created              // hanya bila Q10 = bisa; bila tidak, uji ini memastikan Validate menolak balok dengan pesan "steel plate"
Fastener_PointOutside_Throws     // titik 50 mm di luar pelat → Validate memuat "outside the plate"
Fastener_BoltNeedsHost_Throws    // Hosts kosong → Validate tidak null
Signature_IncludesHostIds        // spec sama kecuali Hosts[0] berbeda → Signature berbeda
Signature_Same_Unchanged         // Create lalu IsUnchanged(sig sama) == true
```

- [ ] **Step 2: Jalankan `-Filter` per uji, pastikan gagal.**
- [ ] **Step 3: Implementasi `SteelApi.Create*` dan `FastenerFactory`.**
- [ ] **Step 4: Jalankan semua uji langsung baja** — `tools/live-test.ps1 -Filter Plate_` lalu `-Filter Bolt_`, `Anchor_`, `Hole_`, `Stud_`, `Fastener_`, `Signature_`. Expected: semua PASS, hitungan elemen kategori baja sebelum = sesudah.
- [ ] **Step 5: Regresi** — `tools/live-test.ps1` tanpa filter (semua uji lama + baru). Expected: semua PASS.
- [ ] **Step 6: Commit** `feat(revit): bolts, anchors, holes and shear studs`

---

### Task 6: GH — `AddSteelPlate`

**Files:**
- Create: `src/DID.RirKit.GH/Components/AddSteelPlate.cs`
- Modify: `src/DID.RirKit.GH/Support/Icons.cs` + ikon `SteelPlate` lewat `tools/make-icons.ps1` (ikuti cara ikon `SlopedRailing` dibuat)

**Interfaces:**
- Consumes: `PlateOutline.From` (Core), `SteelPlateSpec`, `SteelPlateFactory` (Task 4), `Tolerances` dan `Conversions` (sudah ada di `Support/`), `RailSignature.Of`.
- Produces: komponen `AddSteelPlate : ElementTrackerComponent` (nama/GUID dari Global Constraints).

Input (urutan dan relevansi tetap):

| Nama | Tipe param | Akses | Relevansi | Catatan |
| --- | --- | --- | --- | --- |
| Document | `Parameters.Document` | item | Occasional | kosong = dokumen aktif |
| Boundary | `Param_Curve` | item | Binding | harus tertutup; `TryGetPolyline` wajib berhasil, selain itu error `"Boundary must be a closed curve made of straight segments. Use Curve To Polyline or Explode/Join."` |
| Thickness | `Param_Number` | item | Primary | satuan model; kosong = 10 mm (dikonversi ke satuan model) |
| Justification | `Param_Integer` | item | Primary | 0 Bottom / 1 Center / 2 Top, kosong = 0; tambahkan `AddNamedValue` |
| Flip | `Param_Boolean` | item | Occasional | kosong = false |
| Material | `Param_String` | item | Occasional | kosong = default Advance Steel |

Output: `Plate` (`RirParams.GraphicalElement`, tracking; pola sama dengan output `Railing` di `AddSlopedRailing.cs`).

Alur `TrySolveInstance`: baca input → `PlateOutline.From(titik dalam feet lewat GeometryEncoder, flip, VertexTolerance)` (tangkap `ArgumentException` → `RuntimeException` dengan pesan yang sama) → `SteelPlateSpec` + signature (`RailSignature.Of` atas titik, normal, tebal, justifikasi, material; quantum `VertexTolerance`) → `ReconstructElement<Element>(doc, "Plate", old => …)`: bila `old` valid dan `SteelPlateFactory.TryUpdate` true → kembalikan `old`; bila tidak → `Create` lalu `ReplaceElement`. Pesan komponen: `"{n} plates · t={tebal} {satuan model}"`.

- [ ] **Step 1: Implementasi komponen + ikon.**
- [ ] **Step 2: Build** — `dotnet build DID.RirKit.sln -c Release`, 0 error, 0 warning baru.
- [ ] **Step 3: Cek nama terkompilasi** — `grep -a -c "DID Steel Plate RIR" src/DID.RirKit.GH/bin/Release/net8.0-windows/DID.RirKit.gha` → ≥ 1. Uji perilaku komponen ada di Task 8.
- [ ] **Step 4: Commit** `feat(gh): DID Steel Plate RIR component`

---

### Task 7: GH — empat komponen pengencang

**Files:**
- Create: `src/DID.RirKit.GH/Components/AddSteelFastenerBase.cs`, `AddSteelBolts.cs`, `AddSteelAnchors.cs`, `AddSteelHoles.cs`, `AddShearStuds.cs`
- Modify: `src/DID.RirKit.GH/Support/Icons.cs` + ikon `SteelBolts`, `SteelAnchors`, `SteelHoles`, `ShearStuds`

**Interfaces:**
- Consumes: `FastenerKind`, `FastenerSpec`, `FastenerFactory` (Task 5); `FastenerFrame` (Task 3).
- Produces: `public abstract class AddSteelFastenerBase : ElementTrackerComponent` dengan `protected abstract FastenerKind Kind { get; }`, `protected virtual bool UsesLength => false`, `protected virtual bool AllowsManyHosts => false`; keempat turunan hanya mengisi nama/GUID/ikon/`Kind`/flag dan default diameter-panjang.

Input bersama (nama tetap):

| Nama | Tipe param | Akses | Relevansi | Catatan |
| --- | --- | --- | --- | --- |
| Document | `Parameters.Document` | item | Occasional | |
| Host | `RirParams.GraphicalElement` | **list** untuk Bolts (`Connect`), **item** untuk lainnya | Binding | Bolts menamai input ini `Connect` |
| Point | `Param_Point` | item | Binding | diproyeksikan ke bidang pelat host pertama |
| Direction | `Param_Vector` | item | Occasional | kosong = normal pelat host pertama |
| Diameter | `Param_Number` | item | Primary | default: Bolt 16 mm, Anchor 20 mm, Hole 18 mm, Stud 19 mm |
| Length | `Param_Number` | item | Primary | hanya Anchors (default 300 mm) dan Shear Studs (default 100 mm) |
| Standard | `Param_String` | item | Occasional | hanya Bolts/Anchors; kosong = default Advance Steel |
| Grade | `Param_String` | item | Occasional | hanya Bolts/Anchors |

Output: satu, nama sesuai jenis (`Bolt`, `Anchor`, `Hole`, `Stud`), tracking.

Alur: satu iterasi = satu titik → `FastenerSpec` → `Validate` (pesan → `RuntimeException`) → `Signature` → `ReconstructElement`: `old` valid dan `IsUnchanged` → kembalikan `old`; selain itu `Create` + `ReplaceElement`. Normal pelat host dibaca lewat `SteelApi`/`SteelPlateFactory` (tambahkan `public static XYZ SteelPlateFactory.NormalOf(Document, Element)` di Task 7 bila Task 5 belum menyediakannya; uji langsungnya `Plate_NormalOf_MatchesSpec`).

- [ ] **Step 1: Implementasi basis + 4 komponen + ikon.**
- [ ] **Step 2: Bila `NormalOf` ditambahkan: tulis `Plate_NormalOf_MatchesSpec`, jalankan `-Filter Plate_NormalOf`, PASS.**
- [ ] **Step 3: Build Release** — 0 error.
- [ ] **Step 4: Commit** `feat(gh): bolts, anchors, holes and shear studs components`

---

### Task 8: Uji Grasshopper ujung-ke-ujung (GERBANG USER)

**Files:**
- Create: `tests/live/gh-steel-e2e.md` (langkah + hasil, format sama dengan `tests/live/gh-e2e.md`)
- Create: `samples/steel-plate-sample.py` (skrip Rhino MCP yang membangun definisi uji di GH_Document terpisah, pola `samples/make-sample-network.py`)

- [ ] **Step 1: GERBANG** — minta user: tutup Revit tanpa simpan → jalankan `powershell -ExecutionPolicy Bypass -File deploy.ps1` di worktree → buka Revit + `Project1` + RIR + Grasshopper dari tab Rhinoceros. Tunggu konfirmasi.
- [ ] **Step 2: Bangun definisi uji** di GH_Document **terpisah** (PRINSIP 8.3): pelat miring 30° 400x300 (L-shape juga), pelat datar kedua di bawahnya, 4 baut di sudut-dalam, 1 anchor, 1 hole, 3 stud. Solve lewat `EnqueueIdlingAction` (lihat `gh-e2e.md`).
- [ ] **Step 3: Jalankan skenario** dan catat ElementId sebelum/sesudah:
  - (a) Recompute tanpa perubahan → **tidak ada** ElementId berubah.
  - (b) Tebal 10 → 20 → ElementId pelat sama (atau baru bila Q5 gagal, sesuai ledger); baut tetap terhubung, lubang ikut.
  - (c) Geser satu titik baut → hanya baut itu yang ElementId-nya baru.
  - (d) Ganti boundary sehingga pelat dibuat ulang (ubah jumlah sudut bila Q5 hanya mendukung topologi sama) → baut ke pelat itu dibuat ulang ke host baru, tidak ada baut yatim.
  - (e) Titik baut di luar pelat → item itu error berpesan `outside the plate`, item lain tetap jadi (Error Mode Skip).
  - (f) Putus kabel Boundary → pelat terhapus; komponen hilir error/kosong tanpa crash; sambung lagi → semuanya kembali.
  - (g) Unpin satu baut di Revit → solve tidak mengubahnya, peringatan muncul.
  - (h) Hapus satu stud manual di Revit → solve membuatnya lagi.
- [ ] **Step 4: Bersihkan** — kosongkan semua elemen uji (hitungan kategori baja kembali ke awal), tutup GH_Document uji tanpa simpan.
- [ ] **Step 5: Perbaiki temuan** (tiap perbaikan: uji langsung yang mematoknya + commit sendiri), deploy ulang lewat gerbang Step 1 bila `.gha` berubah, ulang skenario yang gagal.
- [ ] **Step 6: Commit** `test: live grasshopper run of steel components`

---

### Task 9: Dokumen, review akhir, merge

**Files:**
- Modify: `README.md` (baris tabel komponen + bagian per komponen, gaya sama dengan `DID Sloped Railing RIR`), `docs/PRINSIP-RIR.md` (bagian 10 *Findings*: tiap asumsi plan ini yang ternyata salah, dengan bukti commit), `THIRD-PARTY-NOTICES.md` (hanya bila ada kode pihak ketiga; API Autodesk tidak disalin)

- [ ] **Step 1: Tulis dokumen.**
- [ ] **Step 2: Verifikasi** — `dotnet test tests/DID.RirKit.Core.Tests` PASS; `dotnet build DID.RirKit.sln -c Release` 0 error; semua tautan silang di README menunjuk file yang ada (`grep -o "docs/[^)]*" README.md` lalu cek `ls`).
- [ ] **Step 3: Commit** `docs: steel plate and fastener components`
- [ ] **Step 4: Review akhir seluruh branch** (superpowers:requesting-code-review), perbaiki temuan penting.
- [ ] **Step 5: Tanya user** izin merge `feat/steel-plate` → `main` dan push ke `didink87/did-rir-kit` (private). Jangan lakukan tanpa izin.
