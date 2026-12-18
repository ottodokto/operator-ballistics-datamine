using System.Text;
using Iced.Intel;

class Program {
    struct Section {
        public string Name;
        public uint VA, VSize, RawOff, RawSize;
    }

    static byte[] PE;
    static ulong ImageBase;
    static List<Section> Secs = new();
    static ulong[] MethodPtrs;
    static Dictionary<ulong, List<string>> AddrToNames = new();
    static Dictionary<string, List<(uint tok, ulong va, string sig)>> NameToMethods = new(StringComparer.OrdinalIgnoreCase);

    // Metadata v108
    static byte[] Meta;
    static int StrOff, StrSize, TOff, TCount, TElem, MOff, MCount, MElem, FOff, FCount, FElem;
    static int PaOff, PaCount, PaElem;
    static int LitOff, LitCount, LitDataOff, LitDataSize;

    static int GetMetaOff(int sec) => BitConverter.ToInt32(Meta, 8 + sec * 12);
    static int GetMetaSize(int sec) => BitConverter.ToInt32(Meta, 8 + sec * 12 + 4);
    static int GetMetaCount(int sec) => BitConverter.ToInt32(Meta, 8 + sec * 12 + 8);
    static string GetStr(int idx) {
        if (idx < 0 || idx >= StrSize) return "";
        int s = StrOff + idx, e = s, lim = StrOff + StrSize;
        while (e < lim && Meta[e] != 0) e++;
        return Encoding.UTF8.GetString(Meta, s, e - s);
    }
    static string TypeName(int ti) {
        if (ti < 0 || ti >= TCount) return "";
        int p = TOff + ti * TElem;
        string n = GetStr(BitConverter.ToInt32(Meta, p));
        string ns = GetStr(BitConverter.ToInt32(Meta, p + 4));
        return string.IsNullOrEmpty(ns) ? n : ns + "." + n;
    }

    static int VaToOff(ulong va) {
        if (va < ImageBase) return -1;
        uint rva = (uint)(va - ImageBase);
        foreach (var s in Secs) {
            if (rva >= s.VA && rva < s.VA + s.RawSize) {
                return (int)(s.RawOff + (rva - s.VA));
            }
        }
        return -1;
    }

    static bool IsDataVa(ulong va) {
        if (va < ImageBase) return false;
        uint rva = (uint)(va - ImageBase);
        foreach (var s in Secs) {
            if (s.Name == ".rdata" || s.Name == ".data") {
                if (rva >= s.VA && rva < s.VA + s.VSize) return true;
            }
        }
        return false;
    }

    static bool IsCodeVa(ulong va) {
        if (va < ImageBase) return false;
        uint rva = (uint)(va - ImageBase);
        foreach (var s in Secs) {
            if (s.Name == ".text" || s.Name == "il2cpp") {
                if (rva >= s.VA && rva < s.VA + s.VSize) return true;
            }
        }
        return false;
    }

    static Dictionary<ulong, ulong> FuncEnds = new();

    static void ParsePE() {
        int peOff = BitConverter.ToInt32(PE, 0x3C);
        ushort numSec = BitConverter.ToUInt16(PE, peOff + 6);
        ushort optSize = BitConverter.ToUInt16(PE, peOff + 20);
        int opt = peOff + 24;
        ImageBase = BitConverter.ToUInt64(PE, opt + 24);
        int secOff = opt + optSize;
        for (int i = 0; i < numSec; i++) {
            int p = secOff + i * 40;
            string name = Encoding.ASCII.GetString(PE, p, 8).TrimEnd('\0');
            Secs.Add(new Section {
                Name = name,
                VSize = BitConverter.ToUInt32(PE, p + 8),
                VA = BitConverter.ToUInt32(PE, p + 12),
                RawSize = BitConverter.ToUInt32(PE, p + 16),
                RawOff = BitConverter.ToUInt32(PE, p + 20)
            });
        }
        // Parse .pdata for exact function boundaries!
        var pdata = Secs.FirstOrDefault(s => s.Name == ".pdata");
        if (pdata.RawSize > 0) {
            for (int off = (int)pdata.RawOff; off + 12 <= pdata.RawOff + pdata.RawSize; off += 12) {
                uint begin = BitConverter.ToUInt32(PE, off);
                uint end = BitConverter.ToUInt32(PE, off + 4);
                if (begin == 0) break;
                FuncEnds[ImageBase + begin] = ImageBase + end;
            }
        }
    }

