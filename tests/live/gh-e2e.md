# Uji ujung-ke-ujung GH (Task 12)

Tanggal: 2026-11-17. Revit 2026 (Project1), Rhino 8 di dalam Revit, Rhino.Inside.Revit 1.35 (build 1.35.9540).
Build terpasang: DLL 2026-11-17 07:57 = commit d2b808c. Dokumen Rhino dalam cm (toleransi 0,016 cm).
Perbaikan dari uji ini: 2d4b5d7 (belum terpasang; butuh gerbang deploy, lihat bawah).

## Cara menjalankan GH di konteks Revit API

Semua definisi dibuat di `GH_Document` baru di memori (bukan canvas user), `Enabled = true`.
`NewSolution` tidak boleh dipanggil langsung dari `mcp__rhino__run_csharp` (bukan konteks API Revit),
juga tidak dari `send_code_to_revit` (transaksi MCP sudah terbuka) atau dari ExternalEvent milik add-in MCP
(skema tracking RIR menolak: "Writing of Entities of this Schema is not allowed to the current add-in").
Yang berhasil: metode internal RIR `RhinoInside.Revit.Revit.EnqueueIdlingAction(Action)` lewat refleksi.
Aksi berjalan di handler Idling milik RIR. Pola: panggilan Rhino 1 mengantrikan solve dan menulis log ke
`AppDomain` data; satu panggilan Revit MCP (memberi Revit waktu idle sekaligus memeriksa hasil); panggilan
Rhino 2 membaca log.

```csharp
var t = AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetName().Name == "RhinoInside.Revit").GetType("RhinoInside.Revit.Revit");
var enq = t.GetMethod("EnqueueIdlingAction", BindingFlags.NonPublic | BindingFlags.Static);
enq.Invoke(null, new object[] { (Action)(() => ghDoc.NewSolution(true)) });
```

Untuk tipe Revit di skrip Rhino C#: baris `// r "C:\Program Files\Autodesk\Revit 2026\RevitAPI.dll"`.

## Hasil

| Langkah | Hasil | Bukti |
| --- | --- | --- |
| 1 termuat | LULUS | 5 GUID di ObjectProxies, RI Tools/Arsitektur dan RI Tools/MEP; DID Sloped Railing RIR (DID/Arsitektur) ikut termuat; LoadingExceptions kosong |
| 2a lantai miring | LULUS | lantai 3076607, Message `10.00° · 17.6%`, dZ 705,31 mm (= 4000·tan10°) |
| 2b boundary miring | LULUS | tanpa arrow/slope: kemiringan 10,00°, dZ 705,31 |
| 2c solve ulang | LULUS | id tetap 3076607 |
| 2d slope 5° | LULUS | id tetap, `5.00° · 8.7%`, dZ 349,95 |
| 2e boundary kosong | LULUS | lantai terhapus |
| 2f boundary terbuka | LULUS | Warning "Boundary must be closed, planar and not vertical…", tanpa exception |
| 3 jaringan pipa | LULUS | 10 segmen → 10 pipa D 50 mm, Domestic Cold Water, Message `Elbow 2, Tee 2, Cross 1`. Ulang pasca-deploy f8b2d36: pipa 3076634…3076661, fitting Cross 3076674, Tee 3076677/3076685, Bend 3076680/3076687; setiap ujung pipa di joint `IsConnected` ke fitting yang benar (20 ujung diperiksa); peringatan Revit baru hanya 2 peringatan analisis aliran sistem ("flow direction mismatch", "flow configuration … Preset"), bukan dari komponen; tanpa Warning komponen |
| 4 idempoten | LULUS | 10 pipa + 5 fitting, ElementId identik setelah 2× NewSolution(true), Details `· kept` |
| 5a geser cabang | LULUS | hanya fitting pada pipa yang berubah geometri dibuat ulang; 5 fitting = 5 joint |
| 5b hapus kurva | LULUS | tee hilang (main menyatu), 4 fitting = 4 joint |
| 5b fitting basi di ujung terbuka (Task 7) | LULUS pasca-deploy f8b2d36 | B dihapus: elbow 3076629 + transition 3076631 dilepas di solve yang sama, ujung pipa A kembali ke 3000 mm dan bebas; solve ulang tanpa churn |
| 5c hapus fitting manual | LULUS | tee dibuat lagi |
| 5d unpin pipa | LULUS pasca-deploy f8b2d36 | riser 3076646 di-unpin + main digeser: Add Pipe "9 pipes" + warning unpinned, output 10 pipa valid, Add Pipe Connection tanpa warning, semua joint `kept`, elbow 3076687 tetap |
| (a) input dikosongkan dgn elbow pereduksi | GAGAL pasca-deploy f8b2d36 → diperbaiki, menunggu deploy | 2 transition (3076614/619) tertinggal: input Binding yang tersambung tak pernah optional di RIR, komponen tidak solve |
| 6 no Elbow rule | LULUS | Warning "…has no Elbow rule in its Routing Preferences.", joint lain jadi |
| 6 diameter di luar tabel | LULUS | "Diameter 55 mm is not in the size table… Nearest size: 50 mm." |
| 7 cap | LULUS | jaringan 10 pipa penuh: 6 OpenEnd → 6 cap (3076689, 692, 694, 696, 698, 700), id tetap setelah 2× solve ulang |
| 8 menu | LULUS | Document tersembunyi; Show all → tampil; Hide unused → hanya Boundary |

