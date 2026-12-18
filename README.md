# OPERATOR Datamining Tools (.NET 10)

Reusable C# CLI tools for inspecting **OPERATOR** (`M:\Steam\steamapps\common\OPERATOR`) IL2CPP metadata (v108), `GameAssembly.dll` x64 disassembly, and Unity v23 serialized `.assets` / `level*` files.

---

## 1. `MetaTool` — IL2CPP `global-metadata.dat` Inspector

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

---

## 2. `GaTool` — `GameAssembly.dll` x64 Disassembler (via `Iced`)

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

---

## 3. `AssetScan` — Unity v23 `.assets` & `level*` Parser

Lightweight zero-dependency parser (`AssetFile.ReadHeader` + `ReadAlignedString`) for `globalgamemanagers`, `globalgamemanagers.assets`, `sharedassets*.assets`, and `level*` scene files.

```powershell
dotnet run --project M:\Util\datamining\OPERATOR\AssetScan
```

Edit `Program.cs` to query `MonoScript` (`classId 115`), `MonoBehaviour` (`classId 114`), `GameObject` (`classId 1`), `Transform` (`classId 4`), `BuildSettings` (`classId 141`), `TagManager` (`classId 78`), or colliders (`64/65/135/136/154`).
