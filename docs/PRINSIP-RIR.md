# Prinsip Kerja Revit, Rhino, dan Rhino.Inside.Revit

Panduan untuk membuat komponen Grasshopper baru di atas Rhino.Inside.Revit (RIR).
Setiap prinsip diberi tanda asal buktinya:

- **[S]** dibaca dari source RIR commit `8d2191f5` (v1.35.9540, build yang terpasang)
- **[U]** diuji langsung di Revit 2026 + Rhino 8.24 pada 2026-11-15
- **[P]** pelajaran dari proyek sebelumnya di mesin ini
- **[A]** aturan Revit API yang berlaku umum; verifikasi ulang bila hasilnya penting

Versi 1 ditulis sebelum implementasi. Task terakhir pada rencana memperbaruinya dengan temuan selama pembangunan.

---

## 1. Satu proses, tiga dunia

RIR memuat Rhino dan Grasshopper **ke dalam proses Revit.exe** [U]. Akibatnya:

1. **Satu thread UI.** Revit API hanya boleh dipanggil dari thread utama Revit, di dalam konteks API yang sah. Grasshopper menyelesaikan solusi di thread itu juga, jadi komponen boleh memanggil Revit API langsung dari `SolveInstance`. Jangan pernah memanggil Revit API dari `Task`, thread latar, atau timer.
2. **Satu runtime.** Revit 2025+ memakai .NET 8, maka Rhino di dalamnya juga .NET 8 [U]. Plugin untuk Revit 2026 ditargetkan `net8.0-windows`. Revit 2024 ke bawah memakai .NET Framework 4.8.
3. **Assembly terkunci dan tidak bisa dibongkar.** `.gha` yang sudah dimuat tidak bisa diganti tanpa menutup Revit [P]. Pengecualian yang berguna: assembly yang dimuat dengan `Assembly.Load(byte[])` tidak mengunci file dan boleh dimuat lagi dengan nama assembly berbeda — inilah dasar uji cepat tanpa restart.
4. **Dua alat MCP berebut thread yang sama.** Memanggil Revit MCP dan Rhino MCP bersamaan membuat salah satunya timeout [U]. Panggil bergantian.
5. **Urutan buka penting.** Jangan membuka editor Grasshopper sebelum RIR selesai memuat komponennya; komponen Revit bisa hilang sampai Revit di-restart. Revit harus berada di depan saat solve [P].
6. **Plugin yang mereferensikan `RhinoInside.Revit.GH` harus dipasang di `%APPDATA%\Grasshopper\Libraries-Inside-Revit-<tahun>\`, bukan di `Libraries\`.** Di `Libraries\`, Grasshopper memeriksa `.gha` sebelum `RhinoInside.Revit.GH` termuat; `GH_ComponentServer.IsAssemblyCompatible` mengembalikan `false` dan plugin dilewati **tanpa error** (0 `LoadingExceptions`, assembly tetap termuat tetapi tidak terdaftar) [U, 2026-11-16]. RIR sendiri memuat semua `.gha` di folder `Libraries-Inside-Revit-<tahun>` (termasuk subfolder dan `.ghlink`) setelah komponennya, dan folder itu tidak dibaca Rhino mandiri [S, `RhinoInside.Revit/GH/Guest.cs` `GetAssembliesList`]. Jadi Loader terpisah tidak diperlukan; `deploy.ps1` memasang ke sana.
7. File `.gha`/`.dll` yang sedang dimuat Revit tidak bisa ditimpa, tetapi **bisa di-rename**; Grasshopper tidak memuat file berakhiran `.old`. Ini memungkinkan deploy tanpa menutup Revit (versi baru aktif setelah restart) [U].

## 2. Satuan dan toleransi

1. Revit menyimpan semua panjang dalam **feet** secara internal, apa pun satuan tampilan proyek [A].
2. RIR mengonversi di perbatasan: `GeometryEncoder` (Rhino → Revit) dan `GeometryDecoder` (Revit → Rhino). `Revit.ModelUnits` adalah jumlah satuan model Rhino per satu foot [S].
3. **Konvensi RIR: semua angka panjang pada input komponen memakai satuan model Rhino.** Di mesin ini Rhino dan Revit sama-sama cm [U], jadi diameter 50 mm ditulis `5`. Ikuti konvensi ini; jangan menebak satuan dari besarnya angka.
4. Sudut pada parameter Revit memakai radian. Kemiringan (`ROOF_SLOPE`) disimpan sebagai **rise/run**, bukan sudut [S].
5. Revit menolak kurva lebih pendek dari `Application.ShortCurveTolerance` (sekitar 0,8 mm) dan menganggap titik sama dalam `VertexTolerance` [A]. Periksa sebelum memanggil API; jangan mengandalkan exception.
6. Parameter angka di Rhino bisa membawa bendera derajat (`Param_Number.UseDegrees`). Komponen resmi memeriksanya sebelum memakai nilai sudut [S].

## 3. Transaksi

1. Setiap perubahan dokumen Revit harus di dalam `Transaction` [A].
2. `TransactionalChainComponent` membuka **satu rantai transaksi per komponen per solusi** dan meng-commit-nya di `AfterSolveInstance` [S]. Semua iterasi `SolveInstance` (misalnya 51 pipa) berada dalam satu transaksi. Jangan membuat `Transaction` sendiri di dalam komponen turunan.
3. Akibat langsung: **komponen hilir melihat hasil komponen hulu yang sudah di-commit.** Elemen yang dibuat di iterasi awal belum tentu ter-regenerasi di iterasi berikutnya dalam komponen yang sama; panggil `doc.Regenerate()` bila perlu membaca geometri atau connector elemen yang baru dibuat [U].
4. Mode `Skip`/`Continue` membungkus tiap elemen dalam `SubTransaction` sehingga satu kegagalan tidak membatalkan elemen lain [S]. Lempar exception untuk input yang salah; kelas dasar mengubahnya menjadi pesan dan `null` pada output.
5. Peringatan dan error Revit diteruskan ke balon pesan komponen oleh `TransactionalComponentFailuresPreprocessor` [S]. Override `FailureDefinitionIdsToFix` bila ada kegagalan yang aman diselesaikan otomatis.
6. Template `send_code_to_revit` pada Revit MCP **sudah berada di dalam transaksi** (`doc.IsModifiable == true`) [U]. Untuk percobaan yang tidak boleh meninggalkan jejak, pakai `SubTransaction` lalu `RollBack()`.

## 4. Tracking elemen

Inilah bagian RIR yang paling sering menimbulkan kejutan.

1. Output bertipe elemen Revit adalah **tracking param**. RIR mencatat elemen yang dihasilkan tiap output (lewat Extensible Storage pada elemen) supaya solve berikutnya bisa memperbarui elemen yang sama, bukan membuat duplikat [S].
2. **Tracking bersifat posisional** [S, `ElementStream.cs:239-252`]. Elemen ke-n yang ditulis sebuah output dipasangkan dengan elemen ke-n dari solve sebelumnya. Bila yang ditulis berbeda dari yang lama di posisi itu, **yang lama dihapus**. Elemen berlebih di ujung stream dihapus saat stream ditutup.
3. Akibatnya: bila daftar input bergeser (satu item disisipkan di depan), semua elemen setelahnya dianggap "berubah". Komponen yang baik memperbarui elemen di tempat (`Reuse`) agar ElementId tidak berganti. **Urutan output harus stabil**; urutkan dengan kunci deterministik bila urutan alaminya tidak tetap.
4. Pola baku satu elemen per iterasi [S]:

   ```
   ReconstructElement<T>(doc, "NamaOutput", lama => {
       baca input → validasi → Reuse(lama) atau Create → ReplaceElement
       DA.SetData("NamaOutput", hasil);
       return hasil;
   });
   ```

   `ReconstructElement` membaca elemen lama pada posisi sekarang, menjalankan fungsi di dalam `UpdateDocument`, lalu menulis hasilnya. Ia juga menangani elemen yang di-unpin (tidak disentuh, diberi peringatan), elemen dalam group, design option, fase, dan mem-pin elemen baru.
5. `ReplaceElement(baru, parameterDikecualikan)` menyalin parameter elemen lama ke yang baru lalu menghapus yang lama [S]. Dipakai saat `Reuse` tidak mungkin.
6. Mengembalikan elemen yang sudah ada dari posisi lain akan menghapus elemen di posisi sekarang. Jangan "meminjam" elemen antarposisi.
7. `TrackingMode` (Disabled / Replace / Update) dipilih pengguna lewat menu; nilainya `internal`, tidak bisa disetel dari plugin luar [S].
8. Memutus kabel atau mengosongkan input menghapus elemen yang dilacak. Selalu uji toggle input [P].

## 5. Anatomi komponen RIR

Rantai pewarisan [S]:

```
Grasshopper.Kernel.GH_Component
└ RhinoInside.Revit.GH.Components.GH_Component     ikon, versi
  └ Component                                      TrySolveInstance, penanganan exception
    └ ZuiComponent                                 Inputs/Outputs deklaratif, tampil/sembunyi parameter
      └ TransactionalComponent                     Error Mode, failure preprocessor
        └ TransactionalChainComponent              satu rantai transaksi per solusi
          └ ElementTrackerComponent                ReconstructElement, Tracking Mode