Cek tambahan Task 8: tinggi mengikuti Z awal arrow (100 cm → 1000 mm); flag derajat/radian; ganti tipe
mempertahankan id; tipe foundation slab → warning; boundary datar + Slope tanpa arrow mengarah ke dalam
loop untuk loop CW dan CCW (3e53af7 terverifikasi); SetProfile mempertahankan id bila topologi sketch sama
(termasuk sisi busur + lubang); perubahan topologi membuat lantai baru tanpa dialog Revit; lingkaran tidak
dibuat ulang tiap solve.
Cek tambahan Task 10: celah sliver 0,5 mm → satu Cross; "not verified" tidak muncul.

## Temuan

- **F1 reducer yatim.** Tracking RIR hanya menghapus fitting utama yang ditrack. Reducer di sebelahnya
  tertinggal (tak tersambung, atau menggantung di ujung pipa yang tetap terpangkas). Terlihat 3 kali:
  input dikosongkan (2 transition), tetangga elbow dihapus (1 transition), pembersihan akhir (1 transition).
- **F2 (Task 7 minor) fitting basi di ujung terbuka:** kasus F1 di ujung pipa yang masih ada.
- **F3 pipa unpinned:** Add Pipe mengeluarkan null untuk pipa yang di-unpin, sehingga sambungannya ikut
  terhapus.
- Fitting dibuat tidak di-pin (pipa di-pin). Fitting yang di-unpin user tetap bisa diganti. Catat di dokumen.
- AddCapOpenEnds membaca dua posisi lalu menulis dua: kursor stream RIR membuat `previous` tidak sejajar,
  tetapi id cap stabil karena PipeCaps tidak memakai `previous`. Laten, belum diubah.

## Perbaikan 2d4b5d7 (butuh gerbang deploy)

`FittingChain.Of/DeleteChainOf`, `PipeJoiner.ReleasePrevious` (Join melepas previous yang tidak dipakai,
juga untuk Unsupported), Add Pipe Connection melepas fitting ter-track yang tidak ditulis ulang di iterasi
terakhir lalu mengembalikan ujung pipa (input Pipes kini optional), Add Pipe mengeluarkan pipa unpinned.
Uji langsung baru: `FittingChain_DeleteChainOf_RemovesReducers`,
`Joiner_NeighbourRemoved_ReleasePrevious_FreesAndRestoresEnd`, `Join_PreviousOfOtherJoint_IsReleasedWithReducer`,
`Join_Unsupported_ReleasesPrevious`. Seluruh suite langsung lulus, Core 68/68.

## Pembersihan

Input semua dokumen GH sementara dikosongkan lalu disolve; dokumen di-dispose. Transition yatim 3076930
(F1, build lama) dan tipe pipa uji "RirKit Test NoElbow" dihapus lewat Revit MCP. Kurva contoh, layer
`MEP::Pipes` dan `MEP` dihapus dari dokumen Rhino. Project1: 0 pipa, 0 fitting, 0 lantai, 12 pipe type.
Tidak ada yang disimpan.

