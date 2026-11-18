# Desain: Add Duct + semua jenis sambungan pipa & duct (RIR Kit)

Tanggal 2026-11-18. Disetujui user dalam percakapan (pendekatan A). Bukti API: `tests/live/duct-spike.md`.

## Maksud

User ingin komponen HVAC (duct) "dengan prinsip yang sama dengan Add Pipe": input curve, satu curve = satu elemen, sambungan otomatis di setiap pertemuan, solve ulang tidak mengubah ElementId. **Semua jenis sambungan harus bisa terbentuk**, untuk duct **dan** pipa, tetapi **perilaku pipa yang sudah jalan tidak boleh rusak**.

## Tujuan

1. `Add Duct`: curve lurus (rata, miring, tegak; elevasi = Z curve) → duct Round/Rectangular/Oval.
2. `Add Duct Connection` dan `Add Pipe Connection` memakai satu mesin sambungan yang membentuk: Elbow (sudut berapa pun, termasuk naik vertikal & ke duct miring), Tee 90°, **Lateral** (tee bersudut), **Wye/Y**, **Tap** (cabang menempel di badan), Cross, Transition (ukuran & bentuk Round↔Rect), Union, dan Cap.
3. Pipa: setiap jaringan yang hari ini berhasil menghasilkan fitting & ElementId yang sama setelah upgrade.

## Bukan tujuan (v1)

Rotasi duct persegi pada sumbunya, flex duct, air terminal, sizing/aliran, cross bersudut atau >4 cabang (tetap "Unsupported" dengan pesan), membuat family fitting baru (yang tidak ada family-nya diberi pesan yang menyebut family apa yang perlu dimuat).

## Anti-tujuan

- Jaringan pipa lama berubah fitting/ElementId atau pesan errornya hilang tanpa diganti hasil yang lebih baik.
- Fitting dipasang tapi tidak tersambung (konektor bebas) tanpa peringatan.
- Solve ulang membuat fitting baru terus (churn).

## Pendekatan (dipilih: A)

- **A — satu mesin, jalur manual hanya sebagai cadangan (dipilih).** Jalur API lama (`NewElbow/Tee/Cross/Transition/UnionFitting`) tidak diubah dan tetap dicoba pertama. Jalur baru "pasang manual" (`NewFamilyInstance` + atur ukuran/sudut + putar + geser ujung curve + `ConnectTo`) hanya dipakai untuk bentuk yang hari ini gagal atau "Unsupported". Tap hanya aktif bila user menyalakan input `Taps` (default mati). Alasan: tetap otomatis dari curve; pipa terlindungi karena hasil yang dulu berhasil tetap lewat jalur yang sama.
- B — komponen terpisah per fitting khusus (Add Lateral, Add Wye, …): paling aman untuk pipa tapi tidak otomatis; ditolak.
- C — semua fitting dipasang manual: risiko regresi pipa terlalu besar; ditolak.

## Keputusan desain

- Lapis pipa (`PipeSource`, `FittingChain`, `PipeJoiner`, `RoutingPreflight`, `PipeCaps`) digeneralisasi ke `MEPCurve`, tidak disalin. Schema ES `DID_RirKit_PipeSource` dipakai juga untuk duct.
- `PipeEnd` mendapat `Height` (0 = bulat). `JointKind` mendapat `Lateral`, `Wye`, `Tap`.
- Klasifikasi: 3 ujung dengan satu pasangan lurus → `Tee` bila cabang tegak lurus (toleransi sudut yang sama dengan sekarang), selain itu `Lateral`. 3 ujung tanpa pasangan lurus → `Wye` (dulu Unsupported). Ujung terbuka yang menyentuh badan curve lain → `Tap`, hanya bila `Taps` menyala.
- Lateral: coba `NewTeeFitting` dulu (seperti dulu, karena family vendor seperti Y-BRANCH bisa berhasil); bila gagal → manual. Wye → manual. Union gagal + ukuran & bentuk sama → sambung langsung `ConnectTo` tanpa fitting. Tap → `NewTakeoffFitting`. Cap pipa → tetap `PlaceCapOnOpenEnds`; cap duct → manual dengan family dari rule Caps.
- Family untuk manual: input opsional `Lateral Fitting`, `Wye Fitting` di komponen Connection; kosong = pilih otomatis family termuat yang PartType & bentuk konektornya cocok, urut nama.
- `Split Pipe Curves` mendapat input `Split At Touch` (default `true` = perilaku lama); `false` hanya memecah polyline sehingga ujung cabang menempel di badan induk → Tap.
- Komponen di tab `RI Tools`, panel `MEP` (keputusan Claude, mengikuti Add Pipe).

## Yang diserahkan ke builder

Detail algoritma pasang manual (probe parameter ukuran/sudut, penyelarasan rotasi, toleransi) mengikuti plan; nama method privat, pesan tambahan yang tidak dikunci plan.
