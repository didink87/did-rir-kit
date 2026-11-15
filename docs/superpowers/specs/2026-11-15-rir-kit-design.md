# DID RIR Kit — Dokumen Desain

Tanggal: 2026-11-15 · Status: menunggu review user

Plugin Grasshopper untuk Rhino.Inside.Revit (RIR) yang menambahkan lima komponen:
**Add Floor (Sloped)**, **Add Pipe**, **Split Pipe Curves**, **Add Pipe Connection**, **Add Cap Open Ends**.
Perilakunya mengikuti dua video demo di `D:\Library\AI\Plugin Rhino\RHINO INSIDE UPDATE 2.1`, dengan perbaikan pada titik lemah yang terbukti.

---

## 1. Apa yang ada di video

### Video 1 — "Pipe Networks from Rhino" (53 detik)

Alur kerja yang diperagakan:

1. Kurva digambar di Rhino pada layer `MEP::Pipes`. Tiap kurva membawa **User Text**: `System Type = Domestic Cold Water`, `Pipe Type = Standard`, `Diameter = 50`.
2. `Query Model Objects` (filter Layer) → `User Text` (Keys: System Type, Pipe Type, Diameter) → `List Item` (i, +1, +2). Satu cabang data per kurva.
3. Nama dari User Text dicocokkan ke tipe Revit lewat `Query Types` (kategori *Piping Systems* dan *Pipes*).
4. `Split Pipe Curves` (Curves → Curves) memecah kurva di titik percabangan.
5. **Add Pipe** — input `Curve`, `System Type`, `Pipe Type`, `Diameter`; output `Pipe`. Hasil: 51 pipa.
6. **Add Pipe Connection** — input `Pipes`; output `Connections`, `Details`; pesan di bawah komponen: `Elbow 8, Tee 19`. Hasil: tee, elbow, reducer.
7. Ringkasan akhir: 5 sistem, 51 pipa, 51 fitting. Disebut juga `Add Cap Open Ends` serta duct, conduit, dan flexible connection (di luar cakupan dokumen ini).

### Video 2 — "Add Floor (Sloped)" (82 detik)

| Input | Keterangan di video |
| --- | --- |
| Boundary | Profil batas lantai; hanya menerima kurva tertutup |
| Type | Tipe lantai |
| Level | Level dasar lantai |
| Structural | Lantai struktural atau tidak |
| Slope Arrow | Arah kemiringan pada denah; berawal di titik ketinggian lantai dan menunjuk ke arah naik |
| Slope | Sudut kemiringan sepanjang slope arrow |
| Document (tersembunyi) | Muncul lewat klik kanan → *Show all parameters*; menambah lantai ke dokumen Revit tertentu |

Output: `Floor`. Perilaku tambahan: tanpa Slope Arrow dan Slope, **boundary yang miring** tetap menghasilkan lantai miring. Menu *Hide unused parameters* menyembunyikan input yang tidak tersambung.

---

## 2. Hasil reverse-engineering

Sumber bukti: assembly terpasang (REA, evidence `ev_e23c49cb…658c`, SHA-256 `09f851ae…3caf`), source RIR pada commit build terpasang, source RIR upstream terbaru, dan uji langsung di Revit 2026 lewat MCP (semua di-rollback).

### 2.1 Lingkungan terpasang (diamati)

- Revit 2026 (`26.3.0.37`), dokumen uji `Project1`, satuan panjang cm.
- Rhino 8.24 berjalan di dalam proses Revit, .NET 8.0.33, satuan dokumen Rhino cm.
- RIR `1.35.9540`, commit `8d2191f5`. Tidak ada komponen bernama Add Floor (Sloped), Add Pipe, Add Pipe Connection, Split Pipe Curves, atau Add Cap Open Ends.
- `Project1` punya 12 pipe type (semua dengan aturan elbow, junction, transition, cap; junction = Tee), 19 piping system type, 131 simbol fitting, 95 floor type, 1 level.

### 2.2 Add Floor (Sloped) adalah komponen resmi RIR 1.37