## Run akhir 2026-11-17

Build terpasang fe3c42d (termasuk c3d0d44), DLL 09:36. Project1 awal: 0 pipa, 0 fitting, 0 lantai, 12 pipe type, 3 warning (duplikat "Type Mark", sudah ada sebelumnya).

| Langkah | Hasil | Bukti (id / jumlah) |
| --- | --- | --- |
| 1 termuat | LULUS | 6 komponen (5 RI Tools + DID Sloped Railing RIR), LoadingExceptions 0 |
| 2a lantai 10° | LULUS | lantai 3076597, `10.00° · 17.6%`, dZ 705,31 mm |
| 2c solve ulang | LULUS | id tetap 3076597 |
| 2d slope 5° | LULUS | id tetap 3076597, `5.00° · 8.7%`, dZ 349,95 mm |
| 2e boundary kosong | LULUS | lantai terhapus (0) |
| 3 jaringan contoh | LULUS | 10 pipa 3076606…3076633; Cross 3076646, Tee 3076649/3076657, Bend 3076652/3076659; `Elbow 2, Tee 2, Cross 1`; 20/20 ujung pipa IsConnected; komponen tanpa warning; Revit hanya menambah 1 catatan analisis aliran sistem ("…flow configuration set to Preset or System") |
| 4 idempoten | LULUS | 21 id (10 pipa + 5 fitting + 6 cap) identik setelah 2× NewSolution(true) |
| (a) input dikosongkan, elbow pereduksi | LULUS | 2 bend + 2 transition (3076694, 3076699) hilang dalam SATU solve; solve ulang tanpa churn |
| 5b tetangga dihapus | LULUS | bend 3076709 + transition 3076711 hilang di solve yang sama; ujung pipa A 3076701 kembali ke 3000 mm dan bebas; solve ulang sama |
| 5c fitting dihapus manual | LULUS | tee 3076657 dihapus → dibuat lagi 3076714, joint lain kept; solve ulang sama |
| 5d pipa unpinned | LULUS | riser 3076618: Add Pipe `9 pipes` + warning unpinned, output 10 pipa valid, Add Pipe Connection tanpa warning, semua joint kept, ujung riser tetap 6000 mm |
| 6 no Elbow rule | LULUS | Warning "…'RirKit Test NoElbow' has no Elbow rule in its Routing Preferences."; joint lain tetap jadi |
| 6 diameter di luar tabel | LULUS | "Diameter 55 mm is not in the size table of pipe type 'Default'. Nearest size: 50 mm." |
| 7 cap | LULUS | 6 OpenEnd → 6 cap (3076774, 3076776, 3076666, 3076668, 3076670, 3076672), id tetap setelah solve ulang |
| 8 menu | LULUS | Document tersembunyi; Show all → 7 input; Hide unused → hanya Boundary |
| 10 pembersihan | LULUS | input dikosongkan → tracking menghapus semua; TANPA hapus yatim manual; tipe uji dihapus; Project1 0/0/0, 12 pipe type, 3 warning; layer MEP dihapus; dokumen GH di-dispose |

## Multi-branch Add Pipe Connection (8c45553), 2026-11-17

Build 8c45553 (DLL 13:39). Split Pipe Curves (3 curves, one branch per curve) → Add Pipe (CHILLED WATER, D 50 mm)
→ Add Pipe Connection without Flatten, in Project1 via the `Document` input. Driven from Revit MCP (no Rhino MCP
slot) with reflection/`dynamic` + `EnqueueIdlingAction`.

| Step | Result | Evidence |
| --- | --- | --- |
| tree input, 3 branches | LULUS | `Elbow 2, Tee 2` (before the fix: `Elbow 2, Union 2`); Tee 3076623/3076626, Elbow 3076628/3076631; 10/10 joint pipe ends IsConnected |
| solve ulang ×2 | LULUS | 11 id identik, semua `· kept` |
| input Flatten | LULUS | hasil dan id sama |
| file lama (Pipes list) | LULUS | dibuka ulang → Pipes `tree`, hasil dan id sama |
| pembersihan | LULUS | Project1 0 pipa / 0 fitting, dokumen GH di-dispose, file dihapus, tanpa simpan |
