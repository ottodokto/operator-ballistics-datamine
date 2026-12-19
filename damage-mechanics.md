# OPERATOR Character Damage, Overflow, Armor, Barriers, Caliber & Barrel Length

Findings traced directly from `GameAssembly.dll` (IL2CPP disassembly), `global-metadata.dat`, and the Unity asset files (`sharedassets0.assets`, `sharedassets1.assets`, `globalgamemanagers.assets`). Pairs with [gun-damage.md](gun-damage.md).

---

## 1. End-to-End Damage Pipeline (`BulletInstance.ProcessBullet`)

When a projectile step hits a collider (`BulletInstance.Travel` → `CastStep` → `ProcessBullet`):

1. **Speed fraction** is recorded for gore scaling: `speedFraction = currentSpeed / initialSpeed` (clamped `[0, 1]`).
2. **Armor check** (if the hit collider has an `Armour` component):
   - Armor penetration vs. `ArmourRating` and current durability is resolved (see Section 3).
   - If the round is **stopped**, `BulletInstance.damage` is replaced by `RoundToInt(damage * _bluntDamageMultiplier)`, `armourPenetration` is set to `0`, and the bullet retires after applying blunt damage.
   - Regardless of penetration or stop, plate durability is reduced by `bullet.armorDamage * plate.armourDamageMultiplier`.
3. **Barrier / Ricochet check** (if not hitting armor, or after resolving armor):
   - `Richochet(surface)` runs if `speed >= 100` and impact angle is between `minRicochetAngle` (45° on all rounds) and `90°`.
   - If the round **penetrates** a surface (see Section 4), `speed`, velocity, and `penetrationAmount` are divided by `surface.speedReduction`, and trajectory is randomly deflected up to `surface.penetrationDeflection` degrees.
