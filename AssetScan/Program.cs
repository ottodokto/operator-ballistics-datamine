using System.Buffers.Binary;
using System.Text;

class AssetFile {
    public string Name;
    public uint Version;
    public List<string> Externals = new();
    public List<int> TypeClassIds = new();
    public List<(long pathId, long byteStart, uint byteSize, int classId)> Objects = new();
    public byte[] Data;

    public static AssetFile ReadHeader(string path, bool loadAll = false) {
        using var fs = File.OpenRead(path);
        using var br = new BinaryReader(fs);
        var af = new AssetFile { Name = Path.GetFileName(path) };
        uint metaSize = BinaryPrimitives.ReadUInt32BigEndian(br.ReadBytes(4));
        br.ReadBytes(4);
        af.Version = BinaryPrimitives.ReadUInt32BigEndian(br.ReadBytes(4));
        uint dataOff = BinaryPrimitives.ReadUInt32BigEndian(br.ReadBytes(4));
        br.ReadBytes(4);
        long actualMetaSize = metaSize, actualDataOff = dataOff;
        if (af.Version >= 22) {
            actualMetaSize = BinaryPrimitives.ReadUInt32BigEndian(br.ReadBytes(4));
            br.ReadInt64();
            actualDataOff = BinaryPrimitives.ReadInt64BigEndian(br.ReadBytes(8));
            br.ReadInt64();
        }
        var meta = br.ReadBytes((int)actualMetaSize);
        int p = 0;
        while (p < meta.Length && meta[p] != 0) p++; p++;
        p += 4;
        bool enableTypeTree = meta[p++] != 0;
        int typeCount = BitConverter.ToInt32(meta, p); p += 4;
        for (int i = 0; i < typeCount; i++) {
            int classId = BitConverter.ToInt32(meta, p); p += 4;
            p += 3;
            if (af.Version >= 13) {
                if ((af.Version < 16 && classId < 0) || (af.Version >= 16 && classId == 114)) p += 16;
                p += 16;
            }
            if (enableTypeTree) {
                int nodeCount = BitConverter.ToInt32(meta, p); p += 4;
                int strLen = BitConverter.ToInt32(meta, p); p += 4;
                p += nodeCount * 32 + strLen;
                int depCount = BitConverter.ToInt32(meta, p); p += 4;
                p += depCount * 4;
            }
            af.TypeClassIds.Add(classId);
        }
        int objCount = BitConverter.ToInt32(meta, p); p += 4;
        for (int i = 0; i < objCount; i++) {
            p = (p + 3) & ~3;
            long pathId = BitConverter.ToInt64(meta, p); p += 8;
            long byteStart = af.Version >= 22 ? BitConverter.ToInt64(meta, p) : BitConverter.ToUInt32(meta, p);
            p += af.Version >= 22 ? 8 : 4;
            uint byteSize = BitConverter.ToUInt32(meta, p); p += 4;
            int typeIdx = BitConverter.ToInt32(meta, p); p += 4;
            af.Objects.Add((pathId, actualDataOff + byteStart, byteSize, typeIdx >= 0 && typeIdx < af.TypeClassIds.Count ? af.TypeClassIds[typeIdx] : -1));
        }
        int scriptCount = BitConverter.ToInt32(meta, p); p += 4;
        for (int i = 0; i < scriptCount; i++) { p += 4; p = (p + 3) & ~3; p += 8; }
        int extCount = BitConverter.ToInt32(meta, p); p += 4;
        for (int i = 0; i < extCount; i++) {
            while (p < meta.Length && meta[p] != 0) p++; p++;
            p += 20;
            int s0 = p;
            while (p < meta.Length && meta[p] != 0) p++;
            af.Externals.Add(Encoding.UTF8.GetString(meta, s0, p - s0));
            p++;
        }
        if (loadAll) { fs.Position = 0; af.Data = br.ReadBytes((int)fs.Length); }
        return af;
    }