    static void LoadSymbols() {
        string metaPath = @"M:\Steam\steamapps\common\OPERATOR\OPERATOR_Data\il2cpp_data\Metadata\global-metadata.dat";
        Meta = File.ReadAllBytes(metaPath);
        LitOff = GetMetaOff(0); LitCount = GetMetaCount(0); LitDataOff = GetMetaOff(1); LitDataSize = GetMetaSize(1);
        StrOff = GetMetaOff(2); StrSize = GetMetaSize(2);
        TOff = GetMetaOff(19); TCount = GetMetaCount(19); TElem = GetMetaSize(19) / TCount;
        MOff = GetMetaOff(5); MCount = GetMetaCount(5); MElem = GetMetaSize(5) / MCount;
        FOff = GetMetaOff(11); FCount = GetMetaCount(11); FElem = GetMetaSize(11) / FCount;
        PaOff = GetMetaOff(10); PaCount = GetMetaCount(10); PaElem = GetMetaSize(10) / PaCount;

        string binPath = @"M:\Util\datamining\OPERATOR\asm_methods.bin";
        using (var br = new BinaryReader(File.OpenRead(binPath))) {
            ulong ib = br.ReadUInt64();
            uint mc = br.ReadUInt32();
            MethodPtrs = new ulong[mc];
            for (uint i = 0; i < mc; i++) MethodPtrs[i] = br.ReadUInt64();
        }

        // Index all Assembly-CSharp methods (Image[0], typeStart=0, typeCount=15376? actually stop when method token wraps)
        for (int m = 0; m < MethodPtrs.Length; m++) {
            int mp = MOff + m * MElem;
            uint tok = BitConverter.ToUInt32(Meta, mp + 20);
            uint rid = tok & 0x00FFFFFF;
            if (rid == 0 || rid > MethodPtrs.Length) continue;
            ulong va = MethodPtrs[rid - 1];
            string mn = GetStr(BitConverter.ToInt32(Meta, mp));
            int dt = BitConverter.ToUInt16(Meta, mp + 4);
            string tn = TypeName(dt);
            string full = $"{tn}.{mn}";
            if (va != 0) {
                if (!AddrToNames.TryGetValue(va, out var list)) AddrToNames[va] = list = new();
                list.Add(full);
            }
            if (!NameToMethods.TryGetValue(full, out var ml)) NameToMethods[full] = ml = new();
            int ps = BitConverter.ToInt32(Meta, mp + 14);
            int pc = BitConverter.ToUInt16(Meta, mp + 30);
            var pns = new List<string>();
            for (int k = 0; k < pc && ps >= 0 && ps + k < PaCount; k++)
                pns.Add(GetStr(BitConverter.ToInt32(Meta, PaOff + (ps + k) * PaElem)));
            ml.Add((tok, va, $"{full}({string.Join(", ", pns)})"));
        }
    }

    static string TryAnnotateFloat(Instruction ins, ulong ripTarget) {
        int off = VaToOff(ripTarget);
        if (off < 0 || off + 8 > PE.Length) return null;
        string mn = ins.Mnemonic.ToString().ToLowerInvariant();
        if (mn.Contains("sd") || ins.Op1Kind == OpKind.Memory && ins.MemorySize == MemorySize.Float64) {
            double d = BitConverter.ToDouble(PE, off);
            return $"double={d:G6}";
        }
        if (mn.Contains("ss") || mn.Contains("ps")) {
            float f = BitConverter.ToSingle(PE, off);
            uint u = BitConverter.ToUInt32(PE, off);
            return $"float={f:G6} (0x{u:X8})";
        }
        return null;
    }

