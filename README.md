# OPERATOR — Ballistics, Armor & Damage Datamine

Reverse-engineered ballistics, armor, limb-overflow, explosive, and enemy-roster reference for **[OPERATOR](https://store.steampowered.com/app/1913370/OPERATOR/)** (Steam AppID `1913370`), along with the reusable .NET 10 extraction tools used to verify everything directly from `GameAssembly.dll`, `global-metadata.dat`, and Unity `.assets` files.

### Quick Links
- **Interactive Calculator & Guide (GitHub Pages):** https://ottodokto.github.io/operator-ballistics-datamine/
- **Full Technical Reference:** [damage-mechanics.md](damage-mechanics.md)
- **Game on Steam:** https://store.steampowered.com/app/1913370/OPERATOR/
- **Agent / Maintainer Handoff:** [AGENTS.md](AGENTS.md)

### Reverse-Engineered Version
- **Game:** OPERATOR (Steam AppID `1913370`)
- **Steam BuildID:** `27475140` (`GameAssembly.dll` timestamp `2026-12-17 23:26 UTC`)
- **Engine / Binary Format:** Unity serialized assets `v23` + IL2CPP metadata `v108`

> **Disclaimer:** This is an unofficial community reference and educational reverse-engineering project. It is not affiliated with, endorsed by, or connected to the developers or publishers of **OPERATOR**. No game binaries, assets, or copyrighted media are redistributed here—only extracted statistical tables, documented mechanics, and standalone inspection tools.
>
> **AI-Generated Content Notice:** The extraction tools, technical documentation, and interactive HTML guide in this repository were **mostly AI-generated** from direct inspection of the game's IL2CPP binary and Unity assets. While formulas and values were cross-checked against disassembly and serialized data, errors or edge-case discrepancies may still exist, and exact values/mechanics may change in future game patches.

---

## Datamining Tools (.NET 10)

All three tools are lightweight C#/.NET 10 console utilities targeting `M:\Steam\steamapps\common\OPERATOR`.

### 1. `MetaTool` — IL2CPP `global-metadata.dat` Inspector

Reads `OPERATOR_Data\il2cpp_data\Metadata\global-metadata.dat` directly (v108 12-byte section header triples).

```powershell
# Search Assembly-CSharp types
dotnet run --project M:\Util\datamining\OPERATOR\MetaTool -- types Bullet Armour

# Search all assemblies
dotnet run --project M:\Util\datamining\OPERATOR\MetaTool -- alltypes CommandAttribute

# Dump fields, methods, and parameters for a type
dotnet run --project M:\Util\datamining\OPERATOR\MetaTool -- type BulletInstance BotConfig

# Dump enum values
dotnet run --project M:\Util\datamining\OPERATOR\MetaTool -- enum BotArchetype

# Search fields/methods by substring across Assembly-CSharp
dotnet run --project M:\Util\datamining\OPERATOR\MetaTool -- findmember Difficulty layerMask

# Search string literals
dotnet run --project M:\Util\datamining\OPERATOR\MetaTool -- lits "Tier 1" godmode

# Extract all Quantum Console [Command] / [DevCommand] attributes
dotnet run --project M:\Util\datamining\OPERATOR\MetaTool -- commands
```

### 2. `GaTool` — `GameAssembly.dll` x64 Disassembler (via `Iced`)

Parses PE sections, `.pdata` function boundaries, `global-metadata.dat` symbols, and `asm_methods.bin` (`Assembly-CSharp` `CodeGenModule` method pointer table).

```powershell
# Disassemble one or more methods by exact Type.Method name (or search substring)
dotnet run --project M:\Util\datamining\OPERATOR\GaTool -- dis BulletInstance.GetPenChance BrainAI.SetDifficultyAndStats

# Disassemble by raw virtual address
dotnet run --project M:\Util\datamining\OPERATOR\GaTool -- dis 0x180F3CC30

# Find all callers of a method across the il2cpp section
dotnet run --project M:\Util\datamining\OPERATOR\GaTool -- callers Health.ApplyDamage
```

> **Note after a game update:** `asm_methods.bin` caches the `Assembly-CSharp` `CodeGenModule` method pointer table (`ulong ImageBase`, `uint MethodCount`, `ulong[MethodCount] MethodPtrs`). When `GameAssembly.dll` updates, regenerate `asm_methods.bin` from the new `Assembly-CSharp.dll` `Il2CppCodeGenModule` in `.data`/`.rdata` before running `GaTool`.

### 3. `AssetScan` — Unity v23 `.assets` & `level*` Parser

Lightweight zero-dependency parser (`AssetFile.ReadHeader` + `ReadAlignedString`) for `globalgamemanagers`, `globalgamemanagers.assets`, `sharedassets*.assets`, and `level*` scene files.

```powershell
dotnet run --project M:\Util\datamining\OPERATOR\AssetScan
```

Edit `Program.cs` to query `MonoScript` (`classId 115`), `MonoBehaviour` (`classId 114`), `GameObject` (`classId 1`), `Transform` (`classId 4`), `BuildSettings` (`classId 141`), `TagManager` (`classId 78`), or colliders (`64/65/135/136/154`).
