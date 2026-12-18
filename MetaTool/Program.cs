using System.Text;

class Program {
    static byte[] Data;
    static int GetOff(int sec) => BitConverter.ToInt32(Data, 8 + sec * 12);
    static int GetSize(int sec) => BitConverter.ToInt32(Data, 8 + sec * 12 + 4);
    static int GetCount(int sec) => BitConverter.ToInt32(Data, 8 + sec * 12 + 8);

    static int StrOff, StrSize;
    static int TOff, TCount, TElem;
    static int MOff, MCount, MElem;
    static int FOff, FCount, FElem;
    static int POff, PCount, PElem;
    static int PaOff, PaCount, PaElem;
    static int DefValOff, DefValCount, DefValDataOff;

    static string GetStr(int idx) {
        if (idx < 0 || idx >= StrSize) return "";
        int start = StrOff + idx;
        int end = start;
        int limit = StrOff + StrSize;
        while (end < limit && Data[end] != 0) end++;
        return Encoding.UTF8.GetString(Data, start, end - start);
    }

    static string TypeName(int ti) {
        if (ti < 0 || ti >= TCount) return $"<t{ti}>";
        int p = TOff + ti * TElem;
        string name = GetStr(BitConverter.ToInt32(Data, p));
        string ns = GetStr(BitConverter.ToInt32(Data, p + 4));
        return string.IsNullOrEmpty(ns) ? name : ns + "." + name;
    }

    static void Main(string[] args) {
        string metaPath = @"M:\Steam\steamapps\common\OPERATOR\OPERATOR_Data\il2cpp_data\Metadata\global-metadata.dat";
        Data = File.ReadAllBytes(metaPath);
        StrOff = GetOff(2); StrSize = GetSize(2);
        TOff = GetOff(19); TCount = GetCount(19); TElem = GetSize(19) / TCount;
        MOff = GetOff(5); MCount = GetCount(5); MElem = GetSize(5) / MCount;
        FOff = GetOff(11); FCount = GetCount(11); FElem = GetSize(11) / FCount;
        POff = GetOff(4); PCount = GetCount(4); PElem = GetSize(4) / PCount;
        PaOff = GetOff(10); PaCount = GetCount(10); PaElem = GetSize(10) / PaCount;
        DefValOff = GetOff(7); DefValCount = GetCount(7); DefValDataOff = GetOff(8);

        string cmd = args.Length > 0 ? args[0] : "types";
        var rest = args.Skip(1).ToArray();
        switch (cmd) {
            case "types":
                DumpTypes(rest, asmOnly: true);
                break;
            case "alltypes":
                DumpTypes(rest, asmOnly: false);
                break;
            case "type":
                foreach (var r in rest) DumpType(r);
                break;
            case "findmember":
                FindMembers(rest, asmOnly: true);
                break;
            case "lits":
                SearchLiterals(rest);
                break;
            case "enum":
                DumpEnum(rest[0]);
                break;
            case "token":
                DumpTypeByIndex(int.Parse(rest[0]));
                break;
            case "commands":
                DumpCommands();
                break;
        }
    }

    static uint ReadCompressedUInt(byte[] d, ref int p) {
        byte b0 = d[p++];
        if (b0 < 0x80) return b0;
        if ((b0 & 0xC0) == 0x80) return (uint)(((b0 & 0x3F) << 8) | d[p++]);
        if ((b0 & 0xE0) == 0xC0) return (uint)(((b0 & 0x1F) << 24) | (d[p++] << 16) | (d[p++] << 8) | d[p++]);
        if (b0 == 0xF0) { uint v = BitConverter.ToUInt32(d, p); p += 4; return v; }
        return 0xFFFFFFFF;
    }

