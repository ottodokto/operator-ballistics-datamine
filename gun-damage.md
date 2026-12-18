# OPERATOR gun damage

Damage is not stored on the gun. Every round is a weapon-mod prefab (`AttachmentType` 1001) under `Assets/AddressableAssetsStripped/WeaponMods/`. The prefab records a caliber id, the loaded cartridge mass, and an `AmmoReferenceIndex` that points at a `Bullet`. The barrel (MCX, SPEAR, and the rest) only decides which of these cartridges it can chamber.

Two loads of the same caliber usually have different bullet indexes, so they are allowed to differ. A few loads share an index and therefore the same bullet.

The bullet itself holds the numbers that actually matter in a hit: `GoreLevel` (resolved through `EffectiveGoreDamage`), `LegacyGoreDamage`, `goreHeadshotMultiplier`, `armourPenetration`, `penetrationAmount`, `armorDamage`, `bluntDamageMultiplier`, `ballisticCoefficient`, `dragModel`, `Mass`, bleed and fracture chances, `RagdollImpactScale`. Those fields are not written into the addressable cartridge prefabs, and a scan of every addressable bundle found none of those field names. The per-load floats are on stripped `Bullet` assets, so the table below is identity and linkage, not a per-load damage sheet.

What the game does publish, in its own field tooltips, is a rough gore scale by cartridge family. That scale is what the limb and head pools are tuned against.

## How a hit spends gore

Limb gore pools: thigh 500, shin 300, foot 150, upper arm 350, forearm 200.

Each head gore zone has its own pool. A head hit spends `gore damage × goreHeadshotMultiplier` on the zone nearest the impact. The tooltip notes that a multiplier of 2 keeps a headshot about as fast as the old shared head pool, because zones no longer share one pool.

Speed loss scales the hit: `(impact speed / muzzle speed) ^ exponent`. Exponent 2 is kinetic energy, 1 is linear, 0 ignores speed. A round that has slowed down, or already passed through something, arrives weaker.

Designer gore-damage scale (limb tooltip): 9mm 6, 5.56 35, 7.62x51 85, .338 260, .50 BMG 500. The head-zone tooltip uses a slightly different set: 9mm 6, 5.56 15–35, 7.62x51 85, .338 340, .50 BMG 600. 0 never cuts. -1 means the bullet has no explicit gore damage and falls back to its Gore Level.

Hits to empty a thigh (500) at full speed, using the limb scale: 9mm about 84, 5.56 about 15, 7.62x51 about 6, .338 about 2, .50 BMG 1. A shin (300) or forearm (200) goes faster. Spread across separate head zones takes more hits than one shared pool did.

Ragdoll shove, as a multiple of the tuned push: 9mm 0.6, 5.45/5.56 0.9, 7.62x39 1, 7.62x51 1.3, .338 1.8, .50 BMG 2.5.

Armor is a penetration check, not a health bar. Surface resistance runs from 0 to 5, and the bullet's `armourPenetration` has to exceed it while the plate is in good condition. Named plate tiers in the UI are Level IIIA soft, Level III, Level III+, and Level IV. Those tiers were not extracted as numbers.

6mm ARC and 6.8x51 are not given a gore number in those tooltips. 6.8x51 is its own caliber (Hybrid), not an alias of 7.62x51 / .308.

Typical ballistic coefficients from the coefficient tooltip (designer examples, not the values saved on each bullet): G1 — 00 buck 0.04, 9mm 0.14, .45 ACP 0.19, 7.62x39 0.27, 5.56 0.30, 7.62x51 0.40, .338 Lapua 0.65. G7 — 5.56 0.15, 5.45 0.17, 7.62x51 0.20, 6mm ARC 0.27, .338 Lapua 0.33–0.40.

## Caliber ids

Serialized `Caliber` on the cartridge prefab. Names are the enum tokens next to the prefab that carries that id.

| Id | Caliber |
|----|---------|
| 1 | 5.56x45 NATO |
| 2 | .300 Blackout |
| 3 | 7.62x39 |
| 4 | 5.45x39 |
| 5 | 6.8x51 Hybrid |
| 6 | 6mm ARC |
| 100 | 7.62x51 / .308 |
| 101 | 7.62x54mmR |
| 102 | 8.6 Blackout |
| 103 | .338 Lapua |
| 104 | .338 Norma |
| 200 | 9x19 |
| 201 | .45 ACP |
| 202 | 4.6x30 |
| 300 | 12 gauge |
| 301 | 40x46mm |
| 302 | .50 BMG |

## Every cartridge

Mass is the loaded cartridge, in grams (`Weight` on the prefab, stored in kilograms). Bullet index is `AmmoReferenceIndex`. Same index means the same bullet asset.