    static void DisasmMethod(ulong va, string label, int maxBytes = 0x2000) {
        int off = VaToOff(va);
        if (off < 0) { Console.WriteLine($"Bad VA 0x{va:X} for {label}"); return; }
        ulong endVa = FuncEnds.TryGetValue(va, out ulong fe) ? fe : va + (ulong)maxBytes;
        int len = (int)Math.Min((ulong)maxBytes, endVa - va);
        if (len <= 0) len = Math.Min(maxBytes, 0x800);
        Console.WriteLine($"\n========== {label} @ 0x{va:X} (len=0x{len:X}, end=0x{endVa:X}) ==========");

        var code = new ByteArrayCodeReader(PE, off, len);
        var decoder = Iced.Intel.Decoder.Create(64, code);
        decoder.IP = va;
        var fmt = new IntelFormatter();
        fmt.Options.HexPrefix = "0x";
        fmt.Options.HexSuffix = null;
        var output = new StringOutput();
        ulong stopIp = va + (ulong)len;

        int consecutiveInt3 = 0;
        while (decoder.IP < stopIp) {
            decoder.Decode(out var ins);
            if (ins.IsInvalid) break;
            if (ins.Mnemonic == Mnemonic.Int3) {
                consecutiveInt3++;
                if (consecutiveInt3 >= 2 && !FuncEnds.ContainsKey(va)) break;
                continue;
            }
            consecutiveInt3 = 0;
            output.Reset();
            fmt.Format(ins, output);
            var notes = new List<string>();
            if (ins.IsCallNear || ins.IsJmpNear) {
                ulong tgt = ins.NearBranchTarget;
                if (AddrToNames.TryGetValue(tgt, out var names)) {
                    notes.Add("-> " + string.Join(" | ", names.Take(2)));
                } else {
                    notes.Add($"-> sub_{tgt:X}");
                }
            }
            if (ins.IsIPRelativeMemoryOperand) {
                ulong tgt = ins.IPRelativeMemoryAddress;
                string fnote = TryAnnotateFloat(ins, tgt);
                if (fnote != null) notes.Add(fnote);
                else {
                    int tOff = VaToOff(tgt);
                    if (tOff >= 0 && tOff + 8 <= PE.Length && IsDataVa(tgt)) {
                        ulong val = BitConverter.ToUInt64(PE, tOff);
                        if (val != 0 && IsDataVa(val)) notes.Add($"ptr->0x{val:X}");
                    }
                }
            }
            string noteStr = notes.Count > 0 ? "  ; " + string.Join(" ", notes) : "";
            Console.WriteLine($"  {ins.IP:X10}: {output.ToStringAndReset()}{noteStr}");
        }
    }

    static void Main(string[] args) {
        PE = File.ReadAllBytes(@"M:\Steam\steamapps\common\OPERATOR\GameAssembly.dll");
        ParsePE();
        LoadSymbols();

        string cmd = args.Length > 0 ? args[0] : "dis";
        if (cmd == "dis") {
            foreach (var q in args.Skip(1)) {
                if (q.StartsWith("0x")) {
                    ulong va = Convert.ToUInt64(q, 16);
                    string lbl = AddrToNames.TryGetValue(va, out var ns) ? string.Join("|", ns) : $"sub_{va:X}";
                    DisasmMethod(va, lbl);
                } else if (NameToMethods.TryGetValue(q, out var ms)) {
                    foreach (var m in ms) DisasmMethod(m.va, m.sig);
                } else {
                    var matches = NameToMethods.Where(kv => kv.Key.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(20).ToList();
                    foreach (var kv in matches)
                        foreach (var m in kv.Value)
                            Console.WriteLine($"MATCH 0x{m.va:X} tok=0x{m.tok:X8} {m.sig}");
                }
            }
        } else if (cmd == "callers") {
            string targetName = args[1];
            if (!NameToMethods.TryGetValue(targetName, out var ms)) { Console.WriteLine("Not found"); return; }
            var targets = new HashSet<ulong>(ms.Select(m => m.va));
            var il2cpp = Secs.First(s => s.Name == "il2cpp");
            // scan for E8 rel32
            for (int off = (int)il2cpp.RawOff; off + 5 < il2cpp.RawOff + il2cpp.RawSize; off++) {
                if (PE[off] == 0xE8) {
                    int rel = BitConverter.ToInt32(PE, off + 1);
                    ulong curVa = ImageBase + il2cpp.VA + (uint)(off - il2cpp.RawOff);
                    ulong tgt = (ulong)((long)curVa + 5 + rel);
                    if (targets.Contains(tgt)) {
                        // find owning function start
                        var owner = FuncEnds.Where(kv => curVa >= kv.Key && curVa < kv.Value).Select(kv => kv.Key).FirstOrDefault();
                        string oname = (owner != 0 && AddrToNames.TryGetValue(owner, out var ns)) ? string.Join("|", ns) : $"sub_{owner:X}";
                        Console.WriteLine($"CALL at 0x{curVa:X} in {oname} (@0x{owner:X})");
                    }
                }
            }
        } else if (cmd == "fields") {
            // Dump C# field offsets? We'll infer or read from FieldOffset table if needed.
            string q = args[1];
            for (int i = 0; i < TCount; i++) {
                if (TypeName(i).Equals(q, StringComparison.OrdinalIgnoreCase)) {
                    int p = TOff + i * TElem;
                    int fs = BitConverter.ToInt32(Meta, p + 26);
                    int fc = BitConverter.ToUInt16(Meta, p + 52);
                    for (int f = 0; f < fc; f++) {
                        int fp = FOff + (fs + f) * FElem;
                        Console.WriteLine($"  F[{f}] {GetStr(BitConverter.ToInt32(Meta, fp))}");
                    }
                }
            }
        }
    }
}