4. **Character hit** (if the collider belongs to a `Health` component and isn't op-room/spawn protected):
   - **Fragmentation roll** (only if the round penetrated armor or hit unarmored):
     - If `Random.value < bullet.fragmentationChance`, bonus fragmentation damage is `bullet.damage * Random.Range(0, bullet.maxFragmentationMultiplier)`.
     - If stopped by armor (`r13b == 0`), fragmentation bonus is forced to `0`.
   - **Arm multiplier** (player/direct tag path, `LArm`/`RArm`):
     - `finalDamage = RoundToInt(damage * armDamageMultiplier) + RoundToInt(fragDamage)` (note: all standard player rounds have `armDamageMultiplier = 1.0`; only `GenericBullet` uses `1.8`).
   - **AI path (`Health.ProcessAIDamage`)**:
     - Sends `damage + fragDamage` to `ApplyHitDamageServer` → `Health.TakeDamage` (and applies limb/head gore via `Gore.GetGoreDamage`).
   - **Bleeding & Fracture**:
     - On penetration/unarmored hit: rolls `Random.Range(0, 100) < HeavyBleedChance` (applies bleed of `10` dmg/tick), else `< bleedChance` (applies `RoundToInt(bleedDamage)`).
     - Rolls `Random.Range(0, 100) < FractureChance` → `CMD_Fracture` on the hit body part.

> **Important:** `BulletInstance.damage` is **not** reduced by flight distance / aerodynamic drag or by passing through a barrier. Only **armor stops** (blunt multiplier) and **ricochets** (`angle / 270`) reduce HP damage. Aerodynamic drag and barrier speed loss *do* reduce **gore damage** (`(impactSpeed / muzzleSpeed) ^ goreSpeedFalloff`), ricochet eligibility (`speed >= 100`), and further barrier penetration (`penetrationAmount`).

---

## 2. Character HP Pools, Lethality & Limb Overflow (`Health`)

### Authored HP Pools & Cross-Damage Multipliers

| Profile (Asset Source) | Head | Chest | Stomach | LArm / RArm | LLeg / RLeg | `ArmsDamageCross` | `StomachDamageCross` | `LegsDamageCross` |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| `Health..ctor` (code defaults) | 35 | 80 | 85 | 45 | 55 | 0.05 | 0.60 | 0.40 |
| **Bot** (`sharedassets1.assets`, `pathId=64174`) | **35** | **65** | **50** | **25** | **60** | **0.05** | **0.85** | **0.25** |
| **Player** (`sharedassets1.assets`, `pathId=73128`) | **35** | **90** | **85** | **90** | **65** | **0.15** | **0.75** | **0.60** |

### How Overflow ("Cross-Damage") Works (`Health.TakeDamageServer` → `Health.ProcessCrossDamage`)

`TakeDamageServer` runs `ProcessCrossDamage` **before** subtracting damage from the struck limb, so any damage exceeding the limb's remaining HP overflows immediately:

| Struck Part | Trigger Condition | Overflow Formula | Destination Part | Side Effect |
|---|---|---|---|---|
| **LArm / RArm** | `limbHP - damage < 0` | `(damage - limbHP) × ArmsDamageCross` | **Chest** | — |
| **LLeg / RLeg** | `limbHP - damage < 0` | `(damage - limbHP) × LegsDamageCross` | **Stomach** | `SendStopRunToOwner()` (disables sprinting) |
| **Stomach** | `stomachHP - damage <= 0` | `(damage - stomachHP) × StomachDamageCross` | **Chest** | Preserves original `crossedDamage` source if already crossed |

Because `ProcessCrossDamage` calls `Health.TakeDamage` **recursively**, leg damage cascades through **two** hops once both the leg and stomach are blacked (0 HP):

$$\text{Leg} \xrightarrow{\times \text{LegsDamageCross}} \text{Stomach} \xrightarrow{\times \text{StomachDamageCross}} \text{Chest}$$

- **Effective blacked-limb → Chest transfer rate:**
  - **Bot:** Arm → Chest = **5%**, Stomach → Chest = **85%**, Leg → Stomach → Chest = `0.25 × 0.85` = **21.25%**.
  - **Player:** Arm → Chest = **15%**, Stomach → Chest = **75%**, Leg → Stomach → Chest = `0.60 × 0.75` = **45.0%**.

### Death Conditions (`Health.ApplyDamage`)

- **Direct / overflow hit (non-bleeding):**
  - **Head:** kills at `HeadHP <= 1.0` (strictly `1.0f`, not `0.0f`!).
  - **Chest:** kills at `ChestHP <= 0.0`.
  - **Stomach, Arms, Legs:** never kill directly; they only kill by overflowing into Chest (or via gore dismemberment / `SERVER_DieFromGore`).
- **Bleeding (`shooterID == -3`):**
  - Overflow damage has a minimum floor of `1.0` (`max(1, overflow × crossMult)`).
  - Uncrossed bleed ticks on Head/Chest do not trigger instant-death at 0; bleeding kills once `TotalHP <= 0`.

---

## 3. Armor & Plates (`Armour`, `ArmourRating`, `GearPlates`, `BulletInstance.GetPenChance`)

### Numeric `ArmourRating` Scale (`BulletInstance..cctor`)

| `ArmourRating` Enum | Numeric Resistance |
|---|---:|
| `LVL_One` | 1.0 |
| `LVL_Two` | 1.5 |
| `LVL_TwoA` | 2.0 |
| `LVL_ThreeA` | 2.5 |
| `LVL_Three` | 3.0 |
| `LVL_ThreePlus` | 3.5 |
| `LVL_Four` | 4.0 |
| `LVL_Five` | 4.5 |
| `LVL_Six` | 5.0 |

### Player Vest Plate Presets (`AttachmentSystem.Characters.GearPlates..cctor`)

| Plate Option | Rating Enum | Resistance | Durability | `BluntDamageMultiplier` | `ArmourDamageMultiplier` | Weight |
|---|---|---:|---:|---:|---:|---:|
| None | `LVL_One` (unfitted) | 0 | 0 | 1.00 | 1.00 | 0.0 |
| **Level IIIA soft armour** | `LVL_ThreeA` | **2.5** | 80 | 0.90 | 0.40 | 2.0 |
| **Level III plates** | `LVL_Three` | **3.0** | 100 | 0.85 | 0.40 | 3.5 |
| **Level III+ plates** | `LVL_ThreePlus` | **3.5** | 120 | 0.80 | 0.40 | 5.0 |
| **Level IV plates** | `LVL_Four` | **4.0** | 140 | 0.75 | 0.40 | 7.0 |

### Helmets vs. Body Armor (`CharacterSettings.Equip`, `GearItem`)

Mechanically, helmets and vest plates **both use the exact same `Armour` component** and run through the exact same `BulletInstance.ProcessBullet` → `GetPenChance` / blunt / durability-loss logic. However, they differ sharply in **stats, stat source, and practical lethality**:

| Aspect | Body Armor (`CharacterSettings.bodyPlate`) | Helmets (`CharacterSettings.helmet`) |
|---|---|---|
| **Stat source** | Chosen `GearPlates.Plate` preset (`IIIA`, `III`, `III+`, `IV`) | Authored directly on each helmet's `GearItem` asset |
| **Max protection** | Up to **Level IV (`4.0`)** | Caps at **Level IIIA (`2.5`)** (no rifle-rated player helmet) |
| **Blunt multiplier** | `0.90` (IIIA) down to `0.75` (IV) | **`1.00` on every helmet** (full bullet blunt factor) |
| **Durability & wear** | `80–140` dur, uniform `0.40` armor-damage mult | `30–60` dur, model-specific `0.38–0.65` armor-damage mult |
| **Blunt lethality** | Chest has `65–90 HP` → stops usually survive blunt | Head has `35 HP` (kills at `<= 1.0 HP`) → high-blunt stops can still 1-tap (e.g., **9x19 AP** `72 × 0.50 × 1.00 = 36` blunt kills through a fresh IIIA helmet!) |
| **Coverage** | Protects vest plate colliders | Only protects where the helmet collider sits (exposed face/jaw bypasses helmet completely) |

#### Extracted Player Helmet Stats (`sharedassets1.assets`, `GearItem`)

| Helmet | Rating | Resistance | Durability | `BluntDamageMultiplier` | `ArmourDamageMultiplier` | Effective Dur (`Dur / Mult`) |
|---|---|---:|---:|---:|---:|---:|
| **Ops-Core FAST MT Super High Cut** | `LVL_ThreeA` | 2.5 | 55 | 1.00 | 0.38 | **144.7** |
| **IHIPS US ARMY** | `LVL_ThreeA` | 2.5 | 55 | 1.00 | 0.45 | **122.2** |
| **Ops-Core FAST XP Ballistic Helmet** | `LVL_ThreeA` | 2.5 | 60 | 1.00 | 0.55 | **109.1** |
| **Crye Airframe** | `LVL_ThreeA` | 2.5 | 45 | 1.00 | 0.60 | **75.0** |
| **Team Wendy EXFIL** | `LVL_ThreeA` | 2.5 | 40 | 1.00 | 0.55 | **72.7** |
| **ATE HHV Ballistic Helmet** | `LVL_ThreeA` | 2.5 | 30 | 1.00 | 0.65 | **46.2** |
| **MICH Low Cut** | `LVL_One` *(quirk)* | **1.0** | 45 | 1.00 | 0.60 | **75.0** |

*(Note: Bot `Armour` components authored in `sharedassets1.assets` default to `bluntDamageMultiplier = 0.15`, `armourDamageMultiplier = 0.40`, with ratings like `LVL_ThreeA (dur 25 or 80)` and `LVL_Three (dur 120)`.)*

### Penetration Formula (`BulletInstance.GetPenChance`)

Let $d = \operatorname{clamp}\!\left(\frac{\text{durability}}{\text{maxDurability}},\, 0,\, 1\right)$, $P = \text{bullet.armourPenetration}$, and $R = \text{ratingFloat}$:

$$
P_{\text{pen}}(d, P, R) = \begin{cases}
1 & \text{if } d \le 0 \;\lor\; R \le 0 \;\lor\; P \ge R \\[6pt]
0 & \text{if } d > 0.5 \;\land\; P < R \\[6pt]
\operatorname{lerp}\!\left(b(P, R),\, 0.95,\, \frac{0.5 - d}{0.45}\right) & \text{if } 0.05 < d \le 0.5 \;\land\; R - 0.5 \le P < R \\[6pt]
1 - 0.05 \cdot \frac{d}{0.05} & \text{if } 0 < d \le 0.05 \;\land\; R - 0.5 \le P < R \\[6pt]
1 - \operatorname{clamp}\!\left(\frac{d}{0.05},\, 0,\, 1\right) & \text{if } 0 < d \le 0.5 \;\land\; P < R - 0.5
\end{cases}
$$

where the close-tier base chance at $d = 0.5$ is:

$$
b(P, R) = 0.5 \cdot \operatorname{clamp}\!\bigl(2\,(P - (R - 0.5)),\, 0,\, 1\bigr)
$$

- **Guaranteed penetration ($100\%$):** When $P \ge R$, `ProcessBullet` takes a fast path with no roll and halves the fallback `penetrationAmount` divisor ($\times 0.5$).
- **Guaranteed stop ($0\%$):** Above $50\%$ durability ($d > 0.5$), a plate **always** stops any round with $P < R$.
- **Under-tiered ($P < R - 0.5$):** Remains **$0\%$** until durability drops below $5\%$, then ramps linearly $0\% \to 100\%$ as $d: 0.05 \to 0$.

### Blunt Damage & Durability Loss

- **Blunt damage (when stopped by a plate with $\text{durability} > 0$):**

$$
\text{dmg}_{\text{blunt}} = \operatorname{RoundToInt}\!\left(\text{dmg} \cdot \text{bullet.bluntDamageMultiplier} \cdot \text{plate.bluntDamageMultiplier}\right)
$$

  Fragmentation is zeroed and no bleed roll occurs (fracture roll still executes).
- **Plate durability loss (every hit, pen or stop):**

$$
\text{durability}' = \max\!\bigl(0,\; \text{durability} - \text{bullet.armorDamage} \cdot \text{plate.armourDamageMultiplier}\bigr)
$$

---

## 4. Barriers & Ricochet (`SurfaceInformation`, `ProcessBullet`, `Richochet`)

### Extracted `SurfaceInformation` Table (`sharedassets0.assets` & `sharedassets1.assets`)

| Surface | `penetrationResistance` | `speedReduction` | `penetrationDeflection` (°) | `ricochetMultiplier` | `ricochetDeflection` |
|---|---:|---:|---:|---:|---:|
| Paper | 0.0 | 1.00 | 0.0 | 0.000 | 0.00 |
| Carpet | 0.2 | 1.05 | 0.3 | 0.035 | 0.20 |
| Wood | 0.5 | 1.10 | 5.0 | 0.200 | 0.20 |
| Glass | 0.5 | 1.10 | 0.5 | 0.000 | 0.20 |
| Grass / Gravel | 0.5 | 1.10 | 5.0 | 0.200 | 0.20 |
| Mud / Sand | 0.5 | 1.10 | 5.0 | 0.100 | 0.20 |
| Water | 0.5 | 1.10 | 5.0 | 0.300 | 0.20 |
| Metal / Metal Quiet | 0.5 | 1.10 | 5.0 | 1.000 | 0.20 |
| Default | 0.5 | 1.50 | 3.0 | 0.500 | 0.50 |
| Flesh | 0.5 | 2.00 | 1.0 | 0.000 | 0.40 |
| Brick | 0.5 | 3.00 | 12.0 | 0.100 | 0.75 |
| Concrete | 0.8 | 3.50 | 14.17 | 0.200 | 0.882 |
| Dirt | 3.0 | 4.00 | 13.13 | 0.200 | 0.60 |

### Barrier Penetration Rules (`BulletInstance.ProcessBullet`)

1. **Penetration probability** (non-armor surface with $R_{\text{surf}} = \text{surface.penetrationResistance} > 0$):

$$
P_{\text{barrier}} = \min\!\left(1,\; \left(\frac{P}{R_{\text{surf}}}\right)^{2}\right)
$$

   (Note: $R_{\text{surf}}$ is on the same scale as `armourPenetration`, so most rifle/pistol rounds have $P \ge 1.0$, guaranteeing penetration on every surface except Dirt at $3.0$.)
2. **Exit thickness check:**
   - The bullet projects forward by `penetrationAmount` (in meters) and raycasts backward against the struck collider to find the exit point.
   - If the exit point is found, the bullet resumes `0.001 m` past the exit; otherwise it steps `0.05 m` forward from impact.
3. **Post-penetration penalties:**
   - $\text{penetrationAmount}' = \frac{\text{penetrationAmount}}{\text{speedReduction}}$ (retires if $< 0.01\text{ m}$).
   - $v' = \frac{v}{\text{speedReduction}}$, with velocity direction randomly rotated by $\theta \sim \mathcal{U}(0,\, \text{penetrationDeflection})$ degrees around a random axis.
   - Tracer is detached (`ReleaseTracer`).
   - **HP damage (`BulletInstance.damage`) is NOT reduced by barrier penetration**—only gore damage (via speed loss) and subsequent penetration depth are reduced.
- **Layer mask & foliage/trees:** `GameManager.clientLayerMask = 0x1011` (Layers `0 Default`, `4 Water`, `12 Hitbox`; `nonClientLayerMask = 0x1051` adds `6 LocalPlayer`). Bullets ignore Layer `10 BotVisionBlocker` and non-collider grass/bushes, but **Terrain tree trunk `CapsuleCollider`s** (e.g., `Pine 004–007`, $r = 0.20\text{–}0.35\text{ m}$ before scaling) and static tree/branch/fence props sit on Layer `0`. Grazing one triggers $3^\circ\text{–}13.13^\circ$ random deflection and detaches the tracer (`ReleaseTracer`). Because bullets spawn from the physical muzzle with height-over-bore, tight peeks past trunks or fences can clip a Layer `0` collider even with a clear sight picture.

### Ricochet Rules (`BulletInstance.Richochet`)

- Requires $v \ge 100\text{ m/s}$, $n_{\text{ric}} < 3$, and $\theta_{\min} \le \theta \le 90^\circ$ where $\theta = \angle(-\hat{v},\, \hat{n})$.
- Effective chance (rolled against $0\text{..}100$):

$$
P_{\text{ric}} = \text{bullet.ricochetChance} \cdot \text{surface.ricochetMultiplier} \cdot 0.5^{\,n_{\text{ric}}}
$$

- On ricochet (at most $\frac{1}{3}$ damage at $90^\circ$):

$$
v' = v \cdot \frac{\theta}{270}, \qquad \text{penetrationAmount}' = \text{penetrationAmount} \cdot \frac{\theta}{270}, \qquad \text{dmg}' = \operatorname{RoundToInt}\!\left(\text{dmg} \cdot \frac{\theta}{270}\right)
$$

---

## 5. Caliber & Extracted Per-Load `Bullet` Stats

### What `Caliber` Actually Controls
`AttachmentSystem.Weapons.Caliber` is used only for:
1. Magazine / barrel chambering compatibility (`WeaponAttachmentRoot.get_CurrentCaliber`).
2. Recoil/camera kick multiplier via `Calibers.Kick(caliber)`:
   - `4.6x30`: 0.5 | `9x19`: 0.75 | `5.45x39` / `.45 ACP`: 0.9 | `5.56x45`: 1.0 | `.300 BLK`: 1.1 | `6mm ARC`: 1.2 | `7.62x39`: 1.25 | `6.8x51` / `7.62x51`: 1.6 | `7.62x54R`: 1.7 | `8.6 BLK`: 1.8 | `12ga` / `40mm`: 2.0 | `.338 Lapua` / `.338 Norma`: 2.2 | `.50 BMG`: 12.0.

All actual ballistic and damage values live on the `Bullet` prefabs in `sharedassets0.assets` and `sharedassets1.assets` (not stripped from the build):

| Bullet Prefab | Speed (m/s) | Drag | BC | Damage | ArmPen | ArmDmg | Blunt | PenAmt (m) | FragCh / Max | GoreDmg (HS×) | RagSc | Bleed% / Hvy% / Dmg | Frac% |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---|---:|---:|---|---:|
| **4.6x30mm FMJ** | 680 | G1 | 0.180 | 55 | 2.80 | 10 | 0.11 | 0.35 | 0.15 / 0.20 | 6 (2×) | 0.8 | 48 / 2 / 1 | 13 |
| **4.6x30mm AP-SX** | 680 | G1 | 0.175 | 42 | 3.26 | 14 | 0.07 | 0.50 | 0.15 / 0.30 | 4 (2×) | 0.8 | 37 / 2 / 0.5 | 9 |
| **9x19 HST HP** | 365 | G1 | 0.140 | 145 | 1.18 | 0.5 | 0.01 | 0.50 | 0.12 / 0.00 | 8 (2×) | 0.5 | 92 / 10 / 6 | 45 |
| **9x19 FMJ** | 410 | G1 | 0.140 | 95 | 1.70 | 1 | 0.05 | 0.30 | 0.90 / 0.00 | 6 (2×) | 0.5 | 84 / 10 / 4 | 35 |
| **9x19 FMJ Red Tracer** | 410 | G1 | 0.130 | 95 | 1.70 | 1 | 0.05 | 0.30 | 0.90 / 0.00 | 6 (2×) | 0.5 | 81 / 10 / 4 | 36 |
| **9x19 AP** | 392 | G1 | 0.120 | 72 | 2.45 | 8 | 0.50 | 0.40 | 0.10 / 0.30 | 4 (2×) | 0.5 | 73 / 10 / 3 | 15 |
| **.45 ACP HP** | 253 | G1 | 0.170 | 170 | 1.20 | 7 | 0.02 | 0.30 | 0.90 / 0.50 | 14 (2×) | 1.0 | 94 / 25 / 8 | 55 |
| **.45 ACP FMJ** | 292 | G1 | 0.195 | 132 | 2.01 | 12 | 0.02 | 0.40 | 0.90 / 0.50 | 10 (2×) | 1.0 | 94 / 10 / 7 | 75 |
| **.45 ACP FMJ Tracer** | 292 | G1 | 0.180 | 132 | 2.01 | 12 | 0.02 | 0.40 | 0.90 / 0.50 | 10 (2×) | 1.0 | 91 / 13 / 7 | 75 |
| **.45 ACP VBR AP** | 299 | G1 | 0.150 | 105 | 2.52 | 12 | 0.02 | 0.45 | 0.90 / 0.50 | 8 (2×) | 1.0 | 84 / 10 / 5.5 | 60 |
| **5.45x39 T** *(also BS/BT/HP)* | 860 | G7 | 0.150 | 83 | 2.51 | 5 | 0.08 | 0.40 | 0.15 / 0.20 | 13 (2×) | 1.0 | 83 / 10 / 3 | 37 |
| **5.45x39 PS** | 890 | G7 | 0.168 | 75 | 2.80 | 14 | 0.20 | 0.45 | 0.15 / 0.30 | 16 (2×) | 1.0 | 80 / 10 / 2 | 33 |
| **5.56x45 77gr OTM MK262** | 838 | G7 | 0.190 | 139 | 2.35 | 3 | 0.08 | 0.50 | 0.20 / 0.25 | 26 (2.5×) | 1.0 | 83 / 10 / 3 | 34 |
| **5.56x45 M856 Tracer** | 870 | G7 | 0.140 | 92 | 2.35 | 6 | 0.12 | 0.50 | 0.15 / 0.00 | 15 (2×) | 1.0 | 79 / 10 / 3 | 21 |
| **5.56x45 M855** | 922 | G7 | 0.151 | 95 | 2.60 | 8 | 0.20 | 0.50 | 0.15 / 0.00 | 19 (2×) | 1.0 | 77 / 10 / 3 | 18 |
| **5.56x45 M856A1 Tracer** | 940 | G7 | 0.140 | 87 | 3.10 | 12 | 0.22 | 0.50 | 0.15 / 0.00 | 16 (2×) | 1.0 | 76 / 10 / 3 | 18 |
| **5.56x45 M855A1** | 980 | G7 | 0.151 | 84 | 3.55 | 14 | 0.25 | 0.50 | 0.15 / 0.00 | 14 (2×) | 1.0 | 75 / 10 / 3 | 16 |
| **5.56x45 M995** | 1030 | G7 | 0.135 | 62 | 3.90 | 38 | 0.40 | 0.75 | 0.05 / 0.00 | 6 (2×) | 1.0 | 73 / 10 / 3 | 15 |
| **.300 BLK (7.62x35) HP** | 662 | G1 | 0.290 | 167 | 2.60 | 2 | 0.06 | 0.50 | 0.50 / 0.50 | 48 (2×) | 1.1 | 94 / 25 / 5 | 47 |
| **.300 BLK (7.62x35) AP** | 635 | G1 | 0.300 | 92 | 3.75 | 25 | 0.20 | 0.60 | 0.15 / 0.20 | 28 (2×) | 1.1 | 68 / 10 / 3 | 22 |
| **6mm ARC 108gr ELD Match** | 838 | G7 | 0.270 | 136 | 3.10 | 20 | 0.60 | 1.20 | 0.15 / 0.00 | 38 (2.5×) | 1.2 | 76 / 9 / 4 | 22 |
| **6.8x51mm Copper** | 945 | G7 | 0.200 | 144 | 3.35 | 36 | 0.65 | 1.20 | 0.15 / 0.00 | 36 (3×) | 1.2 | 82 / 10 / 4 | 22 |
| **6.8x51mm Copper Tracer** | 945 | G7 | 0.190 | 144 | 3.35 | 36 | 0.65 | 1.20 | 0.15 / 0.00 | 36 (3×) | 1.2 | 24 / 10 / 4 | 82 |
| **7.62x39 PS** | 700 | G1 | 0.275 | 96 | 2.60 | 13 | 0.20 | 0.45 | 0.35 / 0.30 | 45 (2×) | 1.1 | 83 / 10 / 6 | 42 |
| **7.62x39 BP** | 730 | G1 | 0.265 | 76 | 3.10 | 22 | 0.35 | 0.55 | 0.15 / 0.20 | 34 (2×) | 1.1 | 83 / 10 / 4 | 26 |
| **7.62x51 M80** | 850 | G7 | 0.200 | 171 | 2.80 | 20 | 0.25 | 0.60 | 0.20 / 0.30 | 85 (2×) | 1.3 | 33 / 15 / 4 | 83 |
| **7.62x51 M62 Tracer** | 838 | G7 | 0.185 | 165 | 3.00 | 20 | 0.25 | 0.60 | 0.20 / 0.30 | 85 (2×) | 1.3 | 88 / 10 / 4 | 38 |
| **7.62x51 M993** | 850 | G7 | 0.180 | 147 | 4.10 | 31 | 0.30 | 1.00 | 0.15 / 0.30 | 64 (2×) | 1.3 | 83 / 10 / 4 | 33 |
| **7.62x54R PS** | 875 | G7 | 0.200 | 177 | 3.20 | 20 | 0.25 | 0.75 | 0.30 / 0.40 | 95 (1.5×) | 1.3 | 82 / 10 / 4 | 49 |
| **7.62x54R T-46M** | 800 | G7 | 0.185 | 147 | 2.77 | 15 | 0.25 | 0.75 | 0.30 / 0.40 | 95 (1.5×) | 1.3 | 86 / 25 / 6.5 | 56 |
| **8.6 BLK 350gr HP** | 320 | G1 | 0.600 | 376 | 2.25 | 4 | 0.03 | 0.40 | 0.15 / 0.00 | 366 (2×) | 1.4 | 98 / 0 / 40 | 68 |
| **8.6 BLK AP** | 730 | G1 | 0.450 | 176 | 3.85 | 14 | 0.20 | 0.60 | 0.15 / 0.00 | 82 (2×) | 1.4 | 95 / 10 / 7 | 55 |
| **.338 Norma Magnum FMJ** | 810 | G7 | 0.360 | 299 | 3.70 | 33 | 0.40 | 0.50 | 0.15 / 0.00 | 340 (2×) | 1.6 | 93 / 10 / 12 | 53 |
| **.338 Lapua ELD** | 846 | G7 | 0.397 | 315 | 3.10 | 35 | 0.43 | 1.00 | 0.25 / 0.50 | 364 (2×) | 1.6 | 91 / 10 / 12 | 82 |
| **.338 Lapua AP** | 869 | G7 | 0.330 | 277 | 4.30 | 62 | 0.50 | 0.50 | 0.05 / 0.50 | 195 (2×) | 1.6 | 98 / 10 / 10 | 68 |
| **12ga Buckshot (×8 BB)** | 405 | G1 | 0.040 | 66/pellet | 1.00 | 1 | 0.20 | 0.50 | 0.25 / 0.30 | 38 (2×) | 0.8 | 39 / 5 / 0.5 | 32 |
| **12ga Flechette (×8)** | 320 | G1 | 0.075 | 74/dart | 2.10 | 14 | 0.10 | 0.50 | 0.25 / 0.30 | 36 (2×) | 1.0 | 46 / 11 / 1 | 36 |
| **12ga AP Slug** | 275 | G1 | 0.120 | 210 | 3.25 | 45 | 0.50 | 0.50 | 0.30 / 0.30 | 320 (2×) | 1.6 | 97 / 35 / 7 | 66 |
| **.50 BMG M2AP** | 865 | G7 | 0.331 | 411 | 5.00 | 183 | 0.75 | 1.50 | 0.02 / 0.17 | 600 (2×) | 2.2 | 98 / 57 / 55 | 83 |
| **.50 BMG M20 API-T** | 888 | G7 | 0.331 | 388 | 5.00 | 197 | 0.75 | 1.75 | 0.02 / 0.17 | 650 (2×) | 2.4 | 98 / 64 / 55 | 83 |
| **40x46mm M433E1 / M441** | 76 | G1 | 0.145 | 149 | 2.00 | 50 | 0.50 | 0.05 | 0.15 / 0.00 | 1500 (2×) | 2.0 | 99 / 0 / 22 | 15 |

*(Notable quirks in the authored assets: `6.8x51mm Copper Tracer` and `7.62x51 M80` appear to have their `bleedChance` and `FractureChance` values swapped compared to their sibling loads.)*

---

## 6. Does Barrel Length Matter?

**No — not for damage, muzzle velocity, penetration, or MOA.**

Tracing every reference to `AttachmentSystem.Weapons.AttachmentBarrel` and `BarrelLength`:

- `AttachmentBarrel.Resolve(weaponRoot)` has only **one** caller in the entire binary (`WeaponAttachmentBehaviors`, `0x180FC7128`), which uses `BarrelLength` (1 = Short, 2 = Medium, 3 = Long) exclusively for:
  1. **Gunshot audio bank selection** (`WeaponSFX.SelectBank`).
  2. **Fire rate** (`GunStats.TimeBetweenRounds = 60 / fireRate`) when `GunStats.changeFireRateWithBarrels` is enabled, selecting between `short_FireRate`, `medium_FireRate`, and `long_FireRate` (and their suppressed variants).
- `AttachmentBarrel.ResolveChambering(weaponRoot)` is called only by `WeaponAttachmentRoot.get_CurrentCaliber()` to determine which caliber/cartridges the weapon can chamber.
- Physical barrel length is also read by `WeaponCollision` and `PlayerMountSystem` for wall-collision pull-back and weapon resting/mounting geometry.
- Neither `Weapon.SpawnProjectile`, `Bullet.SpawnBullet`, `BulletInstance.CopyStatsFrom`, nor `BulletInstance.StartBullet` reads `BarrelLength` or applies any velocity, damage, or penetration modifier from the barrel.

---

## 7. Explosives, Frag Grenades & Slap Charges

OPERATOR uses three distinct explosive damage models depending on the munition:

### A. Explosive Projectiles (`BulletInstance.ProcessExplosiveDamage`)

Used by **40×46mm** grenades and **M72 LAW** rockets. Only detonates if flight time exceeds `minimumArmingTime`; otherwise it behaves as a kinetic slug (`ProcessBullet`).

| Munition | Base Damage | `lethalRange` | `explosionRange` | `lethalHitCh` | `damageHitCh` | `minArmingTime` (≈ dist) | Wall Loss / Dist Inf / Terrain | Blast Gore |
|---|---:|---:|---:|---:|---:|---:|---|---:|
| **40×46mm M433E1 HEDP** | 149 | 4.0 m | 15.0 m | 80% *(eff. 90%)* | 50% | 0.26 s (≈ 19.8 m) | 0.25 / 0.50 / 0.10 | 1500 |
| **40×46mm M441 HE** | 149 | 4.0 m | 12.0 m | 80% *(eff. 86%)* | 30% | 0.04 s (≈ 3.0 m) | 0.25 / 0.50 / 0.10 | 1500 |
| **M72 LAW Anti-Tank** | 1500 | 5.0 m | 20.0 m | 50% *(eff. 90%)* | 80% | 0.08 s (≈ 11.6 m) | 0.25 / 0.50 / 0.10 | 2500 |

For **each of the 7 body parts independently** (`Head`, `Chest`, `Stomach`, `LArm`, `RArm`, `LLeg`, `RLeg`):

1. **Range check:** If $r \ge R_{\max}$ or $c_{\text{cover}} \le 0$, that part takes $0$.
2. **Distance falloff & random variance:**

$$
t = \operatorname{clamp}\!\left(\frac{r - R_{\text{lethal}}}{R_{\max} - R_{\text{lethal}}},\, 0,\, 1\right), \qquad \text{dmg} = \operatorname{RoundToInt}\!\Bigl(\text{dmg}_{\text{base}} \cdot (1 - t) \cdot \mathcal{U}(0.75, 1.25)\Bigr)
$$

3. **Head blast protection:** On `Head`, there is a **$70\%$ chance** to multiply $\text{dmg}$ by $\mathcal{U}(0.10, 0.30)$.
4. **Cover attenuation (`ExplosionCoverQuery.GetMultiplier`):** $\text{dmg}' = \operatorname{RoundToInt}(\text{dmg} \cdot c_{\text{cover}})$. Walls subtract `wallDamageLoss` ($0.25$) weighted by thickness and `wallDistanceInfluence` ($0.50$); terrain multiplies by `terrainDamageMultiplier` ($0.10$).
5. **Per-part hit probability:**

$$
P_{\text{hit}}(r) = \begin{cases}
1 & \text{if } r \le 0.5\,R_{\text{lethal}} \\[4pt]
1 - (1 - p_{\text{lethal}})(1 - p_{\text{dmg}}) & \text{if } 0.5\,R_{\text{lethal}} < r \le R_{\text{lethal}} \quad (\text{fallthrough}) \\[4pt]
p_{\text{dmg}} & \text{if } R_{\text{lethal}} < r < R_{\max}
\end{cases}
$$

6. **Overflow applies normally**—so hits to `Stomach`, `Arms`, and `Legs` all overflow into `Chest`, making even partial-cover blasts lethal when multiple limbs are hit simultaneously.

### B. Frag Grenades (`GrenadeExplosive` + `SimulatedShrapnel`)

Frag grenades do **not** use a simple radial HP formula; they spawn physical high-velocity shrapnel rays (`SimulatedShrapnel`):

- **Defaults (`GrenadeExplosive..ctor`):** `fragmentCount = 500`, `minSpeed = 400 m/s`, `maxSpeed = 1300 m/s`, `targetedFragmentSpread = 5°`, `fragmentGoreDamage = 20`, `blastGoreDamage = 600` within `blastGoreRadius = 3.0 m`.
- **Per-fragment hit (`SimulatedShrapnel.ProcessHit`):**
  - Deals $\mathcal{U}_{\text{int}}(45, 124)$ HP damage (mean $84.5$) to the struck body part (bypasses `BulletInstance` armor checks and goes straight to `Health.ProcessAIDamage` / `Health.TakeDamage`).
  - **$25\%$ bleed chance** with $\mathcal{U}_{\text{int}}(1, 24)$ bleed damage.
  - Applies `fragmentGoreDamage` scaled by $(v_{\text{impact}} / v_{\text{init}})^{\text{goreSpeedFalloff}}$.
- Within $3\text{ m}$, `ApplyBlastGore` also applies $600$ blast gore damage directly.

### C. Breaching Slap Charge (`SlapChargeExplosive`)

Directional shaped-charge blast cone (`SlapChargeExplosive..ctor` + `DamageLogic`) with $R_{\max} = 6.0\text{ m}$, $\theta_{\text{half}} = 35^\circ$, and $\text{dmg}_{\text{base}} = 300$:

$$
\text{dmg}(r, \theta) = 300 \cdot \left(1 - \frac{r}{6.0}\right)^{1.5} \cdot \left(1 - \frac{\theta}{35^\circ}\right)
$$

Applied across body parts in the cone (with reduced $0.1\times$ / $0.05\times$ / $0.005\times$ falloff bands for off-cone / rear / distance tiers).

---

## 8. Enemy Spawns & Max Armor by Level (`RaidManager` + `CerebusTargetPackage`)

| Level # | Map / Scene | In-Game Location (Region) | Enemy Types Present | Max Armor Encountered |
|---|---|---|---|---|
| **L03** | Violence Of Action | Mykolaiv Oblast, Ukraine *(Eastern Europe)* | Russian Spetsnaz | Chest III+ (`3.5`), Helmet IIIA (`2.5`), Arms IIIA (`2.5`) |
| **L04 / L05** | Suburb / Cleanhouse (Day / Night) | Connecticut, USA *(Continental US)* | Cold Insurgent 01, Cartel/Standard, Unarmored | Chest III (`3.0`) & IIA (`2.0`) |
| **L09 / L10** | Darkwaters V2 (Day / Night) | Off Coast of Somalia *(Gulf of Aden #1)* | Unarmored | Unarmored |
| **L14 / L15** | Georgia 1 (Day / Night) | Adjara Province, Georgia *(South Caucasus #1)* | Cold Insurgent 01/03, Cartel/Standard, Unarmored | Chest III (`3.0`) & IIIA (`2.5`) |
| **L16 / L17** | Afghanistan V2 (Day / Night) | Kandahar Province, Afghanistan *(Middle East #1)* | Unarmored, Standard, Khalil HVT | Mostly Unarmored; Standard IIA (`2.0`); Khalil HVT IV (`4.0`) |
| **L19 / L25** | Armenia (Day / Night) | Lori Province, Armenia *(South Caucasus #2)* | BOSTOK 01–03, Cold Insurgent 01/03, Unarmored | Chest III (`3.0`); BOSTOK HVT III+ (`3.5`) in catalog |
| **L20 / L24** | Afghan Urban (Day / Night) | Kabul Streets, Afghanistan *(Middle East #2)* | Unarmored, Standard | Mostly Unarmored; Standard IIA (`2.0`) |
| **L21 / L23** | Mexico Depot (Day / Night) | Sinaloa Highlands, Mexico *(Mexico #1)* | Cartel, Unarmored | Chest IIA (`2.0`) |
| **L22 / L29** | Afghan Compounds (Day / Night) | Logar Province, Afghanistan *(Middle East #3)* | Unarmored, Standard | Mostly Unarmored; Standard IIA (`2.0`) |
| **L26** | Afghan Base (COP Cobra) | COP Cobra, Afghanistan *(Middle East #5)* | Unarmored, Standard | Mostly Unarmored; Standard IIA (`2.0`) |
| **L27 / L28** | Syria Compound (Day / Night) | Deir ez-Zor, Eastern Syria *(Middle East #4)* | Unarmored, Standard, ISIS 01 | Mostly Unarmored; Standard/ISIS IIA (`2.0`) |
| **L30** | Ukraine Urban *(WIP)* | Donetsk, Ukraine *(Eastern Europe)* | BOSTOK 01–03, Standard, Unarmored | Chest III (`3.0`); FSB Alpha IV (`4.0`) in catalog |
| **L32** | Mexico Clean House *(WIP)* | Northern Sonora, Mexico *(Mexico #2)* | Cartel, Unarmored | Chest IIA (`2.0`) |
| **L33** | Jungle / Darien Gap *(WIP)* | Darien Gap, Colombia/Panama *(Central/South America)* | Cartel, Unarmored | Chest IIA (`2.0`) |
| **L34** | Oil Tanker / Dark Manifest *(WIP)* | Strait of Hormuz, Iran *(Gulf of Aden #2)* | Unarmored | Unarmored |

---

## 9. Distance Falloff & Other Ballistic Factors (`BulletInstance.Travel`, `ProcessBullet`)

Disassembly of `BulletInstance.Travel` and `BulletInstance.ProcessBullet` confirms:

- **No HP damage falloff with distance or velocity:** `BulletInstance.damage` is never scaled by `speed / _initialSpeed` or travel distance. A round deals the exact same HP damage at 300 m as at 5 m.
- **No armor penetration falloff with distance or velocity:** `BulletInstance.armourPenetration` is also never scaled by velocity or distance.
- **What *does* change with distance / velocity:**
  1. **Aerodynamic drag & gravity drop (`G1` / `G7` + `ballisticCoefficient`):** Reduces velocity and increases drop/flight time over range.
  2. **Gore damage (`Gore.GetGoreDamage`):** The `speed / _initialSpeed` ratio (`[rsp+0x340]` in `ProcessBullet`) is passed **exclusively** to `Gore.GetGoreDamage` (affecting dismemberment/head-popping thresholds, not HP).
  3. **Ricochet speed floor:** Ricochets require `speed >= 100 m/s`.
  4. **Bullet lifetime (`bulletLifeTime`):** Bullets despawn once `_travelTime` exceeds their lifetime.
  5. **MOA spread (`Weapon._MOA` + `Bullet.selfMOA`) & Height-Over-Bore:** Bullets spawn from the physical muzzle with `ADS_Zeroing` pitch and angular MOA cone spread, widening dispersion linearly with distance.
  6. **Fragmentation:** On penetrating hits (never on armor stops), rolls `fragmentationChance` to add `Random.Range(0, maxFragmentationMultiplier) × damage` bonus HP damage.

---

## 10. Console Commands for Testing (Quantum Console)

OPERATOR uses **Quantum Console**. Run `man <command>` in-game to inspect exact parameter types and overloads. Commands marked `[DEV]` require a developer/playtester SteamID (`DevConsole.HasDevAccess`).

**How Cheat Detection Works (`OperationsManager.HasCheated`):**
- **Immediate (`set_NetworkHasCheated(true)` called when executed — cannot be undone until next mission load):** `DebugKillAll`, `DebugKillAllSpecific`, `DebugDestroyAllAi`, `ISR_Add500Missiles`, `spawn-polaris`, `atak-support-refill` (`[DEV]`).
- **Checked at Extraction (`GameManagerNetwork.CompleteOperation` — flags `HasCheated` right before `CheckAchievements` & `SetEndTimeStats` if still active when you extract):** `godmode`, `DemiGodmode`, `ToggleRespawns` *(except Wave Survival)*, and **`SetBotViewDistanceMultiplier`** *(if `botDistanceMultiplier != 1.0`)*.
- **Blocked when `EffectiveHasCheated` is true:** Steam mission/Tier 1 achievements (`CheckAchievements`), Permadeath extraction credit (`NoteOperationExtracted`), and personal best times (`SetEndTimeStats`).

### Health & Player
- `godmode` / `DemiGodmode` — Full invulnerability / cannot die while still taking damage (flags session as cheated).
- `checkHealth` — Prints current per-body-part HP.
- `TakeDamage <amount> <part>` — Applies damage directly to a body part (useful for testing limb overflow & bleeds).
- `kill` — Kills the local player.
- `ToggleFriendlyFire` — Toggles friendly fire (Host/Server).

### AI & Bot Testing (Host/Server)
- `SetBotViewDistanceMultiplier 0` — Blinds bots cleanly in any shipped map (sets sight range multiplier to `0`).
- `SetAIAgentsState false` / `SetAIAnimationState false` / `SetAIRagdollState` — Freezes bot movement, animations, or toggles ragdolls.
- `GetAICount` — Prints live bot count.
- `SERVERONLY_CustomAISpawnList_RemoveAll` & `SERVERONLY_CustomAISpawnList_AddAI` — Clears/adds specific `BotArchetype`s to a custom spawn list.
- `RespawnCustomAI` / `RespawnAI` — Spawns custom or standard level bots.
- `DebugKillAll` / `DebugKillAllSpecific` / `DebugDestroyAllAi` — Clears bots *(flags `HasCheated = true`)*.
- `SetAIDifficulty <0-3>` — Tunes bot difficulty (`0–3`).
- *(Note: `AI_ToggleEyes`, `AI_ToggleBrainAI`, `AI_ToggleMeshes`, and `AI_TogglePuppet` live on `DebugToggleMesh`, which is not placed in shipped scenes.)*

### Weapons, Gear & Ballistics Diagnostics
- `ToggleGunDebugLogs` — Enables verbose gun/ballistics logging to `Player.log`.
- `ToggleDebugLogs` / `ToggleDebugUI` — Toggles general debug logs and debug HUD.
- `OpenPlayerLogFolder` — Opens the folder containing `Player.log`.
- `SpawnWeapon` — Spawns a weapon (Host/Server).
- `GetWeaponLoadout` / `SetWeaponLoadout` / `SetCharacterLoadout <id>` — Inspect or switch loadouts.
- `character-modding` (alias `gear-bench`) — Opens character gear/armor customization.
- `impact-fx-stats` / `impact-decals` / `impact-vfx` / `impact-sfx` — Bullet impact diagnostics.
- `ISR_Add500Missiles` — Adds 500 ISR missiles (Host/Server).

### Maps, Camera & Utilities
- `DebugStartOperation` / `startOperation` / `RestartOperation` / `EndOperation` / `DebugStartExfil` — Launch/restart/end missions (Host/Server).
- `ToggleRespawns` — Toggles player respawns (Host/Server).
- `OpenAllDoors` / `CloseAllDoors` / `ResetAllDoors` — Door controls for breaching/slap-charge testing (Host/Server).
- `ToggleFreeCamera` / `FreeCamera_SetSpeed` / `ToggleThirdPerson` / `ToggleHelmetCam` / `ToggleBodyCam` — Camera controls.
- `all-scenes` / `active-scene` — Lists every scene name & build index in the build.
- `enum-info <EnumType>` — Lists enum values (e.g. `enum-info BotArchetype` or `enum-info ArmourRating`).
- `bind` / `unbind` / `display-bindings` — Bind console commands to hotkeys.

---

## 11. AI Difficulty Scaling (`BrainAI.SetDifficultyAndStats`, `GetDifficultyKillShotOffset`)

**HP, armor ratings/durability, and weapon/bullet damage are NOT modified by difficulty.** `GameManager.AI_Difficulty` (`0`–`3`) is never read by `Health`, `Armour`, or `BulletInstance`. It only scales bot AI reaction time, aim speed, accuracy, and shot grouping:

| `AI_Difficulty` | Reaction Time | Aim Speed (`AimSnap`) | `difficultyAccuracy` | Hit/Aim Cap | Kill-Shot Aim Offset (`X` / `Y`) | Extra Behavior |
|---:|---|---|---|---|---|---|
| **0** *(Lowest)* | `0.50 – 1.50 s` | `4.5 – 6.0` | `0.25` | `0.10` | `±0.35 m` / `-0.50..+0.25 m` *(up to `±2.0 m` at ≥10 m)* | Slowest reaction, wide misses |
| **1** *(Medium)* | `0.30 – 0.60 s` | `6.0 – 8.0` | `0.50` | `0.10` | `±0.20 m` / `-0.155..+0.05 m` | Faster reaction, tighter grouping |
| **2** *(Realistic)* | `0.19 – 0.35 s` | `MinAimSnap .. AimSnap` | `0.75` | `0.50` | `±0.05 m` / `-0.165..0.00 m` | Tight center-mass/head grouping |
| **3** *(Tier 1)* | **`0.13 – 0.175 s`** | **`MinAimSnap .. 15.0`** | **`1.00`** | **`0.75`** | **`±0.05 m` / `-0.165..0.00 m`** | **2×** aim/tracking rate; disables miss/mercy flag |

---

## 12. Scope Reticles, BDC & Zeroing (`UltimateScopes`, `ScopeZero`, `ADS_Zeroing`)

- **Real ballistic drop, uncalibrated reticles:** `BulletInstance.Travel` uses a genuine G1/G7 Mach drag curve (`speed / 343 m/s` → `BulletDrag.DragCoefficient`) + gravity, but `UltimateScopes.ScopeFOVHelper.ComputeCompensatedScopeFovDeg` computes scope FOV dynamically from the player's **Camera/ADS FOV** and lens screen height (`lensViewportHeight01`), while `ScopeSpecification.ReticleScale` is an arbitrary per-scope texture scale. Reticle hash marks are **not** calibrated to true MIL/MOA or caliber-specific BDC drops, and changing FOV alters their apparent angular subtension.
- **Zeroing (`ScopeZero` / `ScopeInputSetter`):** Uses raw angular clicks, not meter distances:
  - Defaults (`ScopeZero..ctor`): `ClicksAdjustment = 0.01°` per click (`≈ 0.175 MIL` / `0.60 MOA` / `~1.75 cm @ 100 m`), `maxAdjustment = 300`, bound to **`PageUp` (`ScopeZeroUp`) / `PageDown` (`ScopeZeroDown`)**.
  - `ScopeInputSetter.AssignSavedZero` persists your dialed offset per optic/weapon with **no HUD/UI readout** anywhere in the game.
  - Non-PiP sights (`ADS_Zeroing`) step through discrete authored `adsRot`/`adsPos` entries with the same keys, also with no readout.

---

## 13. Permadeath & Multiplayer Mechanics (`CerberusProfiles`, `Achievements`)

- **Profile-scoped:** Permadeath is a flag on your **Cerberus Profile (laptop logon certificate)** (`CerberusProfile.Permadeath`), counting deaths only in live PvE operations (not Operation Room, Tutorial, or PvP/Simulations).
- **Anti-Alt+F4 & Restart Lock:** On local death (`Health.ApplyDeath` → `CerberusProfiles.NoteLocalDeath`), the game immediately writes `CerberusPermadeathPending` (processed on next load/Op Room return even if force-closed) and locks **Restart Operation** (`get_RestartLocked`). Custom Permadeath profiles are **deleted**; the Default profile has its mission progression & run keys **wiped**.
- **Multiplayer rules (`HostsPermadeathRun`, `CreditTeammates`, `NoteTeammateDeath`):**
  - **Local profiles are independent:** A teammate's death never wipes your profile.
  - **Host-tracked co-op achievement runs:** When the host is on a Permadeath profile, the host tracks its own run (`permadeathRun:`) and each surviving teammate's run by SteamID (`permadeathMate:<steamId>:`) inside the **host's save file**.
  - On extraction, only teammates who **extracted alive** receive mission credit. If a teammate dies, only that teammate's `permadeathMate:<steamId>:` tracker is cleared; the host and other survivors keep their runs.
  - When a teammate completes all active operations except **COP Cobra** on Realistic or Tier 1, the host sends `GameManagerNetwork.TargetPermadeathRunDone` to unlock their Steam achievement (also re-checked on rejoin via `NoteTeammateJoined`).
  - **Co-op quirks:** (1) The **same host** must host on the same Permadeath profile across sessions; if the **host** dies, the host's profile and all stored `permadeathMate:` trackers are wiped. (2) `HostsPermadeathRun()` only checks the **host's** Permadeath flag—so non-Permadeath teammates can safely take point/carry a Permadeath host (and even earn the Permadeath achievement themselves if they survive every mission without risking their own local profile).

---

## 14. Weight, Movement Speed, Stamina & Fall Damage (`MasterController`)

Values verified from `MasterController.GetWeightSpeedMultiplier`, `GetWeightFallDamageMultiplier`, `UpdateSprintStamina`, and the shipped Player prefab (`sharedassets1.assets`, `pid=59901`):

- **Base speeds (Player prefab):** Walk `1.35 m/s`, Jog `3.20 m/s`, Sprint `3.95 m/s`, High-Ready Sprint `4.25 m/s` (`basePlayerWeight = 0.0 kg`).
- **Continuous speed scaling (no discrete speed tiers below 60 kg):**

$$
m_{\text{speed}}(W) = 1 - 0.40 \cdot \operatorname{clamp}\!\left(\frac{W}{120},\; 0,\; 1\right)
$$

  Every `10 kg` reduces movement speed linearly by **`3.33%`**, capping at **`-40%` (`60%` speed)** at `maxWeight = 120 kg`.
- **Hard movement cutoffs:**
  - **`< 60 kg`:** Full movement (Walk, Jog, Sprint, High-Ready Sprint).
  - **`60 – 80 kg` (`noSprintWeight = 60`):** **Sprint disabled** (Jog & Walk only).
  - **`>= 80 kg` (`noJogWeight = 80`):** **Jog & Sprint disabled** (Walk only).
- **Sprint stamina:** Base drain `0.05/s` (20 s sprint at 0 kg), scaling up to `1.5×` at `120 kg`; recovery `0.08/s` (12.5 s full); `5.0 s` depletion delay (scales up to `60 s` on repeated depletions); `10%` threshold to resume sprint.
- **Fall damage multiplier (`weightFallDamageCurve`):** `5 kg → 0.4×`, `10 kg → 0.8×`, `15 kg → 1.0×`, `20 kg → 1.5×`, `25 kg → 2.0×`, `30 kg → 3.0×`, `40 kg → 4.0×`, `50 kg → 5.0×`, `100 kg → 10.0×`.
- **What counts (`CalculateTotalWeight`):** All 4 weapon slots (+ attachments), all rig magazines (`Magazine.get_Weight`), and equipped gear/vest plates (IIIA `2.0`, III `3.5`, III+ `5.0`, IV `7.0`).

---

## 15. AI Awareness, Suppressors, Noise Ranges & Alerts (`EyesAI`, `BotBrainStats`, `BrainAI`)

- **Vision (`EyesAI`):**
  - `DetectionLayerMask = 0x15C1` (Layers `0 Default`, `6 LocalPlayer`, `7 Character`, `8 Door`, **`10 BotVisionBlocker`**, `12 Hitbox`). `BotVisionBlocker` blocks bot sight while letting bullets pass straight through.
  - Default `BotBrainStats`: `DetectionRange = 150 m` (scaled by `GameManager.botDistanceMultiplier` and darkness/`BreakerSwitch.blackoutDetectionRange` unless `HasNVG`, which forces `EyesAI.LightOn = 1.0`), `ImmediateRecognitionDistance = 8.0 m`, frontal cone `20.0 m / ±30°` (`MaxFrontalReactionSeconds = 0.45 s`), `IdentificationSeconds = 0.40 s`, `SuspicionDecaySeconds = 1.50 s`.
  - **Flashlights & Lasers:** **AI do NOT detect player weapon flashlights, visible lasers, or IR lasers/illuminators.** `LaserLightSystem` and `AttachmentLight` are purely rendering components with zero references from `EyesAI` or `BrainAI`; `EyesAI.LightAt` only samples static map light volumes and `GameModeBase.DefaultLightLevel`.
- **Gunshots & Suppressors (`GunStats`, `AttachmentMuzzle`, `BrainAI.ReactToGunFire`):**
  - `GunStats.gunshotRange` defaults to `40.0 m` (higher on heavy calibers) and is scaled by `AttachmentMuzzle.ResolveSuppressedAmount` (`1.0` unsuppressed, `< 1.0` suppressed).
  - `EyesAI.TryBuildAcousticClue` attenuates sound and widens location uncertainty across walls / `InteriorCollider` (Layer 19) boundaries. Hostile gunfire updates `RaidManager.GlobalCombatTimer` and can trigger a `GunfireGroup` response.
- **Footsteps & Surface Multipliers (`EyesAI.Hearing`, `FootstepSurfaceVolume`):**
  - **`SilentSpeedThreshold = 0.50 m/s`:** Moving slower than `0.50 m/s` generates **zero** footstep cues to AI.
  - Default footstep hearing: `8.0 m` (`IndoorHearingRange = 8.0 m`), multiplied by **`2.0×`** (`CombatHearingMultiplier`) when in combat.
  - Floor surface scales footstep loudness from **`0.45×`** (carpet/soft) up to **`1.30×`** (gravel/metal/glass).
- **Doors, Voice & Comms (`AlertCause`):**
  - **Doors (`EyesAI.DoorSoundPlayed`):** Opening, closing, or breaking a door broadcasts a **`10.0 m`** hearing radius. Alerted bots can watch or **blind-fire through doors** on footsteps, voice, door interaction, or slap-charge placement.
  - **Player Voice:** `PlayerVoiceHearingRange = 35.0 m`.
  - **Alert Causes:** `SeesEnemy`, `UnderFire` (near-miss bullets trigger `ReceiveIncomingFire`), `HeardGunfire`, and `ToldByTeam` (`EyesAI.CommsCooldown = 5.0 s`).

---

## 16. Level-Specific Mechanics & Tactical Intel (`RaidManager`, `aiReinforcement`, `VehicleAI`, `BreakerSwitch`)

- **L03 — Violence Of Action (Mykolaiv Oblast, Ukraine) — BTR-82A:**
  - **NOT on a timer:** `RaidManager` has `hasReinforcements = true` and **`timedBackup = false`** (the `60–600 s` timer is inactive).
  - Triggered by **either** entering the map's **`ReinforcementTrigger`** collider (`OnTriggerEnter` → `aiReinforcement.CMD_StartReinforcement`, world center `X=430.0, Z=90.1`, box `226.7 m × 589.9 m` covering the eastern woods/road loop) **or** dropping live AI count to **`≤ 5`** (`minAIBackupAmount = 5`).
  - Spawns the **BTR-82A** (`VehicleAI` + `VehicleHealth` at `X=241.2, Z=33.2`) and its dismount `ReinforcementBots` squad.
  - **Exfil Zones (`15 s`):** `WestBoat_ExfilZone` (`X=-94.2, Z=163.9`, `11.2 × 16.8 m`, yaw `120.2°`) and `SouthBoat_ExfilZone` (`X=136.5, Z=-149.3`, `14.7 × 22.0 m`, yaw `0.2°`).
- **Georeferenced Tactical Maps (`AtakPhone.AtakMapAsset` + `CerberusMapData.WorldToImage`):**
  - The game ships 11 baked `2048×2048` DXT1 overhead ATAK satellite textures in `resources.assets` (`WorldSize` aspect ratio `1.467:1`), projected via `u = (x - (WorldCenter.x - 0.5*WorldSize.x)) / WorldSize.x`, `v = (z - (WorldCenter.y - 0.5*WorldSize.y)) / WorldSize.y`.
  - All 11 satellite maps + 4 shaded-relief topographic elevation maps rendered from Unity `TerrainData` heightmaps (Armenia, Mexico Depot, COP Cobra, Syria Compound) are plotted with exact Unity `Transform` & `BoxCollider` bounds for Exfils, Reinforcement Triggers, Enemy Vehicles, Objectives, Power Breakers, and Player Infil clusters in `damage-guide.html` (Level Intel tab) and `maps/maps-data.js`.
- **Map-Specific Vehicles, Reinforcements & Power Breakers:**
  - **L04 / L05 (Suburb):** `1× PowerBox` (`BreakerSwitch`).
  - **L10 (Darkwaters Night):** `1× PowerBox_V2`.
  - **L16 (Afghanistan V2 Day):** `3× Hilux Technical Dshk` (Night `L17` has 0).
  - **L19 / L25 (Armenia Day/Night):** `AI Reinforcements` + destructible `2× AA Battery` & `DodgyPackage` objectives (`VehicleHealth`).
  - **L20 / L24 (Afghan Urban):** `4× Hilux Technical Dshk`.
  - **L21 / L23 (Mexico Depot):** `2× Hilux Technical Dshk`.
  - **L22 / L29 (Afghan Compounds):** `6× Hilux Technical Dshk` (Day) / `2×` + `7× PowerBox_V2` (Night); `10 s` exfil.
  - **L26 (COP Cobra):** Base defense (`~300 PAX`), excluded from Permadeath achievement runs.
  - **L27 / L28 (Syria Compound):** `3× Hilux Technical Dshk` (Day & Night) + `4× PowerBox_V2` (Night `L28`).
  - **L30 (Ukraine Urban WIP):** `3× Hilux Technical Dshk`.

---

## 17. Re-Extracting Data After a Game Update

Reusable .NET 10 extraction tools (`MetaTool`, `GaTool`, `AssetScan`) are stored in `M:\Util\datamining\OPERATOR\` (see `M:\Util\datamining\OPERATOR\README.md`). When OPERATOR updates, re-verify the binary and Unity serialized assets using these exact targets (all in `OPERATOR_Data/` and `GameAssembly.dll`):

### Binary & Metadata Targets
- **Metadata:** `OPERATOR_Data/il2cpp_data/Metadata/global-metadata.dat` (IL2CPP v108 header: 12-byte `(offset, size, count)` triples starting at byte `8`; custom attributes in section `25` `attributeData` + section `26` `attributeDataRange`).
- **Native code:** `GameAssembly.dll` (match `Assembly-CSharp` `CodeGenModule` method pointer table against `global-metadata.dat` method tokens).
- **Key methods to diff/disassemble:**
  - `Health.ProcessCrossDamage`, `Health.ApplyDamage`, `Health.ProcessAIDamage`
  - `BulletInstance.ProcessBullet`, `BulletInstance.GetPenChance`, `BulletInstance.Richochet`, `BulletInstance.Travel`, `BulletInstance.ProcessExplosiveDamage`
  - `SimulatedShrapnel.ProcessHit`, `GrenadeExplosive..ctor`, `SlapChargeExplosive..ctor`
  - `AttachmentSystem.Characters.GearPlates..cctor`, `CharacterSettings.Equip`, `BotConfig.Apply`
  - `AttachmentSystem.Weapons.AttachmentBarrel.Resolve`, `Calibers.Kick`
  - `BrainAI.SetDifficultyAndStats`, `BrainAI.GetDifficultyKillShotOffset`
  - Quantum Console commands: `QFSW.QC.CommandAttribute` & `DevCommandAttribute` on Assembly-CSharp tokens.

### Unity Asset Targets (Unity v23 serialized files)
- `OPERATOR_Data/globalgamemanagers` — `BuildSettings` (`classId 141`, scene list `level0..levelN`) and `TagManager` (`classId 78`, Unity layers).
- `OPERATOR_Data/globalgamemanagers.assets` — `MonoScript` (`classId 115`) pathIds for `Bullet`, `SurfaceInformation`, `GearItem`, `BotConfig`, `BotCatalog`, `RaidManager`, `GameManager`, `CerebusTargetPackage`.
- `OPERATOR_Data/sharedassets0.assets` & `sharedassets1.assets` — all `Bullet` prefabs, `SurfaceInformation` assets, player `GearItem` helmets, `BotCatalog` + `BotConfig` assets, `Health` prefabs (Bot & Player), `GameManager` layerMasks, and `CerebusTargetPackage` operation/location definitions.
- `OPERATOR_Data/level3..levelN` — `RaidManager` per-level `standardBots` / `customBots` / `hvtBots` rosters.