    static void DumpCommands() {
        int adOff = GetOff(25), adSz = GetSize(25);
        int arOff = GetOff(26), arCnt = GetCount(26);
        // Build token -> (typeName, memberName, paramNames) for Assembly-CSharp (methods, properties, fields)
        var tokMap = new Dictionary<uint, string>();
        for (int ti = 0; ti < AsmCSharpTypeEnd; ti++) {
            int p = TOff + ti * TElem;
            string tn = TypeName(ti);
            int ms = BitConverter.ToInt32(Data, p + 30);
            int mc = BitConverter.ToUInt16(Data, p + 48);
            for (int m = 0; m < mc && ms + m < MCount; m++) {
                int mp = MOff + (ms + m) * MElem;
                uint tok = BitConverter.ToUInt32(Data, mp + 20);
                string mn = GetStr(BitConverter.ToInt32(Data, mp));
                int ps = BitConverter.ToInt32(Data, mp + 14);
                int pc = BitConverter.ToUInt16(Data, mp + 30);
                var pns = new List<string>();
                for (int k = 0; k < pc && ps + k < PaCount; k++) pns.Add(GetStr(BitConverter.ToInt32(Data, PaOff + (ps + k) * PaElem)));
                tokMap[tok] = $"{tn}.{mn}({string.Join(", ", pns)})";
            }
            int fs = BitConverter.ToInt32(Data, p + 26);
            int fc = BitConverter.ToUInt16(Data, p + 52);
            for (int f = 0; f < fc && fs + f < FCount; f++) {
                int fp = FOff + (fs + f) * FElem;
                uint tok = BitConverter.ToUInt32(Data, fp + 8);
                tokMap[tok] = $"{tn}.{GetStr(BitConverter.ToInt32(Data, fp))}";
            }
            int prs = BitConverter.ToInt32(Data, p + 34);
            int prc = BitConverter.ToUInt16(Data, p + 50);
            for (int pr = 0; pr < prc && prs + pr < PCount; pr++) {
                int pp = POff + (prs + pr) * PElem;
                uint tok = BitConverter.ToUInt32(Data, pp + 16);
                tokMap[tok] = $"{tn}.{GetStr(BitConverter.ToInt32(Data, pp))}";
            }
        }
        // Scan attributeDataRange for QFSW.QC.CommandAttribute (ctors 156556..156560) and DevCommandAttribute (11296)
        int found = 0;
        for (int i = 0; i < arCnt - 1; i++) {
            uint tok = BitConverter.ToUInt32(Data, arOff + i * 8);
            int start = BitConverter.ToInt32(Data, arOff + i * 8 + 4);
            int end = BitConverter.ToInt32(Data, arOff + (i + 1) * 8 + 4);
            if (start < 0 || end <= start || end > adSz) continue;
            if (!tokMap.TryGetValue(tok, out string member)) continue;
            int p = adOff + start;
            int lim = adOff + end;
            uint cnt = ReadCompressedUInt(Data, ref p);
            if (cnt == 0 || cnt > 30 || p + cnt * 4 > lim) continue;
            bool hasCmd = false, hasDev = false;
            for (int a = 0; a < cnt; a++) {
                uint raw = BitConverter.ToUInt32(Data, p); p += 4;
                int ctorIdx = (int)((raw & 0x3FFFFFFF) >> 1);
                if (ctorIdx >= 156556 && ctorIdx <= 156560) hasCmd = true;
                if (ctorIdx == 11296) hasDev = true;
            }
            if (!hasCmd) continue;
            found++;
            // Extract strings encoded as 0x0E <len*2> <utf8>
            var strs = new List<string>();
            for (int sp = p; sp + 2 < lim; sp++) {
                if (Data[sp] == 0x0E) {
                    int s2 = sp + 1;
                    uint encLen = ReadCompressedUInt(Data, ref s2);
                    int slen = (int)(encLen >> 1);
                    if (slen >= 1 && slen <= 200 && s2 + slen <= lim) {
                        bool ok = true;
                        for (int k = 0; k < slen; k++) { byte b = Data[s2 + k]; if (b < 9 || (b > 13 && b < 32) || b > 126) { ok = false; break; } }
                        if (ok) {
                            strs.Add(Encoding.UTF8.GetString(Data, s2, slen));
                            sp = s2 + slen - 1;
                        }
                    }
                }
            }
            Console.WriteLine($"{(hasDev ? "[DEV] " : "      ")}{member,-60} | {string.Join(" || ", strs)}");
        }
        Console.WriteLine($"\nTotal Assembly-CSharp [Command] entries: {found}");
    }

    static int AsmCSharpTypeEnd = 15376;