```

1. Input dan output dideklarasikan sebagai `ParamDefinition[]` statis. `ParamRelevance` menentukan tampil tidaknya: `Binding` selalu tampil; `Primary` tampil sejak awal dan boleh disembunyikan; `Occasional` tersembunyi sampai *Show all parameters* [S].
2. Karena input bisa tidak ada di komponen, **selalu akses input dengan nama**, dan perlakukan input yang tidak ada sama seperti input kosong.
3. Override `TrySolveInstance`, bukan `SolveInstance` (yang terakhir disegel di kelas dasar) [S].
4. `Parameters.Document.TryGetDocumentOrCurrent(this, DA, "Document", out doc)` memberi dokumen aktif bila input Document tidak dipakai [S].
5. `Parameters.ElementType.GetDataOrDefault` dan `Parameters.Level.GetDataOrDefault` memberi tipe atau level bawaan bila input kosong [S].
6. Mewarisi kelas dasar ini dari assembly luar **diperbolehkan**: kelasnya public, anggotanya protected [S]. Yang tidak tersedia dari luar tercantum di bagian 7.

## 6. Sifat elemen Revit yang menentukan desain

### Lantai dan elemen berbasis sketch

1. Lantai dibuat dari `CurveLoop` **horizontal**; kemiringan diberikan terpisah lewat slope arrow + slope [U, S].
2. Slope arrow adalah garis pada bidang sketch. Pangkalnya menentukan titik referensi ketinggian; arahnya menunjuk ke atas [S].
3. Lantai yang dibuat tanpa slope arrow **tidak bisa diberi arrow belakangan** lewat API; harus dibuat ulang [S].
4. Mengubah profil lantai yang ada berarti mengedit sketch. RIR punya `Types.Sketch.SetProfile`, tetapi `internal` [S].
5. Kemiringan banyak arah (ke floor drain) bukan slope arrow, melainkan `SlabShapeEditor` — fitur berbeda dengan aturan berbeda.
6. `FLOOR_HEIGHTABOVELEVEL_PARAM` adalah offset dari level; setel setelah lantai dibuat [S]. Offset 300 mm menaikkan Z minimum lantai miring tepat 300 mm [U].
7. Pembaruan kemiringan lewat elemen arrow pada sketch (`SetGeometryCurve` + `SPECIFY_SLOPE_OR_OFFSET = 1` + `ROOF_SLOPE`) bekerja **tanpa** membuka `SketchEditScope`; selisih Z muka atas berubah dari 5° ke 10° setelah `Regenerate` [U].
8. Di Revit 2026 lantai **tidak punya** parameter `STRUCTURAL_ANALYTICAL_MODEL` (`get_Parameter` mengembalikan `null`; model analitis terpisah sejak 2023). Selalu periksa `null` sebelum menyetelnya [U].
9. `Floor.SpanDirectionAngle` bisa disetel pada lantai non-struktural (diuji dengan tipe metal deck) [U]. `Floor.Create` dengan slope `0` dan arrow menghasilkan lantai datar (bentang Z muka atas < 0,01 mm) [U].

### Pipa dan fitting

1. Pipa selalu **garis lurus** dengan dua connector di ujungnya [U].
2. Fitting dibuat dari connector, bukan dari titik: `NewElbowFitting`, `NewTeeFitting`, `NewTransitionFitting`, `NewCrossFitting`, `NewUnionFitting` [U]. Keluarga fitting diambil dari **routing preference** pada pipe type; tanpa aturan yang sesuai, pembuatan gagal.
3. **Fitting memangkas pipa.** Pipa 3048 mm menjadi 2966 mm setelah diberi elbow [U]. Maka kurva pipa di Revit bukan sumber kebenaran; simpan kurva sumber secara terpisah.
4. Tee butuh **tiga ujung pipa** di satu titik: pipa utama harus sudah terpecah di titik cabang [U].
5. Beda diameter pada tee atau elbow otomatis menambah reducer; satu sambungan bisa menghasilkan dua fitting [U].
6. Connector yang sudah tersambung tidak bisa disambung lagi. Periksa `Connector.IsConnected` dan `AllRefs` sebelum membuat fitting.
7. System type pipa dibaca/ditulis lewat `RBS_PIPING_SYSTEM_TYPE_PARAM`; diameter lewat `RBS_PIPE_DIAMETER_PARAM` [U].
8. Extensible Storage untuk sumber pipa (`DID_RirKit_PipeSource`) [U, Revit 2026]:
   - Field `XYZ` **wajib** diberi spec: `AddSimpleField(nama, typeof(XYZ)).SetSpec(SpecTypeId.Length)`. Tanpa itu `SchemaBuilder.Finish()` melempar `InvalidOperationException: Units are required for field ...`.
   - `Entity.Set`/`Get<XYZ>` **wajib** memberi satuan yang cocok (`UnitTypeId.Feet`); tanpa satuan melempar `ArgumentException: The unit unitTypeId is not compatible with the field description`.
   - `Schema` bukan bagian dari transaksi: dibuat di dalam `SubTransaction` lalu di-rollback, `Schema.Lookup(guid)` tetap menemukannya di sesi Revit itu (data entity pada elemen tetap ikut ter-rollback). Karena itu selalu `Schema.Lookup` dulu sebelum `SchemaBuilder`.
9. Rantai fitting di ujung pipa ditemukan lewat `Connector.AllRefs` dari connector ujung, hanya connector fisik yang pemiliknya `OST_PipeFitting`, berhenti di pipa. Tee 100/100/50 mm memberi rantai 2 fitting (reducer + tee); menghapus keduanya mengembalikan jumlah fitting ke semula [U].
10. `RBS_PIPE_DIAMETER_PARAM` menyimpan nilai **persis seperti disetel**, juga untuk ukuran di luar tabel ukuran segmen: 55, 52, 70, 50,3 mm pada pipe type `Default` terbaca kembali sama (sebelum dan sesudah `Regenerate`); Revit tidak membulatkan ke ukuran tabel. Outer diameter pipa off-table = diameter nominal [U]. Perbandingan diameter untuk idempotensi cukup dengan toleransi pembulatan.
11. Pipa yang sudah dipangkas elbow tidak berubah sama sekali bila pembaruan dilewati karena sumbernya sama: Id elbow tetap valid dan panjang terpangkas tetap [U].
12. `NewTeeFitting`, `NewElbowFitting`, `NewCrossFitting` beda diameter mengembalikan **fitting utama** (PartType `Tee`/`Elbow`/`Cross`); reducer yang ikut dibuat adalah fitting terpisah ber-PartType `Transition` (`M_Transition - Generic`) dan tidak dikembalikan. Fitting utama dikenali dari `((MechanicalFitting)fi.MEPModel).PartType` (namespace `Autodesk.Revit.DB.Mechanical`) [U, Revit 2026].
13. `NewCrossFitting(c1, c2, c3, c4)` (c1–c2 segaris, c3–c4 segaris) dan `NewUnionFitting(c1, c2)` bekerja dengan pipe type `Default` (Cross - PVC; Coupling - PVC ber-PartType `Union`). Union memangkas pipa (2000 → 1977,2 mm) [U].
14. `PlumbingUtils.PlaceCapOnOpenEnds(Document document, ElementId elemId, ElementId typeId)` mengembalikan `void`. `typeId = ElementId.InvalidElementId` memakai aturan Caps pipe type. Satu panggilan memasang cap di **semua** ujung terbuka elemen; cap **tidak** memangkas pipa. Memanggilnya pada elemen tanpa connector terbuka melempar `ArgumentException` ("has no opened piping connector"): periksa `PlumbingUtils.HasOpenConnector(doc, id)` dulu. Cap ditemukan sesudahnya lewat rantai fitting di ujung itu (satu fitting ber-PartType `Cap`) [U].
15. Menyetel `LocationCurve.Curve` pipa yang satu ujungnya masih tersambung, dengan titik ujung itu dipertahankan persis di origin connector-nya, tidak menggeser fitting di ujung itu dan sambungannya tetap utuh [U]. Dipakai `PipeJoiner.RestoreTrimmedFreeEnds` untuk mengembalikan ujung bebas yang terpangkas ke titik sumbernya (urutan pakai: Restore → `Regenerate` → CollectEnds → Classify → Join).
16. Aturan routing preference bisa dihapus dari tipe duplikat (`RoutingPreferenceManager.RemoveRule(group, index)`) di dalam `SubTransaction` yang di-rollback; tipe dan aturannya ikut hilang [U]. Di `Project1` ke-12 pipe type ber-PreferredJunctionType `Tee`; lima tipe RUCIKA (KELEN GREEN PPR PN 10/16/20, U-PVC STANDARD AW, JIS VP/AW) tidak punya aturan Crosses.
17. Konten vendor bisa punya **connector cadangan** yang tidak tersambung: elbow RUCIKA `ELBOW AW` punya 3 connector End (Round, DomainPiping); dua di antaranya punya origin **dan** arah `CoordinateSystem.BasisZ` identik, dan Revit menyambung salah satu saja (kadang yang ber-Id lebih kecil, kadang yang lebih besar), sehingga satu selalu bebas. `TEE AW` tidak punya cadangan. Saat menilai "sambungan sudah benar", connector bebas hanya boleh diabaikan bila ia cadangan sejati (origin dan arah sama dengan connector lain yang tersambung pada fitting yang sama, toleransi 1e-6 ft); connector bebas lain (cabang tee yang pipanya dihapus, sisi reducer yang lepas, lengan cross) berarti fitting itu milik bentuk joint lain dan harus dibuat ulang [U]. PartType semua family di aturan routing ke-12 pipe type `Project1` sesuai jenisnya (termasuk `Y-BRANCH D` = Tee, `Bend Double` = Tee), tetapi fitting utama tetap dipilih secara struktural (PartType cocok → connector tersambung terbanyak → bukan adaptor lurus dua arah seperti reducer → ElementId terkecil) agar family dengan PartType lain tetap dikenali.

### Railing

1. `Railing.Create(doc, CurveLoop, railingTypeId, baseLevelId)` **menolak jalur 3D**: kurva dengan selisih Z >= 1 mm (garis miring, busur miring, polyline heliks, jalur campuran, jalur di bawah level yang miring) melempar `ArgumentException` "The curveLoop must be a single connected path, located on the same horizontal plane and defined using lines or arcs only..." Selisih Z 0,1 mm masih diterima [U, Revit 2026].
2. `Railing.SetPath` dengan jalur miring melempar `ArgumentException` yang sama [U].
3. Jalur datar pada Z konstan apa pun (+500, -500, 2000 mm) diterima, tetapi **Z kurva diabaikan**: `GetPath()` selalu terbaca pada elevasi base level (0 relatif level) dan railing berdiri di elevasi level. `SetPath` dengan jalur datar di Z lain tidak menggeser railing [U]. Ketinggian railing hanya ditentukan oleh base level dan `STAIRS_RAILING_HEIGHT_OFFSET`.
4. `STAIRS_RAILING_HEIGHT_OFFSET` menggeser seluruh railing naik sebesar nilainya (offset 300 mm: bbox 0..1100 menjadi 300..1400; `GetPath()` tetap terbaca 0). `STAIRS_RAILING_BASE_LEVEL_PARAM` berisi Id base level [U]. bbox railing sudah termasuk tinggi rail (tipe "1100mm": Max.Z = 1100 mm di atas jalur), jadi jangan dipakai sebagai Z jalur.
5. Busur miring ditolak; busur horizontal diterima [U]. Jalur tertutup datar (persegi 3000x3000 -> 4 kurva) diterima [U].
6. Railing miring bisa dibuat lewat **host**: buat railing datar di level, lalu set `railing.HostId = floor.Id` pada lantai yang miring; railing mengikuti permukaan lantai itu (rise 1000 mm + tipe "1100mm": bbox 0..2100 mm). Untuk jalur bebas, buat lantai tipis (strip lebar total 100 mm default; tes live mencakup lebar 100 mm dan 200 mm) di sepanjang proyeksi denah jalur, batasnya polyline garis, lalu geser verteksnya dengan `SlabShapeEditor.ModifySubElement(v, offset)` ke Z jalur. Strip poligon 8 atau 2 segmen pada seperempat lingkaran r 3000 (Z naik 0..1200 atau naik-turun) menghasilkan railing polyline ber-bbox 0..2300. Batas/jalur busur tidak andal, pakai garis saja [U, Revit 2026].
6a. `SlabShapeEditor` (Revit 2026): `floor.GetSlabShapeEditor().Enable()`, `doc.Regenerate()`, lalu **ambil editor lagi** (`floor.GetSlabShapeEditor()`) sebelum membaca `SlabShapeVertices`; objek editor lama mengembalikan 0 verteks. `ModifySubElement(SlabShapeVertex, offset)` = offset (feet) di atas muka atas lantai; `AddPoint`/`AddPoints` memakai Z absolut; tidak ada `DrawPoint` [U].
6b. **Menghapus lantai host ikut menghapus railing yang di-host di atasnya.** Pindahkan dulu railing ke host baru (`HostId`), baru hapus host lama [U]. `STAIRS_RAILING_BASE_LEVEL_PARAM` read-only selama railing punya host (ubah hanya bila level berbeda, dan lepas host dulu); parameter itu terbaca -1 selama railing di-host, level sebenarnya ada di `Railing.LevelId` [U]; perpindahan level dicakup uji `Rehost_ChangesLevel`.
7. Tipe railing bawaan: `GetDefaultElementTypeId(ElementTypeGroup.StairsRailingType)`; di `Project1` = 399640 "1000mm Exterior Railing". Semua `RailingType` ber-`FamilyName` "Railing" (21 tipe) [U].
8. `Add Railing` RIR 1.35 (`RailingByCurve`) memanggil `curve.ProjectToPlane(levelPlane)`, jadi railing-nya selalu datar; kode `AddRailing.cs` upstream melakukan hal yang sama [S].
9. Lantai tidak bisa "kosong" (system family, tanpa geometri tidak mungkin), jadi tipe host bawaan "DID Railing Host" dibuat satu lapis setebal minimum Revit. `CompoundStructure.CreateSingleLayerCompoundStructure` **ditolak** ("wrong EndCap condition"). Yang berhasil: `ft = (FloorType)baseType.Duplicate(name)`; `cs = ft.GetCompoundStructure()`; `cs.SetLayers([new CompoundStructureLayer(CompoundStructure.GetMinimumLayerThickness(), MaterialFunctionAssignment.Structure, materialId)])`; `cs.StructuralMaterialIndex = 0`; `ft.SetCompoundStructure(cs)`; tebal jadi 0,794 mm. Material: `Material.Create(doc, name)` lalu `Transparency = 100`. Strip host bertipe ini: volume 0,00 m3 dan railing tetap mengikuti kemiringan [U, Revit 2026].

### Umum

1. Elemen yang di-pin tidak bisa diubah geometrinya oleh pengguna secara tidak sengaja; RIR mem-pin elemen buatannya dan menghormati unpin sebagai tanda "jangan sentuh" [S].
2. `ChangeTypeId` bisa mengembalikan ElementId baru; ambil ulang elemennya [S].
3. Setelah transaksi di-rollback, objek elemen menjadi tidak valid. Periksa `IsValidObject` sebelum memakai elemen dari solve sebelumnya.

## 7. Batas API RIR untuk plugin luar

| Butuh | Status di 1.35 | Jalan keluar |
| --- | --- | --- |
| `Params.GetDataList`, `Params.TryGetData` | internal | `DA.GetData` / `DA.GetDataList` |
| `Types.Sketch.SetProfile` | internal | reflection dengan fallback buat ulang |
| `GeometryTolerance` | internal | `doc.Application.ShortCurveTolerance`, `VertexTolerance`, dikali `Revit.ModelUnits` |
| `RuntimeArgumentException` | internal | `ArgumentException` biasa |
| `TrackingMode`, `IGH_TrackingParam` | internal | pakai `Params.ReadTrackedElement/WriteTrackedElement` (public) |
| Ikon komponen | diambil dari resource RIR | override `Icon` dengan resource sendiri |

Aturan untuk reflection: cari anggota sekali, simpan hasilnya, dan **selalu sediakan fallback** bila anggota tidak ditemukan. Versi RIR berikutnya boleh mengubah anggota internal tanpa pemberitahuan.

API RIR berubah antarversi (contoh: 1.37 memakai `Parameters.Document.AddTarget()` dan `GetDocumentOrCurrent`, yang tidak ada di 1.35). Kompilasi selalu terhadap DLL yang terpasang, dan catat versinya.

## 8. Cara kerja yang terbukti

1. **Uji asumsi API di Revit hidup sebelum merancang.** Lima menit percobaan dengan rollback menggantikan berjam-jam menebak dari dokumentasi.
2. **Pisahkan tiga lapis**: logika murni (uji unit), operasi Revit (uji langsung, muat ulang dari byte), komponen GH (tipis).
3. **Uji komponen GH di dokumen GH terpisah**, jangan di canvas pengguna [P].
4. **Kriteria wajib setiap komponen pembuat elemen**: solve ulang tanpa perubahan input tidak mengubah ElementId apa pun.
5. **Baca source RIR pada commit build yang terpasang** (`ProductVersion` DLL memuat hash commit). Dokumentasi tertinggal dari kode.
6. **Sebelum membuat komponen, periksa upstream.** Add Floor (Sloped) ternyata sudah ada di RIR 1.37.
7. Deploy `.gha`: jalankan `deploy.ps1` (memasang ke `Libraries-Inside-Revit-2026`); boleh saat Revit terbuka, versi baru aktif setelah Revit dibuka ulang (lihat bagian 1).

## 9. Daftar periksa komponen baru

- [ ] Sudah dicek: belum ada di RIR terpasang maupun upstream
- [ ] Panggilan Revit API inti sudah dicoba langsung dengan rollback
- [ ] Mewarisi `ElementTrackerComponent`; input/output deklaratif; GUID baru
- [ ] Semua panjang dalam satuan model Rhino; konversi hanya lewat `GeometryEncoder`
- [ ] Input divalidasi sebelum memanggil Revit; pesan menyebut apa yang salah dan cara memperbaikinya
- [ ] `Reuse` memperbarui di tempat; `Create` + `ReplaceElement` sebagai cadangan
- [ ] Urutan output deterministik
- [ ] Solve ulang tanpa perubahan: tidak ada ElementId berubah
- [ ] Toggle input, putus kabel, unpin elemen, hapus elemen manual di Revit: semuanya diuji
- [ ] Error Mode Skip: satu item gagal tidak membatalkan yang lain
