# DID Steel (DirectShape) — Design

Tanggal: 2026-11-21. Menggantikan rencana Advance Steel `plans/2026-11-17-steel-plate-fasteners.md` (dihentikan: solve GH membuat Revit hang/crash 3 dari 4 kali, lihat memory steel-plate-rir-project).

## Maksud

User butuh detail baja (pelat, baut, angkur) dari Grasshopper ke Revit, tanpa crash. Data fabrikasi Advance Steel boleh hilang. Yang penting: bentuk benar, jumlah bisa di-schedule, dan stabil saat recompute.

## Tujuan

- 3 komponen di tab `DID`, panel `Struktur`: `DID Steel Plate RIR`, `DID Steel Bolts RIR`, `DID Steel Anchors RIR`.
- Semua elemen adalah **DirectShape** (API Revit biasa). Tidak ada `FabricationTransaction` dan tidak ada assembly Advance Steel.
- Pelat dibuat dari boundary poligon bebas (datar, miring, atau tegak; sisi lurus) dengan tebal, justifikasi, flip, dan lubang.
- Baut menembus satu atau beberapa pelat DID. Panjang grip dihitung dari pelat.
- Angkur dipasang di satu base plate DID, dengan panjang tanam di bawah pelat.
- Ukuran tampil di schedule lewat **nama tipe DirectShapeType** (mis. `DID PL 10`, `DID Bolt M16`, `DID Anchor M20 L400`).
- Recompute tanpa perubahan input tidak mengubah ElementId. Input yang berubah memperbarui elemen di tempat (`SetShape`) dengan ElementId yang sama.

## Bukan tujuan

- Data fabrikasi Advance Steel, sambungan pintar, dan ekspor NC/DSTV.
- Shear stud, fitur hole terpisah, dan las.
- Ulir atau bentuk baut detail. Bentuk cukup prisma heksagon + silinder.
- Baut yang otomatis melubangi pelat. Pelat melubangi dirinya sendiri lewat input `Holes`.

## Anti-tujuan

- Revit hang atau crash. Semua yang menyentuh API Steel Connections dilarang.
- Duplikat elemen saat recompute, atau elemen yang tertinggal saat wire dicabut.

## Keputusan (dari percakapan 2026-11-21)

- Jalan: komponen khusus di RirKit dengan backend DirectShape. Cluster `DID DirectShape Lengkap` tidak dipakai (hanya menerima Brep jadi).
- Pakai ulang Core lama dari commit `e992813` (`PlateOutline`, `FastenerFrame` beserta ujinya) dan desain input GH lama.

## Keputusan Claude (bisa dikoreksi)

- **Kategori**: Pelat → `OST_StructConnectionPlates`, baut → `OST_StructConnectionBolts`, angkur → `OST_StructConnectionAnchors`. Bila `DirectShape.IsValidCategoryId` menolak, pakai `OST_StructConnections`, lalu `OST_GenericModel`. Task 1 yang memastikan.
- **Proporsi baut** (mendekati ISO 4014/4032): kepala tinggi 0,625d dan lebar kunci 1,5d; mur tinggi 0,8d; ujung lebih 0,3d di bawah mur. Tidak ada ring.
- **Proporsi angkur**: ring persegi sisi 3d dan tebal 0,3d di atas pelat; mur 0,8d; ujung lebih 0,3d. Batang lurus sampai `Length` di bawah muka bawah pelat.
- **Default**: tebal pelat 10 mm; lubang Ø18 mm; baut Ø16; angkur Ø20, panjang 400 mm.
- **Data pelat** untuk baut/angkur disimpan di Extensible Storage pada pelat. Baut/angkur hanya menerima pelat buatan `DID Steel Plate RIR`.
- **Material**: input opsional, dipasang lewat `SolidOptions`.
- GUID komponen baru (bukan GUID Advance Steel lama), supaya file GH lama tidak salah memuat.

## Sisa untuk builder

Penamaan internal, pesan error, ikon (boleh pakai ulang PNG lama `SteelPlate/SteelBolts/SteelAnchors` dari `e992813`).

## Revisi 2026-11-21

Ukuran sampai ke schedule lewat Comments (schedule Structural Connection tidak punya field Type Name; lihat PRINSIP-RIR Finding 23). Nama type tetap diterapkan.