- Issue GitHub #1129 "Add Slope Arrow option to Create Floor/Roof/Ceiling components" ditutup 2026-10-02 dengan komentar "Fixed on v1.37".
- Upstream `1.x` memuat `src/RhinoInside.Revit.GH/Components/Element/Floor/AddSlopedFloor.cs` (ditambahkan 2026-09-27, `[ComponentVersion(introduced: "1.37")]`, GUID `FD260BDC-9F29-4410-8783-EC68A0500495`), lisensi MIT. Teks deskripsi input di video identik dengan source ini.
- Tag rilis tertinggi yang terlihat adalah `v1.36`; 1.37 belum tentu tersedia sebagai rilis stabil.

Cara kerja resmi (dibaca dari source):

1. Tiap loop boundary harus tertutup, planar, tidak vertikal, dan semua loop sebidang. Jika tidak: error "Boundary loop curves should be a set of valid non-vertical coplanar and closed curves."
2. Slope Arrow yang diberikan dipakai apa adanya; jika kosong, arrow dihitung dari boundary (`Across`): dari titik terendah boundary menuju arah naik bidangnya.
3. Slope (rise/run) = `tan(sudut)` bila Slope diisi; jika tidak, dihitung dari selisih Z ujung-ujung arrow dibagi panjang horizontalnya.
4. Boundary diproyeksikan ke bidang horizontal, lalu `Floor.Create(doc, loops, typeId, levelId, structural, slopeArrow, slope)`.
5. Offset dari level = Z pangkal arrow (atau Z terendah boundary) dikurangi elevasi level.
6. Pembaruan (reuse) hanya mungkin bila sketch lantai sudah punya slope arrow; arrow digeser dengan `SetGeometryCurve`, lalu parameter `SPECIFY_SLOPE_OR_OFFSET = 1` dan `ROOF_SLOPE = slope`. Lantai yang dibuat tanpa arrow harus dibuat ulang.
7. Setelah dibuat: `Regenerate`, lalu `SpanDirectionAngle` disetel searah arrow.

### 2.3 Komponen pipa adalah komponen komunitas tertutup

RIR 1.35 maupun upstream tidak punya komponen pipa; hanya ada tipe data `MEPCurve` dan `MEPSystem`. Komponen di video dibagikan lewat komunitas Skool. Kita membangunnya **clean-room**: hanya dari perilaku yang terlihat di video dan Revit API publik. Teks deskripsi, ikon, dan kode ditulis sendiri.

### 2.4 Revit API yang dibutuhkan (diuji langsung di Revit 2026)

| Kebutuhan | API | Hasil uji |
| --- | --- | --- |
| Buat pipa | `Pipe.Create(doc, systemTypeId, pipeTypeId, levelId, start, end)` + `RBS_PIPE_DIAMETER_PARAM` | OK |
| Elbow | `doc.Create.NewElbowFitting(c1, c2)` | OK; kedua pipa 3048 mm terpangkas jadi 2966 mm |
| Tee | `doc.Create.NewTeeFitting(main1, main2, branch)` | OK; main harus sudah terpecah di titik cabang |
| Reducer | otomatis saat tee/elbow beda diameter | OK; 2 fitting tercipta |
| Transition | `doc.Create.NewTransitionFitting(c1, c2)` | OK |
| Cross / Union | `NewCrossFitting`, `NewUnionFitting` | tersedia, belum diuji |
| Cap | `PlumbingUtils.PlaceCapOnOpenEnds` | tersedia, belum diuji |
| Lantai miring | `Floor.Create(doc, profile, typeId, levelId, isStructural, slopeArrow, slope)` | overload tersedia |

Fakta turunan yang memengaruhi desain: **fitting memangkas pipa**. Setelah tersambung, kurva pipa di Revit tidak lagi sama dengan kurva masukan dari Rhino.

### 2.5 Arsitektur RIR yang bisa dan tidak bisa dipakai plugin pihak ketiga

