# OPERATOR — Agent Context & Datamining Handoff

This folder (`M:\Util\datamining\OPERATOR\`) is a self-contained reverse-engineering workspace for **OPERATOR** (Steam Unity IL2CPP game). Any agent picking up after a game update should read this file, [README.md](README.md), and [damage-mechanics.md](damage-mechanics.md) first.

---

## 1. Target Paths & Runtime Environment

- **Game install:** `M:\Steam\steamapps\common\OPERATOR`
- **Native IL2CPP binary:** `M:\Steam\steamapps\common\OPERATOR\GameAssembly.dll` (x64 PE)
- **IL2CPP metadata:** `M:\Steam\steamapps\common\OPERATOR\OPERATOR_Data\il2cpp_data\Metadata\global-metadata.dat` (**IL2CPP v108**)
- **Unity serialized assets:** `M:\Steam\steamapps\common\OPERATOR\OPERATOR_Data\` (**Unity v23**):
  - `globalgamemanagers` — `BuildSettings` (`classId 141`, scene list `level0..levelN`) and `TagManager` (`classId 78`, layer names)
  - `globalgamemanagers.assets` — `MonoScript` (`classId 115`) registry
  - `sharedassets0.assets` & `sharedassets1.assets` — `Bullet` prefabs, `SurfaceInformation`, `GearItem` helmets, `BotCatalog`, `BotConfig`, `Health` prefabs, `GameManager`, `CerebusTargetPackage`
  - `level3..levelN` — per-level `RaidManager` bot rosters and scene colliders
- **Host toolchain:** Windows PowerShell 5.1 (no `&&`/`||`, no POSIX flags) + **.NET 10 SDK** (`dotnet run`). Do not rely on `python`/`python3` (Windows Store alias).

---

## 2. Files in This Folder

| File / Folder | Purpose |
|---|---|
| `AGENTS.md` | This handoff file (architecture, gotchas, update workflow) |
| `README.md` | CLI command examples for `MetaTool`, `GaTool`, and `AssetScan` |
| `damage-mechanics.md` | Complete verified technical documentation (Sections 1–12) |
| `damage-guide.html` | Standalone, zero-dependency interactive HTML calculator & reference (keep 100% offline/no CDN) |
| `gun-damage.md` | Original early notes prior to full extraction |
| `MetaTool/` | IL2CPP v108 metadata inspector (`types`, `alltypes`, `type`, `enum`, `findmember`, `lits`, `commands`) |
| `GaTool/` + `asm_methods.bin` | `GameAssembly.dll` x64 disassembler via `Iced` (`dis`, `callers`) |
| `AssetScan/` | Unity v23 `.assets` / `level*` binary parser |

---

## 3. Critical Format Gotchas (Save Hours on Updates)

1. **IL2CPP v108 `global-metadata.dat` header:** Starts at byte `8` with **12-byte `(offset, size, count)` triples**, NOT 8-byte `(offset, size)` pairs.
2. **IL2CPP v108 custom attributes:** `sec[25]` = `attributeData`, `sec[26]` = `attributeDataRange` (8 bytes each: `uint32 token, uint32 startOffset`). Attribute ctor indices in `attributeData` are encoded as `int ctorIdx = (int)((BitConverter.ToUInt32(Data, p) & 0x3FFFFFFF) >> 1)`. Strings inside attribute args are `0x0E <len*2> <utf8>`.
3. **Unity `MonoScript` assembly names:** Stored as `"Assembly-CSharp"` **without** `.dll`.
4. **Unity 4-byte alignment:** Always align to 4 bytes after `bool` fields and strings in serialized `MonoBehaviour` blobs (e.g., `Bullet.speed` is at `+0x60` after bool padding).
5. **`BotCatalogEntry` layout:** `int Archetype (4)` + `PPtr Prefab (12)` + `PPtr Config (12)` — `Config` PPtr is at `+20`, NOT `+8`.
6. **`asm_methods.bin` after a game update:** Caches `Assembly-CSharp`'s `Il2CppCodeGenModule` method pointer table (`ulong ImageBase`, `uint MethodCount`, `ulong[MethodCount] MethodPtrs`). When `GameAssembly.dll` changes, locate the `"Assembly-CSharp.dll"` `Il2CppCodeGenModule` struct in `.rdata`/`.data` and regenerate `asm_methods.bin` before running `GaTool`.

---

## 4. Key Code & Data Entry Points to Re-Verify on Update

- **HP & Limb Overflow:** `Health.ProcessCrossDamage`, `Health.ApplyDamage`, `Health.ProcessAIDamage` + Bot/Player `Health` prefabs in `sharedassets1.assets`.
- **Armor & Helmets:** `BulletInstance.GetPenChance`, `BulletInstance.ProcessBullet`, `AttachmentSystem.Characters.GearPlates..cctor`, `CharacterSettings.Equip`, `GearItem` helmets in `sharedassets1.assets`, `BotConfig.Apply`.
- **Ballistics, Falloff, Barriers, Ricochet:** `BulletInstance.Travel`, `BulletInstance.ProcessBullet`, `BulletInstance.Richochet`, `GameManager.clientLayerMask` (`0x1011`), `SurfaceInformation` assets, `Bullet` prefabs.
- **Barrels & Caliber:** `AttachmentSystem.Weapons.AttachmentBarrel.Resolve`, `Calibers.Kick`.
- **Explosives:** `BulletInstance.ProcessExplosiveDamage`, `ExplosionCoverQuery.GetMultiplier`, `GrenadeExplosive`, `SimulatedShrapnel.ProcessHit`, `SlapChargeExplosive`.
- **Enemies, Levels & Difficulty:** `BotCatalog`, `BotConfig`, `RaidManager`, `CerebusTargetPackage`, `BrainAI.SetDifficultyAndStats`, `BrainAI.GetDifficultyKillShotOffset`.
- **Console Commands:** `QFSW.QC.CommandAttribute` + `DevCommandAttribute` via `dotnet run --project MetaTool -- commands`.

---

## 5. Sync Checklist When Updating Docs

Whenever a game patch changes numbers or mechanics:
1. Re-run `MetaTool`, `GaTool`, and `AssetScan` against the updated install.
2. Update `damage-mechanics.md` first as the source of truth.
3. Mirror any changed ammo/armor/helmet/level/explosive/command data into `damage-guide.html` (keeping it a single standalone HTML file with no external assets).
