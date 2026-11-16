# Spike: perilaku Z railing di Revit hidup (Revit 2026, Project1)

Keputusan: **OUTCOME: DATAR** (lebih keras dari DATAR biasa: `Railing.Create` dan `Railing.SetPath` MENOLAK jalur 3D dengan `ArgumentException`).

Setup: Level 1 (Id 311, elevasi 0 mm), tipe railing 25223 "1100mm". Jumlah Railing sebelum = 0, sesudah semua probe = 0. Semua kasus di `SubTransaction` yang di-RollBack.
Semua angka mm relatif Level 1 (z0 = 0). bbox = `get_BoundingBox(null)` (termasuk tinggi rail 1100 mm).

## Kode
Pola (C#, di template `send_code_to_revit`): `Railing.Create(document, CurveLoop, ElementId(25223), level.Id)`, `document.Regenerate()`, lalu baca bbox, `GetPath()`, `STAIRS_RAILING_HEIGHT_OFFSET`, `STAIRS_RAILING_BASE_LEVEL_PARAM`, `Flipped`. Titik = mm/304.8.

## Hasil mentah
| Kasus | Hasil | bbox Z (min,max) | GetPath Z awal->akhir | offset | Flipped |
|---|---|---|---|---|---|
| A flat (0,0,0)->(0,5000,0) | OK 931 ms (pertama, termasuk warmup) | -0.0, 1100.0 | 0->0 | 0 | False |
| B sloped (0,0,0)->(0,5000,1000) | EXC ArgumentException | - | - | - | - |
| C mixed | EXC ArgumentException | - | - | - | - |
| D tilted arc | EXC ArgumentException | - | - | - | - |
| E horizontal arc (Z=0) | OK 52 ms | -0.0, 1100.0 | 0->0 | 0 | False |
| F helix 72 garis | EXC ArgumentException | - | - | - | - |
| G closed persegi datar | OK 50 ms, 4 kurva | -0.0, 1100.0 | 0->0 x4 | 0 | False |
| H below level (-500 -> +500, miring) | EXC ArgumentException | - | - | - | - |
| I offset 300 (B) | tidak bisa dibuat (B ditolak) | - | - | - | - |
| J setpath (A lalu SetPath jalur B) | Create A OK 45 ms; SetPath EXC ArgumentException | - | - | - | - |

Pesan exception (identik): "The curveLoop must be a single connected path, located on the same horizontal plane and defined using lines or arcs only. It also has to have maximum two curves meet in one end point."

### Probe tambahan (jalur datar pada Z konstan, karena B/H/I tidak bisa dibuat)
| Kasus | bbox Z | GetPath Z | offset |
|---|---|---|---|
| datar Z=+500 | 0, 1100 | 0->0 | 0 |
| datar Z=-500 | 0, 1100 | 0->0 | 0 |
| datar Z=+500, lalu offset 300 | 300, 1400 | 0->0 | 300 |
| datar Z=0, lalu offset 300 | 300, 1400 | 0->0 | 300 |
| rise 0,01 mm | OK, bbox 0..1100 | 0->0 | 0 |
| rise 0,1 mm | OK, bbox 0..1100 | 0->0 | 0 |
| rise 1 mm | EXC ArgumentException | - | - |
| Level baru di 2000 mm, jalur datar Z=2000 | OK; bbox relatif Level2 0..1100 (= 2000..3100 relatif Level1) | 0->0 relatif Level2 | 0 |
| idem, `SetPath` jalur datar Z=2500 | OK, tidak ada perubahan: bbox 0..1100, path 0 relatif Level2 | 0 | 0 |

Kesimpulan teknis: Z kurva input diabaikan sepenuhnya (jalur dipaksa ke bidang level); posisi Z railing = elevasi base level + `STAIRS_RAILING_HEIGHT_OFFSET`. Toleransi bidang horizontal antara 0,1 mm dan 1 mm. Tidak ada rumus Z-ABSOLUT/Z-RELATIF karena tidak ada kasus miring yang diterima (bbox naik 0 mm, kasus B ditolak).

## K default type
`GetDefaultElementTypeId(ElementTypeGroup.StairsRailingType)` = 399640 ("1000mm Exterior Railing").
RailingType (semua FamilyName "Railing", 21 tipe): 25223 1100mm; 25224 900mm; 25225 900mm Pipe; 139201 Glass Panel - Bottom Fill; 399640 1000mm Exterior Railing; 2485847 RAILING ROUND 2; 2485848 RAILING RECTANGULE 2; 2485849 RAILING ROUND 1; 2485850 RAILING RECTANGULE 1; 2492497..2492501 RAILING CUSTOM 1..5; 2492502 RAILING RECTANGULE3; 2492503 RAILING RECTANGULE 4; 2492504 RAILING RECTANGULE5; 2492505 RAILING KLASIK 1; 2492506 RAILING RECTANGULE 6; 2492681 RAILING SIMPLE; 2499221 RAILING GLASS.

## Ringkasan
- Busur miring (D) diterima: TIDAK. Jalur tertutup datar (G) diterima: YA. Helix (F): GAGAL (ditolak, bukan masalah waktu).
- OUTCOME: DATAR.