Bisa (public/protected): `ElementTrackerComponent`, `ZuiComponent`, `ParamDefinition`, `ParamRelevance`, `ReconstructElement<T>`, `Params.ReadTrackedElement/WriteTrackedElement`, `Parameters.Document/Floor/Level/HostObjectType/ElementType/FamilyInstance/HostObject`, `Parameters.Document.TryGetDocumentOrCurrent`, `Parameters.ElementType.GetDataOrDefault`, `Parameters.Level.GetDataOrDefault`, `GeometryEncoder` (`ToXYZ`, `ToLine`, `ToCurveLoop`), `ReplaceElement`, `Parameter.Update`, `Level.GetElevation`, `Types.Sketch.SlopeArrow`, `Revit.ModelUnits`.

Tidak bisa (internal): `Params.GetDataList/TryGetData` (pakai `DA.GetData` biasa), `Types.Sketch.SetProfile` (hanya lewat reflection), `GeometryTolerance`, `RuntimeArgumentException`, `IGH_TrackingParam`, `TrackingMode` (tidak bisa diubah dari luar).

Mewarisi `ElementTrackerComponent` otomatis memberi: transaksi berantai, menu *Error Mode* (Skip, Continue, Cancel, Pause), *Tracking Mode*, serta *Show all parameters* / *Hide unused parameters* seperti di video.

**Tracking bersifat posisional** (`ElementStream.cs:239-252`): setiap output yang ditulis menempati posisi urut; bila elemen yang ditulis berbeda dari elemen sebelumnya di posisi itu, elemen lama **dihapus**. Elemen sisa di akhir stream juga dihapus saat stream ditutup.

---

## 3. Kelemahan yang ditemukan dan perbaikannya

### 3.1 Bukti dari pengguna

Ukuran sampel kecil dan dinyatakan apa adanya: **6 thread forum McNeel dan 4 issue GitHub**. Komponen komunitas baru terbit September–Oktober 2026 dan belum punya ulasan publik yang bisa dikutip; karena itu bukti di bawah adalah tentang kebutuhan yang belum terpenuhi, bukan keluhan terhadap komponen komunitas itu sendiri.