    public static string ReadAlignedString(byte[] buf, ref int p) {
        if (p + 4 > buf.Length) return "";
        int len = BitConverter.ToInt32(buf, p); p += 4;
        if (len < 0 || len > 10000 || p + len > buf.Length) return "";
        string s = Encoding.UTF8.GetString(buf, p, len);
        p += (len + 3) & ~3;
        return s;
    }
}

class Program {
    static void Main() {
        string dir = @"M:\Steam\steamapps\common\OPERATOR\OPERATOR_Data";
        var gm = AssetFile.ReadHeader(Path.Combine(dir, "globalgamemanagers"), true);
        var sceneNames = new List<string>();
        foreach (var o in gm.Objects) {
            if (o.classId == 141) {
                int p = (int)o.byteStart;
                int count = BitConverter.ToInt32(gm.Data, p); p += 4;
                for (int i = 0; i < count; i++) sceneNames.Add(AssetFile.ReadAlignedString(gm.Data, ref p));
            }
        }

        // 1. Dump TagManager (classId 78) layers from globalgamemanagers
        Console.WriteLine("=== UNITY LAYERS (TagManager) ===");
        foreach (var o in gm.Objects) {
            if (o.classId == 78) {
                int p = (int)o.byteStart;
                int tagCnt = BitConverter.ToInt32(gm.Data, p); p += 4;
                for (int i = 0; i < tagCnt; i++) AssetFile.ReadAlignedString(gm.Data, ref p);
                int layerCnt = BitConverter.ToInt32(gm.Data, p); p += 4;
                for (int i = 0; i < layerCnt; i++) {
                    string ln = AssetFile.ReadAlignedString(gm.Data, ref p);
                    if (!string.IsNullOrEmpty(ln)) Console.WriteLine($"  Layer {i,2} (mask 0x{1u<<i:X8}): {ln}");
                }
            }
        }

        // 2. Find Violence Of Action level index
        int voaIdx = -1;
        for (int i = 0; i < sceneNames.Count; i++) {
            if (sceneNames[i].Contains("Violence", StringComparison.OrdinalIgnoreCase) || sceneNames[i].Contains("Armenia", StringComparison.OrdinalIgnoreCase)) {
                Console.WriteLine($"Scene[{i}]: {sceneNames[i]}");
                if (sceneNames[i].Contains("Violence", StringComparison.OrdinalIgnoreCase)) voaIdx = i;
            }
        }

        // Find CerebusOperation, OperationsManager, TargetPackage MonoScripts in globalgamemanagers.assets
        var ggmA = AssetFile.ReadHeader(Path.Combine(dir, "globalgamemanagers.assets"), true);
        var scriptPids = new Dictionary<long, string>();
        foreach (var o in ggmA.Objects) {
            if (o.classId == 115) {
                int p = (int)o.byteStart;
                string mName = AssetFile.ReadAlignedString(ggmA.Data, ref p);
                if (mName == "CerebusOperation" || mName == "OperationsManager" || mName.Contains("TargetPackage") || mName == "OperationInfo") {
                    scriptPids[o.pathId] = mName;
                    Console.WriteLine($"Script {mName} -> pid={o.pathId}");
                }
            }
        }
        // Scan level2, sharedassets1.assets, sharedassets2.assets for CerebusOperation / TargetPackage!
        foreach (string fn in new[] { "level2", "sharedassets1.assets", "sharedassets2.assets", "sharedassets0.assets" }) {
            string fpath = Path.Combine(dir, fn);
            if (!File.Exists(fpath)) continue;
            var af = AssetFile.ReadHeader(fpath, false);
            int ggmId = af.Externals.FindIndex(e => e.Equals("globalgamemanagers.assets", StringComparison.OrdinalIgnoreCase)) + 1;
            using var fs = File.OpenRead(fpath);
            var hdr = new byte[28];
            foreach (var o in af.Objects) {
                if (o.classId != 114 || o.byteSize < 32) continue;
                fs.Position = o.byteStart; fs.ReadExactly(hdr, 0, 28);
                if (BitConverter.ToInt32(hdr, 16) == ggmId && scriptPids.TryGetValue(BitConverter.ToInt64(hdr, 20), out string sName)) {
                    var buf = new byte[Math.Min(o.byteSize, 2048)];
                    fs.Position = o.byteStart; fs.ReadExactly(buf, 0, buf.Length);
                    // Extract printable strings >= 3 chars from buf
                    var strs = new List<string>();
                    int p = 28;
                    string objName = AssetFile.ReadAlignedString(buf, ref p);
                    for (int off = p; off + 4 < buf.Length; off += 4) {
                        int len = BitConverter.ToInt32(buf, off);
                        if (len >= 3 && len <= 80 && off + 4 + len <= buf.Length) {
                            bool ok = true;
                            for (int k = 0; k < len; k++) { byte b = buf[off + 4 + k]; if (b < 32 || b > 126) { ok = false; break; } }
                            if (ok) {
                                strs.Add(Encoding.ASCII.GetString(buf, off + 4, len));
                                off += ((len + 3) & ~3);
                            }
                        }
                    }
                    Console.WriteLine($"[{fn} pid={o.pathId}] {sName} name='{objName}' | strs: {string.Join(" ; ", strs.Distinct().Take(15))}");
                }
            }
        }
        return;
        // 1. Read BotCatalog
        var sa1 = AssetFile.ReadHeader(Path.Combine(dir, "sharedassets1.assets"), false);
        int ggmId1 = sa1.Externals.FindIndex(e => e.Equals("globalgamemanagers.assets", StringComparison.OrdinalIgnoreCase)) + 1;
        var bcNames = new Dictionary<long, string>();
        var archToName = new Dictionary<int, string>();
        using (var fs = File.OpenRead(Path.Combine(dir, "sharedassets1.assets"))) {
            var hdr = new byte[28];
            foreach (var o in sa1.Objects) {
                if (o.classId != 114 || o.byteSize < 28) continue;
                fs.Position = o.byteStart; fs.ReadExactly(hdr, 0, 28);
                if (BitConverter.ToInt32(hdr, 16) == ggmId1 && BitConverter.ToInt64(hdr, 20) == 8426) {
                    var buf = new byte[Math.Min(o.byteSize, 128)];
                    fs.Position = o.byteStart; fs.ReadExactly(buf, 0, buf.Length);
                    int p = 28;
                    bcNames[o.pathId] = AssetFile.ReadAlignedString(buf, ref p);
                }
            }
            var catObj = sa1.Objects.First(x => x.pathId == 64971);
            var catBuf = new byte[catObj.byteSize];
            fs.Position = catObj.byteStart; fs.ReadExactly(catBuf, 0, catBuf.Length);
            // BotCatalog: m_Name(4), Entries.count(4), each BotCatalogEntry = int Archetype (4) + PPtr Config (12) + PPtr Prefab (12) = 28 bytes!
            int p2 = 28;
            AssetFile.ReadAlignedString(catBuf, ref p2);
            int cnt = BitConverter.ToInt32(catBuf, p2); p2 += 4;
            Console.WriteLine($"=== BotCatalog Entries ({cnt}) ===");
            for (int k = 0; k < cnt && p2 + 28 <= catBuf.Length; k++) {
                int arch = BitConverter.ToInt32(catBuf, p2);
                long cpid = BitConverter.ToInt64(catBuf, p2 + 20);
                string bn = bcNames.GetValueOrDefault(cpid, $"pid:{cpid}");
                archToName[arch] = bn;
                Console.WriteLine($"  arch={arch,4} -> {bn}");
                p2 += 28;
            }
        }

        // 2. Parse RaidManager (script pid=6427) in every levelN
        Console.WriteLine("\n=== ENEMIES PER LEVEL (RaidManager) ===");
        for (int i = 2; i < sceneNames.Count; i++) {
            string lvlPath = Path.Combine(dir, $"level{i}");
            if (!File.Exists(lvlPath)) continue;
            var af = AssetFile.ReadHeader(lvlPath, false);
            int ggmId = af.Externals.FindIndex(e => e.Equals("globalgamemanagers.assets", StringComparison.OrdinalIgnoreCase)) + 1;
            if (ggmId <= 0) continue;
            using var fs = File.OpenRead(lvlPath);
            var hdr = new byte[28];
            foreach (var o in af.Objects) {
                if (o.classId != 114 || o.byteSize < 40) continue;
                fs.Position = o.byteStart; fs.ReadExactly(hdr, 0, 28);
                if (BitConverter.ToInt32(hdr, 16) != ggmId || BitConverter.ToInt64(hdr, 20) != 6427) continue;

                var buf = new byte[o.byteSize];
                fs.Position = o.byteStart; fs.ReadExactly(buf, 0, buf.Length);
                int p = 28;
                AssetFile.ReadAlignedString(buf, ref p); // m_Name
                p += 16; // syncDirection(4) + syncMode(4) + syncInterval(4) + ... verified +0x30 on level16!
                int objCnt = BitConverter.ToInt32(buf, p); p += 4;
                for (int j = 0; j < objCnt && p < buf.Length; j++) {
                    AssetFile.ReadAlignedString(buf, ref p);
                    int subCnt = BitConverter.ToInt32(buf, p); p += 4;
                    p += subCnt * 12;
                }
                p += 4; // EXTRACT_TIMER
                int maCnt = BitConverter.ToInt32(buf, p); p += 4;
                p += maCnt * 12;
                p += 4; // GlobalCombatTimer

                int stdCnt = BitConverter.ToInt32(buf, p); p += 4;
                var stds = new List<string>();
                for (int k = 0; k < stdCnt && p + 4 <= buf.Length; k++) {
                    int a = BitConverter.ToInt32(buf, p); p += 4;
                    stds.Add(archToName.GetValueOrDefault(a, $"#{a}"));
                }
                // customBots: List<CustomBotSpawn> (each = int archetype + PPtr spawnPoint? Let's skip or check count)
                int custCnt = (p + 4 <= buf.Length) ? BitConverter.ToInt32(buf, p) : 0; p += 4;
                var custs = new List<string>();
                for (int k = 0; k < custCnt && p + 16 <= buf.Length; k++) {
                    // Check both possible layouts: (int arch, PPtr) or (PPtr, int arch)
                    int v0 = BitConverter.ToInt32(buf, p);
                    int v3 = BitConverter.ToInt32(buf, p + 12);
                    if (archToName.TryGetValue(v0, out var n0)) custs.Add(n0);
                    else if (archToName.TryGetValue(v3, out var n3)) custs.Add(n3);
                    p += 16;
                }
                // hvtSpawnPoints: PPtr[]
                int hvtSpCnt = (p + 4 <= buf.Length) ? BitConverter.ToInt32(buf, p) : 0; p += 4;
                if (hvtSpCnt >= 0 && hvtSpCnt < 100) p += hvtSpCnt * 12;
                int hvtCnt = (p + 4 <= buf.Length) ? BitConverter.ToInt32(buf, p) : 0; p += 4;
                var hvts = new List<string>();
                if (hvtCnt >= 0 && hvtCnt < 50) {
                    for (int k = 0; k < hvtCnt && p + 4 <= buf.Length; k++) {
                        int a = BitConverter.ToInt32(buf, p); p += 4;
                        hvts.Add(archToName.GetValueOrDefault(a, $"#{a}"));
                    }
                }
                string mapName = Path.GetFileNameWithoutExtension(sceneNames[i]);
                if (stds.Count > 0 || custs.Count > 0 || hvts.Count > 0) {
                    Console.WriteLine($"L{i:D2} {mapName,-24} | Std: [{string.Join(", ", stds.Distinct())}] | Cust: [{string.Join(", ", custs.Distinct())}] | HVT: [{string.Join(", ", hvts.Distinct())}]");
                }
            }
        }
    }
}