| Cartridge | Caliber | Mass (g) | Bullet index |
|-----------|---------|----------|--------------|
| 556x45mm M855 | 5.56x45 | 12.3 | 19 |
| 556x45mm M855A1 | 5.56x45 | 12.3 | 20 |
| 556x45mm M856 Tracer | 5.56x45 | 12.4 | 32 |
| 556x45mm M856A1 Tracer | 5.56x45 | 12.4 | 28 |
| 556x45mm M995 | 5.56x45 | 11.7 | 21 |
| 556x45mm 77gr OTM MK262 | 5.56x45 | 13.2 | 18 |
| 300 BLK AP | .300 BLK | 15.5 | 13 |
| 300 BLK HP | .300 BLK | 14.5 | 14 |
| 762x39 BP | 7.62x39 | 16.3 | 22 |
| 762x39 PS | 7.62x39 | 16.3 | 23 |
| 762x39 T-45M1 gzh | 7.62x39 | 16.1 | 31 |
| 545x39 BS | 5.45x39 | 11.2 | 30 |
| 545x39 BT | 5.45x39 | 10.2 | 30 |
| 545x39 HP | 5.45x39 | 10.6 | 30 |
| 545x39 T | 5.45x39 | 10.3 | 30 |
| 545x39 PS | 5.45x39 | 10.5 | 17 |
| 6.8x51mm Hybrid | 6.8x51 | 22.0 | 2 |
| 6.8x51mm Hybrid Tracer | 6.8x51 | 22.0 | 27 |
| 6mm ARC 108 gr ELD Match | 6mm ARC | 16.1 | 40 |
| 762x51mm M62 Tracer | 7.62x51 | 24.8 | 29 |
| 762x51mm M80 | 7.62x51 | 25.4 | 24 |
| 762x51mm M993 | 7.62x51 | 23.5 | 25 |
| 762x54mmR PS | 7.62x54mmR | 21.8 | 26 |
| 762x54mmR T-46M | 7.62x54mmR | 22.0 | 33 |
| 8.6 BLKOUT 350gr HP | 8.6 BLK | 33.6 | 3 |
| 8.6 BLKOUT AP | 8.6 BLK | 30.0 | 4 |
| 338 Lupua AP | .338 Lapua | 44.4 | 15 |
| 338 Lupua ELD Precision Tracer | .338 Lapua | 46.6 | 16 |
| 338 Norma Magnum SIG FMJ | .338 Norma | 45.0 | 34 |
| 9x19 AP | 9x19 | 10.5 | 5 |
| 9x19 FMJ Red Tracer | 9x19 | 11.6 | 6 |
| 9x19 FMJ | 9x19 | 11.6 | 7 |
| 9x19 HST HP | 9x19 | 13.9 | 8 |
| 45 ACP HP | .45 ACP | 21.2 | 9 |
| 45 ACP FMJ Tracer | .45 ACP | 21.5 | 35 |
| 45 ACP FMJ | .45 ACP | 21.5 | 36 |
| 45 ACP VBR AP | .45 ACP | 16.0 | 37 |
| 4.6x30mm AP SX | 4.6x30 | 6.4 | 0 |
| 4.6x30mm FMJ | 4.6x30 | 6.5 | 1 |
| 4.6x30mm HP | 4.6x30 | 6.3 | 1 |
| 12 Gauge AP SLUG | 12 gauge | 40.0 | 10 |
| 12 Gauge Buckshot | 12 gauge | 41.0 | 11 |
| 12 Gauge Flechette | 12 gauge | 36.0 | 12 |
| 40x46mm M433E1 HEDP | 40x46mm | 230.0 | 38 |
| 40x46mm M441 HE | 40x46mm | 228.2 | 39 |
| 50 BMG M2AP | .50 BMG | 117.4 | 41 |
| 50 BMG M20 API-T | .50 BMG | 111.3 | 42 |

## What that says about the AR calibers

Among 5.56, 6mm ARC, 7.62x39, 7.62x51, and 6.8x51, the only family with a published gore number well above 5.56 is 7.62x51 (85 vs 35). 7.62x39 is only called out for ragdoll shove (1.0, between 5.56 at 0.9 and 7.62x51 at 1.3), not for gore. 6mm ARC and 6.8x51 each have their own bullet indexes, so they are not copies of 5.56 or 7.62x51, but their gore, penetration, and coefficient are not in the tooltips or the cartridge prefabs.

Inside one caliber the index still changes per load: 5.56 is six different bullets (18, 19, 20, 21, 28, 32), 7.62x51 is three (24, 25, 29), 7.62x39 is three (22, 23, 31), 6.8x51 is two (2 and 27). The shared-index cases are 5.45 BS / BT / HP / T (all bullet 30, with PS on 17) and 4.6x30 FMJ / HP (both bullet 1, with AP SX on 0).