    static void DumpTypes(string[] kws, bool asmOnly) {
        int limit = asmOnly ? AsmCSharpTypeEnd : TCount;
        for (int i = 0; i < limit; i++) {
            string tn = TypeName(i);
            foreach (var kw in kws) {
                if (tn.Contains(kw, StringComparison.OrdinalIgnoreCase)) {
                    int p = TOff + i * TElem;
                    int mCnt = BitConverter.ToUInt16(Data, p + 48);
                    int fCnt = BitConverter.ToUInt16(Data, p + 52);
                    Console.WriteLine($"[{i}] {tn} (fields={fCnt}, methods={mCnt})");
                    break;
                }
            }
        }
    }

    static void DumpType(string pat) {
        bool exact = false;
        if (pat.StartsWith("=")) { exact = true; pat = pat.Substring(1); }
        int hits = 0;
        for (int i = 0; i < TCount; i++) {
            string tn = TypeName(i);
            bool match = exact
                ? (tn.Equals(pat, StringComparison.OrdinalIgnoreCase) || tn.EndsWith("." + pat, StringComparison.OrdinalIgnoreCase))
                : tn.Contains(pat, StringComparison.OrdinalIgnoreCase);
            if (match && i < AsmCSharpTypeEnd) {
                DumpTypeByIndex(i);
                hits++;
                if (hits >= 15) { Console.WriteLine("... (limit 15)"); break; }
            }
        }
        if (hits == 0) {
            for (int i = AsmCSharpTypeEnd; i < TCount; i++) {
                string tn = TypeName(i);
                bool match = exact
                    ? (tn.Equals(pat, StringComparison.OrdinalIgnoreCase) || tn.EndsWith("." + pat, StringComparison.OrdinalIgnoreCase))
                    : tn.Contains(pat, StringComparison.OrdinalIgnoreCase);
                if (match) {
                    DumpTypeByIndex(i);
                    hits++;
                    if (hits >= 10) break;
                }
            }
        }
    }

    static void DumpTypeByIndex(int i) {
        int p = TOff + i * TElem;
        string tn = TypeName(i);
        int fieldStart = BitConverter.ToInt32(Data, p + 26);
        int methodStart = BitConverter.ToInt32(Data, p + 30);
        int propStart = BitConverter.ToInt32(Data, p + 38);
        int mCnt = BitConverter.ToUInt16(Data, p + 48);
        int pCnt = BitConverter.ToUInt16(Data, p + 50);
        int fCnt = BitConverter.ToUInt16(Data, p + 52);
        int token = BitConverter.ToInt32(Data, p + 68);
        Console.WriteLine($"\n=== Type[{i}] {tn} (tok=0x{token:X8}, f={fCnt}@{fieldStart}, m={mCnt}@{methodStart}, p={pCnt}@{propStart}) ===");
        if (fieldStart >= 0 && fCnt > 0) {
            for (int f = 0; f < fCnt && fieldStart + f < FCount; f++) {
                int fp = FOff + (fieldStart + f) * FElem;
                string fn = GetStr(BitConverter.ToInt32(Data, fp));
                int fType = BitConverter.ToInt32(Data, fp + 4);
                int fTok = BitConverter.ToInt32(Data, fp + 8);
                Console.WriteLine($"  F[{fieldStart+f}] {fn} (typeIdx={fType}, tok=0x{fTok:X8})");
            }
        }
        if (methodStart >= 0 && mCnt > 0) {
            for (int m = 0; m < mCnt && methodStart + m < MCount; m++) {
                int mp = MOff + (methodStart + m) * MElem;
                string mn = GetStr(BitConverter.ToInt32(Data, mp));
                int paramStart = BitConverter.ToInt32(Data, mp + 14);
                int paramCount = BitConverter.ToUInt16(Data, mp + 30);
                int mTok = BitConverter.ToInt32(Data, mp + 20);
                int mFlags = BitConverter.ToUInt16(Data, mp + 24);
                var pNames = new List<string>();
                if (paramStart >= 0 && paramCount > 0) {
                    for (int k = 0; k < paramCount && paramStart + k < PaCount; k++) {
                        int pap = PaOff + (paramStart + k) * PaElem;
                        pNames.Add(GetStr(BitConverter.ToInt32(Data, pap)));
                    }
                }
                Console.WriteLine($"  M[{methodStart+m}] {mn}({string.Join(", ", pNames)}) [tok=0x{mTok:X8}, fl=0x{mFlags:X4}]");
            }
        }
    }