| Tema | Kutipan (verbatim) | Sumber |
| --- | --- | --- |
| Tidak ada komponen MEP bawaan | "I don’t see any component for MEP." | [forum 158687/1](https://discourse.mcneel.com/t/duct-from-polylines-pts/158687/1) |
| Pengguna bukan programmer | "I have not found any MEP components for placing ducts." … "I am not familiar with Python or C#." | [forum 197799/1](https://discourse.mcneel.com/t/placing-revit-ducts-along-a-curve-using-rhino-inside-revit-rir/197799/1) |
| Pipa jadi tetapi tidak tersambung | "I see that those are not connected pieces. Could you help me with the fittings in between?" | [forum 158687/3](https://discourse.mcneel.com/t/duct-from-polylines-pts/158687/3) |
| Fitting tidak bisa dipicu dari skrip | "Did you maybe figure out how to active the fitting for the pipes?" | [forum 142370/6](https://discourse.mcneel.com/t/create-pipe-in-revit-from-two-points-problem/142370/6) |
| Lantai miring menyulitkan | "A sloped floor in revit is so painful to model" | [forum 135373/4](https://discourse.mcneel.com/t/revit-sloping-floor/135373/4) |
| Revit macet saat MEP + RIR | "It will just stop response, then crasked." | [GitHub #743](https://github.com/mcneel/rhino.inside-revit/issues/743) |
| Revit macet saat menyeret duct | judul issue: "Drag Edit on Duct work locks up Revit" | [GitHub #1363](https://github.com/mcneel/rhino.inside-revit/issues/1363) |
| Kurva lebih disukai daripada titik | "Using a single curve as input is way simpler than feeding in a bunch of points" | [forum 197799/7](https://discourse.mcneel.com/t/placing-revit-ducts-along-a-curve-using-rhino-inside-revit-rir/197799/7) |

### 3.2 Kelemahan teknis (analisis sendiri, bukan kutipan pengguna)

1. **Re-solve merusak sambungan.** Karena fitting memangkas pipa, menyetel ulang kurva pipa pada setiap solve akan menyeret atau memutus fitting. Tracking posisional memperparah: pergeseran urutan menghapus elemen.
2. **Pesan gagal Revit tidak menjelaskan sebab.** Pipe type tanpa aturan routing melempar exception generik.
3. **Diameter di luar tabel ukuran** segmen pipe type membuat fitting gagal tanpa petunjuk.
4. **Add Floor (Sloped) resmi**: Slope hanya menerima sudut, dan tidak menampilkan kemiringan yang sebenarnya dipakai. Pangkal arrow menentukan ketinggian lantai — arrow yang digambar di Z=0 akan menaruh lantai di Z=0; ini tidak jelas bagi pengguna.
5. **Plugin yang bergantung pada RIR memunculkan error muat** bila Grasshopper dibuka dari Rhino biasa.
6. **Akses**: komponen komunitas hanya tersedia lewat keanggotaan, tanpa source.

### 3.3 Rencana perbaikan

| # | Perbaikan | Ukuran | Bukti |
| --- | --- | --- | --- |
| P1 | Re-solve idempoten: pipa menyimpan kurva sumbernya (Extensible Storage); bila sumber tidak berubah, pipa dan fittingnya tidak disentuh | L | 3.2 no. 1 |
| P2 | Pemeriksaan awal routing preference; pesan menyebut aturan mana yang kosong pada pipe type mana | S | 3.2 no. 2, forum 142370/6 |
| P3 | Output `Details` per sambungan, termasuk alasan sambungan yang dilewati (celah, lebih dari 4 pipa, beda sistem) | M | forum 158687/3 |
| P4 | Peringatan bila diameter tidak ada di tabel ukuran, dengan ukuran terdekat | S | 3.2 no. 3 |
| P5 | Urutan sambungan stabil (diurutkan menurut koordinat) agar tracking posisional tidak menghapus fitting | M | 2.5 |
| P6 | Loader kecil: plugin hanya dimuat bila berjalan di dalam Revit dengan RIR | M | 3.2 no. 5 |
| P7 | Add Floor (Sloped): pesan komponen menampilkan kemiringan terpakai dalam derajat dan persen; komponen menyembunyikan diri bila RIR ≥ 1.37 sudah menyediakan versi resmi | S | 3.2 no. 4 |
| P8 | Source terbuka di repo user + dokumen prinsip RIR | S | 3.2 no. 6 |

Tidak dikerjakan sekarang (backlog): duct, conduit, cable tray, flex pipe; kemiringan pipa sanitasi; titik bentuk lantai (SlabShapeEditor); input "Slope %".

### 3.4 Posisi

Untuk pengguna RIR yang bukan programmer dan butuh jaringan pipa tersambung tanpa skrip, DID RIR Kit membuat pipa dan fitting dari kurva Rhino dan **tetap stabil saat definisi dihitung ulang**. Bukti: tema "pipa tidak tersambung" dan "tidak ada komponen MEP", 4 thread forum dan 1 issue.

---

## 4. Desain

### 4.1 Tiga lapis

```
DID.RirKit.Core   (net8.0, tanpa Rhino/Revit)   matematika slope, pemecah segmen, klasifikasi sambungan
DID.RirKit.Revit  (net8.0-windows, RevitAPI)    membuat/memperbarui lantai, pipa, fitting, cap
DID.RirKit.GH     (net8.0-windows, .gha)        komponen tipis di atas ElementTrackerComponent
DID.RirKit.Loader (net8.0-windows, .gha)        memuat DID.RirKit.gha hanya di dalam Revit+RIR
```

Alasan pemisahan: Core diuji dengan xUnit tanpa aplikasi apa pun. Lapis Revit tidak bergantung pada Grasshopper sehingga bisa dimuat ulang ke Revit yang sedang berjalan lewat `Assembly.Load(byte[])` dan diuji langsung melalui Revit MCP **tanpa restart Revit**. Lapis GH hanya membaca input dan memanggil lapis Revit.

### 4.2 Komponen

Semua di tab `RI Tools` (tab milik user yang sudah ada). Lantai di panel `Arsitektur`, pipa di panel `MEP`. Diputuskan user 2026-11-15, bersama dua keputusan lain: Add Floor (Sloped) di-port sekarang tanpa menunggu RIR 1.37, dan semua angka panjang mengikuti satuan model Rhino.

**Add Floor (Sloped)** — nickname `S-Floor`. Input dan perilaku sama dengan bagian 2.2. `Document` berelevansi Occasional (tersembunyi), lainnya Primary. Tambahan P7.

**Add Pipe** — nickname `Pipe`.

| Input | Tipe | Catatan |
| --- | --- | --- |
| Document | Document | tersembunyi |
| Curve | Curve, item | harus garis lurus; panjang ≥ toleransi kurva pendek Revit |
| System Type | ElementType | harus `PipingSystemType`; kosong → sistem pertama di dokumen dengan peringatan |
| Pipe Type | ElementType | harus `PipeType`; kosong → pipe type default dokumen |
| Diameter | Number | dalam satuan model Rhino (konvensi RIR); kosong → diameter bawaan Revit |
| Level | Level | tersembunyi; kosong → level terdekat di bawah titik terendah kurva |

Output: `Pipe`. Pembaruan mengikuti P1.

**Split Pipe Curves** — nickname `SplitPC`. Input `Curves` (list). Output `Curves` sebagai tree: satu cabang per kurva masukan, sehingga atribut per kurva (system, type, diameter) tetap berpasangan. Polyline dipecah per segmen; segmen dipecah di setiap titik tempat ujung kurva lain menyentuh bagian tengahnya. Persilangan tanpa ujung yang menyentuh **tidak** dipecah. Kurva lengkung ditolak dengan peringatan.

**Add Pipe Connection** — nickname `PipeConn`. Input `Pipes` (list). Output `Connections` (fitting) dan `Details` (satu teks per sambungan). Pesan komponen: ringkasan seperti `Elbow 8, Tee 19`.

| Ujung bertemu | Kondisi | Hasil |
| --- | --- | --- |
| 1 | — | OpenEnd (tidak ada fitting) |
| 2 | segaris, diameter sama | Union |
| 2 | segaris, diameter beda | Transition |
| 2 | bersudut | Elbow |
| 3 | dua segaris + satu cabang | Tee (pasangan segaris jadi main) |
| 4 | dua pasang segaris | Cross |
| lainnya | — | Unsupported, dijelaskan di Details |

Ujung dari sistem pipa berbeda yang berimpit tidak disambung. Urutan sambungan mengikuti P5.

**Add Cap Open Ends** — nickname `PipeCap`. Input `Pipes` (list). Output `Caps`. Memakai `PlumbingUtils.PlaceCapOnOpenEnds` per pipa.

### 4.3 Aturan siklus hidup (P1 + P5)

- Add Pipe menyimpan titik awal dan akhir kurva sumber pada pipa (skema Extensible Storage `DID_RirKit_PipeSource`).
- Saat solve ulang: bila sumber, pipe type, system type, dan diameter sama → pipa tidak disentuh sama sekali.
- Bila berubah: semua fitting yang tersambung langsung ke pipa itu dihapus dulu, lalu kurva disetel dan sumber baru disimpan. Add Pipe Connection di hilir membuat ulang fitting yang hilang.
- Add Pipe Connection, pada posisi ke-i: bila elemen sebelumnya masih valid dan menyambungkan persis ujung-ujung sambungan ke-i → dipertahankan. Bila ujung-ujung itu sudah tersambung ke fitting lain → fitting itu dihapus dulu, baru dibuat yang baru.

### 4.4 Pengujian

1. **Core**: xUnit.
2. **Lapis Revit**: uji langsung lewat Revit MCP; assembly dimuat dari byte, setiap uji di dalam `SubTransaction` yang di-rollback (template MCP sudah membuka transaksi).
3. **Lapis GH**: setelah deploy dan restart Revit oleh user, komponen diletakkan lewat Rhino MCP pada **dokumen GH terpisah** agar canvas user aman, lalu hasilnya diperiksa di Revit.

Kriteria akhir (mengulang video): jaringan uji menghasilkan pipa dan fitting tersambung; solve ulang tanpa perubahan input **tidak mengubah satu pun ElementId**; lantai miring dari arrow+sudut dan dari boundary miring menghasilkan kemiringan yang sama dengan masukan.