    static void DumpEnum(string pat) {
        for (int i = 0; i < TCount; i++) {
            string tn = TypeName(i);
            if (!tn.Equals(pat, StringComparison.OrdinalIgnoreCase) && !tn.EndsWith("." + pat, StringComparison.OrdinalIgnoreCase)) continue;
            int p = TOff + i * TElem;
            int fieldStart = BitConverter.ToInt32(Data, p + 26);
            int fCnt = BitConverter.ToUInt16(Data, p + 52);
            Console.WriteLine($"=== Enum[{i}] {tn} (f={fCnt}@{fieldStart}) ===");
            // build lookup from fieldIndex -> default value
            var defs = new Dictionary<int, int>();
            for (int d = 0; d < DefValCount; d++) {
                int dp = DefValOff + d * 12;
                int fi = BitConverter.ToInt32(Data, dp);
                int ti = BitConverter.ToInt32(Data, dp + 4);
                int di = BitConverter.ToInt32(Data, dp + 8);
                if (fi >= fieldStart && fi < fieldStart + fCnt) defs[fi] = di;
            }
            for (int f = 0; f < fCnt && fieldStart + f < FCount; f++) {
                int fi = fieldStart + f;
                int fp = FOff + fi * FElem;
                string fn = GetStr(BitConverter.ToInt32(Data, fp));
                string val = defs.TryGetValue(fi, out int di) ? BitConverter.ToInt32(Data, DefValDataOff + di).ToString() : "?";
                Console.WriteLine($"  {fn} = {val}");
            }
        }
    }

    static void FindMembers(string[] kws, bool asmOnly) {
        int limit = asmOnly ? AsmCSharpTypeEnd : TCount;
        int hits = 0;
        for (int i = 0; i < limit; i++) {
            int p = TOff + i * TElem;
            int fieldStart = BitConverter.ToInt32(Data, p + 26);
            int methodStart = BitConverter.ToInt32(Data, p + 30);
            int mCnt = BitConverter.ToUInt16(Data, p + 48);
            int fCnt = BitConverter.ToUInt16(Data, p + 52);
            string tn = null;
            if (fieldStart >= 0 && fCnt > 0) {
                for (int f = 0; f < fCnt && fieldStart + f < FCount; f++) {
                    string fn = GetStr(BitConverter.ToInt32(Data, FOff + (fieldStart + f) * FElem));
                    foreach (var kw in kws) {
                        if (fn.Contains(kw, StringComparison.OrdinalIgnoreCase)) {
                            tn ??= TypeName(i);
                            Console.WriteLine($"F {tn}.{fn}");
                            hits++;
                            break;
                        }
                    }
                }
            }
            if (methodStart >= 0 && mCnt > 0) {
                for (int m = 0; m < mCnt && methodStart + m < MCount; m++) {
                    string mn = GetStr(BitConverter.ToInt32(Data, MOff + (methodStart + m) * MElem));
                    foreach (var kw in kws) {
                        if (mn.Contains(kw, StringComparison.OrdinalIgnoreCase)) {
                            tn ??= TypeName(i);
                            Console.WriteLine($"M {tn}.{mn} [idx={methodStart+m}]");
                            hits++;
                            break;
                        }
                    }
                }
            }
            if (hits > 250) { Console.WriteLine("... truncated"); break; }
        }
    }

    static void SearchLiterals(string[] kws) {
        int lOff = GetOff(0), lCount = GetCount(0), dOff = GetOff(1), dSize = GetSize(1);
        for (int i = 0; i < lCount - 1; i++) {
            int s0 = BitConverter.ToInt32(Data, lOff + i * 4);
            int s1 = BitConverter.ToInt32(Data, lOff + (i + 1) * 4);
            if (s0 < 0 || s1 < s0 || s1 > dSize) continue;
            string s = Encoding.UTF8.GetString(Data, dOff + s0, s1 - s0);
            foreach (var kw in kws) {
                if (s.Contains(kw, StringComparison.OrdinalIgnoreCase)) {
                    Console.WriteLine($"[lit {i}] {s.Replace("\n", "\\n").Replace("\r", "")}");
                    break;
                }
            }
        }
    }
}
