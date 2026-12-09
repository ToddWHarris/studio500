// Copyright (c) Bartlow Enterprises. All rights reserved.
// zlib-format compressor that gives the same bytes as classic zlib (deflate.c / trees.c, Jean-loup Gailly and Mark
// Adler) at level 6, window 15 bits, memory level 8, default strategy: the settings RSLogix 500 uses for the
// compressed .RSS sections (7 Dec 2026: Python zlib.compressobj(6, DEFLATED, 15, 8) reproduces every compressed
// ObjectData of a station byte for byte). .NET 10's ZLibStream uses zlib-ng and gives different (still valid)
// bytes, so an .RSS written with it could never match RSLogix's own file. This is a straight port of the classic
// algorithm (lazy matching deflate_slow, hash chains, Huffman trees built as in trees.c), including the window
// memory behaviour (slide by copy, zeroing past the data) that decides ties near the end of the input.
// Proof: Verify (RssWriteChecks) recompresses every compressed section of every .RSS on the box and compares bytes.
namespace Studio500.Ladder.Rss;

public static class ZlibDeflate
{
    const int WBits = 15, WSize = 1 << WBits, WMask = WSize - 1, WindowSize = 2 * WSize;
    const int HashBits = 15, HashSize = 1 << HashBits, HashMask = HashSize - 1, HashShift = (HashBits + 3 - 1) / 3;
    const int MinMatch = 3, MaxMatch = 258, MinLookahead = MaxMatch + MinMatch + 1, MaxDist = WSize - MinLookahead;
    const int TooFar = 4096, WinInit = MaxMatch;
    const int GoodLength = 8, MaxLazy = 16, NiceLength = 128, MaxChain = 128;   // configuration_table[6]
    const int LitBufSize = 1 << (8 + 6);
    const int LengthCodes = 29, Literals = 256, LCodes = Literals + 1 + LengthCodes, DCodes = 30, BLCodes = 19;
    const int HeapSize = 2 * LCodes + 1, MaxBits = 15, MaxBlBits = 7, EndBlock = 256;
    const int Rep3_6 = 16, RepZ3_10 = 17, RepZ11_138 = 18;

    static readonly int[] ExtraLBits = { 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0 };
    static readonly int[] ExtraDBits = { 0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13 };
    static readonly int[] ExtraBlBits = { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 3, 7 };
    static readonly int[] BlOrder = { 16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15 };
    static readonly int[] BaseLength = new int[LengthCodes], BaseDist = new int[DCodes];
    static readonly byte[] LengthCode = new byte[256], DistCode = new byte[512];
    static readonly int[] StaticLLen = new int[LCodes + 2], StaticLCode = new int[LCodes + 2], StaticDLen = new int[DCodes], StaticDCode = new int[DCodes];

    static ZlibDeflate()
    {
        int length = 0, code;
        for (code = 0; code < LengthCodes - 1; code++)
        {
            BaseLength[code] = length;
            for (int n = 0; n < (1 << ExtraLBits[code]); n++) LengthCode[length++] = (byte)code;
        }
        LengthCode[length - 1] = (byte)code;
        int dist = 0;
        for (code = 0; code < 16; code++)
        {
            BaseDist[code] = dist;
            for (int n = 0; n < (1 << ExtraDBits[code]); n++) DistCode[dist++] = (byte)code;
        }
        dist >>= 7;
        for (; code < DCodes; code++)
        {
            BaseDist[code] = dist << 7;
            for (int n = 0; n < (1 << (ExtraDBits[code] - 7)); n++) DistCode[256 + dist++] = (byte)code;
        }
        var blCount = new int[MaxBits + 1];
        int k = 0;
        while (k <= 143) { StaticLLen[k++] = 8; blCount[8]++; }
        while (k <= 255) { StaticLLen[k++] = 9; blCount[9]++; }
        while (k <= 279) { StaticLLen[k++] = 7; blCount[7]++; }
        while (k <= 287) { StaticLLen[k++] = 8; blCount[8]++; }
        GenCodes(StaticLLen, StaticLCode, LCodes + 1, blCount);
        for (k = 0; k < DCodes; k++) { StaticDLen[k] = 5; StaticDCode[k] = BiReverse(k, 5); }
    }

    static int BiReverse(int code, int len) { int res = 0; do { res |= code & 1; code >>= 1; res <<= 1; } while (--len > 0); return res >> 1; }
    static int DCode(int dist) => dist < 256 ? DistCode[dist] : DistCode[256 + (dist >> 7)];

    static void GenCodes(int[] len, int[] codeOut, int maxCode, int[] blCount)
    {
        var next = new int[MaxBits + 1]; int code = 0;
        for (int bits = 1; bits <= MaxBits; bits++) { code = (code + blCount[bits - 1]) << 1; next[bits] = code; }
        for (int n = 0; n <= maxCode; n++) { int l = len[n]; if (l == 0) continue; codeOut[n] = BiReverse(next[l]++, l); }
    }

    /// <summary>Adler-32 as defined in RFC 1950.</summary>
    public static uint Adler32(ReadOnlySpan<byte> d)
    {
        uint a = 1, b = 0;
        foreach (var x in d) { a = (a + x) % 65521; b = (b + a) % 65521; }
        return (b << 16) | a;
    }

    /// <summary>zlib stream (header 78 9C, deflate data, Adler-32) of data, as classic zlib level 6 writes it.</summary>
    public static byte[] Compress(ReadOnlySpan<byte> data) => new State(data.ToArray()).Run();

    sealed class Tree(int elems, int[]? sLen, int extraBase, int[]? extra, int maxLength)
    {
        public readonly int[] Freq = new int[HeapSize], Len = new int[HeapSize], Code = new int[HeapSize], Dad = new int[HeapSize];
        public int MaxCode, Elems = elems, ExtraBase = extraBase, MaxLength = maxLength;
        public int[]? SLen = sLen; public int[]? Extra = extra;
    }

    sealed class State
    {
        readonly byte[] _in; int _inPos;
        readonly byte[] _window = new byte[WindowSize];
        readonly int[] _head = new int[HashSize], _prev = new int[WSize];
        int _insH, _strstart, _matchStart, _lookahead, _prevLength = MinMatch - 1, _matchLength = MinMatch - 1, _prevMatch, _insert;
        bool _matchAvailable; long _blockStart; long _highWater;
        readonly int[] _symDist = new int[LitBufSize], _symLc = new int[LitBufSize]; int _symNext;
        readonly Tree _l = new(LCodes, StaticLLen, Literals + 1, ExtraLBits, MaxBits);
        readonly Tree _d = new(DCodes, StaticDLen, 0, ExtraDBits, MaxBits);
        readonly Tree _bl = new(BLCodes, null, 0, ExtraBlBits, MaxBlBits);
        readonly int[] _blCount = new int[MaxBits + 1];
        readonly int[] _heap = new int[2 * LCodes + 1]; int _heapLen, _heapMax;
        readonly int[] _depth = new int[2 * LCodes + 1];
        long _optLen, _staticLen;
        readonly MemoryStream _out = new(); ulong _bitBuf; int _bitCount;

        public State(byte[] input) { _in = input; InitBlock(); }

        void InitBlock()
        {
            for (int n = 0; n < LCodes; n++) _l.Freq[n] = 0;
            for (int n = 0; n < DCodes; n++) _d.Freq[n] = 0;
            for (int n = 0; n < BLCodes; n++) _bl.Freq[n] = 0;
            _l.Freq[EndBlock] = 1; _optLen = _staticLen = 0; _symNext = 0;
        }

        void SendBits(int value, int length)
        {
            _bitBuf |= (ulong)(uint)value << _bitCount; _bitCount += length;
            while (_bitCount >= 16) { _out.WriteByte((byte)_bitBuf); _out.WriteByte((byte)(_bitBuf >> 8)); _bitBuf >>= 16; _bitCount -= 16; }
        }
        void BiWindup()
        {
            if (_bitCount > 8) { _out.WriteByte((byte)_bitBuf); _out.WriteByte((byte)(_bitBuf >> 8)); }
            else if (_bitCount > 0) _out.WriteByte((byte)_bitBuf);
            _bitBuf = 0; _bitCount = 0;
        }

        public byte[] Run()
        {
            _out.WriteByte(0x78); _out.WriteByte(0x9C);
            DeflateSlow();
            uint ad = Adler32(_in);
            _out.WriteByte((byte)(ad >> 24)); _out.WriteByte((byte)(ad >> 16)); _out.WriteByte((byte)(ad >> 8)); _out.WriteByte((byte)ad);
            return _out.ToArray();
        }

        void UpdateHash(int c) => _insH = ((_insH << HashShift) ^ c) & HashMask;
        int InsertString(int str)
        {
            UpdateHash(_window[str + MinMatch - 1]);
            int h = _prev[str & WMask] = _head[_insH];
            _head[_insH] = str;
            return h;
        }

        void FillWindow()
        {
            do
            {
                int more = (int)(WindowSize - (long)_lookahead - _strstart);
                if (_strstart >= WSize + MaxDist)
                {
                    Array.Copy(_window, WSize, _window, 0, WSize - more);
                    _matchStart -= WSize; _strstart -= WSize; _blockStart -= WSize;
                    if (_insert > _strstart) _insert = _strstart;
                    for (int i = 0; i < HashSize; i++) { int m = _head[i]; _head[i] = m >= WSize ? m - WSize : 0; }
                    for (int i = 0; i < WSize; i++) { int m = _prev[i]; _prev[i] = m >= WSize ? m - WSize : 0; }
                    more += WSize;
                }
                if (_inPos >= _in.Length) break;
                int n = Math.Min(more, _in.Length - _inPos);
                Array.Copy(_in, _inPos, _window, _strstart + _lookahead, n);
                _inPos += n; _lookahead += n;
                if (_lookahead + _insert >= MinMatch)
                {
                    int str = _strstart - _insert;
                    _insH = _window[str];
                    UpdateHash(_window[str + 1]);
                    while (_insert > 0)
                    {
                        UpdateHash(_window[str + MinMatch - 1]);
                        _prev[str & WMask] = _head[_insH];
                        _head[_insH] = str;
                        str++; _insert--;
                        if (_lookahead + _insert < MinMatch) break;
                    }
                }
            } while (_lookahead < MinLookahead && _inPos < _in.Length);
            if (_highWater < WindowSize)
            {
                long curr = _strstart + (long)_lookahead, init;
                if (_highWater < curr)
                {
                    init = Math.Min(WindowSize - curr, WinInit);
                    Array.Clear(_window, (int)curr, (int)init);
                    _highWater = curr + init;
                }
                else if (_highWater < curr + WinInit)
                {
                    init = Math.Min(curr + WinInit - _highWater, WindowSize - _highWater);
                    Array.Clear(_window, (int)_highWater, (int)init);
                    _highWater += init;
                }
            }
        }

        int LongestMatch(int curMatch)
        {
            int chainLength = MaxChain;
            int scan = _strstart, bestLen = _prevLength, nice = NiceLength;
            int limit = _strstart > MaxDist ? _strstart - MaxDist : 0;
            int strend = _strstart + MaxMatch;
            byte scanEnd1 = _window[scan + bestLen - 1], scanEnd = _window[scan + bestLen];
            if (_prevLength >= GoodLength) chainLength >>= 2;
            if (nice > _lookahead) nice = _lookahead;
            var w = _window;
            do
            {
                int match = curMatch;
                if (w[match + bestLen] != scanEnd || w[match + bestLen - 1] != scanEnd1 || w[match] != w[scan] || w[match + 1] != w[scan + 1]) continue;
                int s = scan + 2, m = match + 2;
                // zlib: do {} while (*++scan == *++match && ... && scan < strend); compares from scan+3 on
                // (scan[2] == match[2] is implied by the hash), at most up to strend.
                while (true)
                {
                    s++; m++;
                    if (w[s] != w[m] || s >= strend) break;
                }
                // C loop: 8 comparisons per round; it stops at the first mismatch or when scan reaches strend.
                if (s > strend) s = strend;
                int len = MaxMatch - (strend - s);
                if (len > bestLen)
                {
                    _matchStart = curMatch; bestLen = len;
                    if (len >= nice) break;
                    scanEnd1 = w[scan + bestLen - 1]; scanEnd = w[scan + bestLen];
                }
            } while ((curMatch = _prev[curMatch & WMask]) > limit && --chainLength != 0);
            return bestLen <= _lookahead ? bestLen : _lookahead;
        }

        bool TallyLit(int c) { _symDist[_symNext] = 0; _symLc[_symNext] = c; _symNext++; _l.Freq[c]++; return _symNext == LitBufSize - 1; }
        bool TallyDist(int dist, int len)
        {
            _symDist[_symNext] = dist; _symLc[_symNext] = len; _symNext++;
            dist--;
            _l.Freq[LengthCode[len] + Literals + 1]++;
            _d.Freq[DCode(dist)]++;
            return _symNext == LitBufSize - 1;
        }

        void FlushBlock(bool last)
        {
            FlushBlockCore(_blockStart >= 0 ? (int)_blockStart : -1, (int)(_strstart - _blockStart), last);
            _blockStart = _strstart;
        }

        void DeflateSlow()
        {
            for (; ; )
            {
                if (_lookahead < MinLookahead)
                {
                    FillWindow();
                    if (_lookahead == 0) break;
                }
                int hashHead = 0;
                if (_lookahead >= MinMatch) hashHead = InsertString(_strstart);
                _prevLength = _matchLength; _prevMatch = _matchStart;
                _matchLength = MinMatch - 1;
                if (hashHead != 0 && _prevLength < MaxLazy && _strstart - hashHead <= MaxDist)
                {
                    _matchLength = LongestMatch(hashHead);
                    if (_matchLength <= 5 && _matchLength == MinMatch && _strstart - _matchStart > TooFar) _matchLength = MinMatch - 1;
                }
                if (_prevLength >= MinMatch && _matchLength <= _prevLength)
                {
                    int maxInsert = _strstart + _lookahead - MinMatch;
                    bool bflush = TallyDist(_strstart - 1 - _prevMatch, _prevLength - MinMatch);
                    _lookahead -= _prevLength - 1;
                    _prevLength -= 2;
                    do { if (++_strstart <= maxInsert) InsertString(_strstart); } while (--_prevLength != 0);
                    _matchAvailable = false; _matchLength = MinMatch - 1; _strstart++;
                    if (bflush) FlushBlock(false);
                }
                else if (_matchAvailable)
                {
                    bool bflush = TallyLit(_window[_strstart - 1]);
                    if (bflush) FlushBlock(false);
                    _strstart++; _lookahead--;
                }
                else { _matchAvailable = true; _strstart++; _lookahead--; }
            }
            if (_matchAvailable) { TallyLit(_window[_strstart - 1]); _matchAvailable = false; }
            _insert = _strstart < MinMatch - 1 ? _strstart : MinMatch - 1;
            FlushBlock(true);
        }

        // ---------------- trees.c ----------------

        bool Smaller(int[] freq, int n, int m) => freq[n] < freq[m] || (freq[n] == freq[m] && _depth[n] <= _depth[m]);

        void PqDownHeap(int[] freq, int k)
        {
            int v = _heap[k], j = k << 1;
            while (j <= _heapLen)
            {
                if (j < _heapLen && Smaller(freq, _heap[j + 1], _heap[j])) j++;
                if (Smaller(freq, v, _heap[j])) break;
                _heap[k] = _heap[j]; k = j; j <<= 1;
            }
            _heap[k] = v;
        }

        void BuildTree(Tree t)
        {
            var freq = t.Freq; int elems = t.Elems, maxCode = -1, node;
            _heapLen = 0; _heapMax = HeapSize;
            for (int n = 0; n < elems; n++)
            {
                if (freq[n] != 0) { _heap[++_heapLen] = maxCode = n; _depth[n] = 0; }
                else t.Len[n] = 0;
            }
            while (_heapLen < 2)
            {
                node = _heap[++_heapLen] = maxCode < 2 ? ++maxCode : 0;
                freq[node] = 1; _depth[node] = 0; _optLen--;
                if (t.SLen is not null) _staticLen -= t.SLen[node];
            }
            t.MaxCode = maxCode;
            for (int n = _heapLen / 2; n >= 1; n--) PqDownHeap(freq, n);
            node = elems;
            do
            {
                int n = _heap[1]; _heap[1] = _heap[_heapLen--]; PqDownHeap(freq, 1);
                int m = _heap[1];
                _heap[--_heapMax] = n; _heap[--_heapMax] = m;
                freq[node] = freq[n] + freq[m];
                _depth[node] = (byte)((_depth[n] >= _depth[m] ? _depth[n] : _depth[m]) + 1);
                t.Dad[n] = t.Dad[m] = node;
                _heap[1] = node++;
                PqDownHeap(freq, 1);
            } while (_heapLen >= 2);
            _heap[--_heapMax] = _heap[1];
            GenBitLen(t);
            GenCodes(t.Len, t.Code, maxCode, _blCount);
        }

        void GenBitLen(Tree t)
        {
            int maxCode = t.MaxCode, maxLength = t.MaxLength, overflow = 0, h;
            for (int b = 0; b <= MaxBits; b++) _blCount[b] = 0;
            t.Len[_heap[_heapMax]] = 0;
            for (h = _heapMax + 1; h < HeapSize; h++)
            {
                int n = _heap[h];
                int bits = t.Len[t.Dad[n]] + 1;
                if (bits > maxLength) { bits = maxLength; overflow++; }
                t.Len[n] = bits;
                if (n > maxCode) continue;
                _blCount[bits]++;
                int xbits = 0;
                if (n >= t.ExtraBase && t.Extra is not null) xbits = t.Extra[n - t.ExtraBase];
                long f = t.Freq[n];
                _optLen += f * (bits + xbits);
                if (t.SLen is not null) _staticLen += f * (t.SLen[n] + xbits);
            }
            if (overflow == 0) return;
            do
            {
                int bits = maxLength - 1;
                while (_blCount[bits] == 0) bits--;
                _blCount[bits]--; _blCount[bits + 1] += 2; _blCount[maxLength]--;
                overflow -= 2;
            } while (overflow > 0);
            for (int bits = maxLength; bits != 0; bits--)
            {
                int n = _blCount[bits];
                while (n != 0)
                {
                    int m = _heap[--h];
                    if (m > maxCode) continue;
                    if (t.Len[m] != bits) { _optLen += ((long)bits - t.Len[m]) * t.Freq[m]; t.Len[m] = bits; }
                    n--;
                }
            }
        }

        void ScanTree(Tree t, int maxCode)
        {
            int prevlen = -1, curlen, nextlen = t.Len[0], count = 0, maxCount = 7, minCount = 4;
            if (nextlen == 0) { maxCount = 138; minCount = 3; }
            t.Len[maxCode + 1] = 0xFFFF;
            for (int n = 0; n <= maxCode; n++)
            {
                curlen = nextlen; nextlen = t.Len[n + 1];
                if (++count < maxCount && curlen == nextlen) continue;
                else if (count < minCount) _bl.Freq[curlen] += count;
                else if (curlen != 0) { if (curlen != prevlen) _bl.Freq[curlen]++; _bl.Freq[Rep3_6]++; }
                else if (count <= 10) _bl.Freq[RepZ3_10]++;
                else _bl.Freq[RepZ11_138]++;
                count = 0; prevlen = curlen;
                if (nextlen == 0) { maxCount = 138; minCount = 3; }
                else if (curlen == nextlen) { maxCount = 6; minCount = 3; }
                else { maxCount = 7; minCount = 4; }
            }
        }

        void SendCode(int c, Tree t) => SendBits(t.Code[c], t.Len[c]);

        void SendTree(Tree t, int maxCode)
        {
            int prevlen = -1, curlen, nextlen = t.Len[0], count = 0, maxCount = 7, minCount = 4;
            if (nextlen == 0) { maxCount = 138; minCount = 3; }
            for (int n = 0; n <= maxCode; n++)
            {
                curlen = nextlen; nextlen = t.Len[n + 1];
                if (++count < maxCount && curlen == nextlen) continue;
                else if (count < minCount) { do { SendCode(curlen, _bl); } while (--count != 0); }
                else if (curlen != 0)
                {
                    if (curlen != prevlen) { SendCode(curlen, _bl); count--; }
                    SendCode(Rep3_6, _bl); SendBits(count - 3, 2);
                }
                else if (count <= 10) { SendCode(RepZ3_10, _bl); SendBits(count - 3, 3); }
                else { SendCode(RepZ11_138, _bl); SendBits(count - 11, 7); }
                count = 0; prevlen = curlen;
                if (nextlen == 0) { maxCount = 138; minCount = 3; }
                else if (curlen == nextlen) { maxCount = 6; minCount = 3; }
                else { maxCount = 7; minCount = 4; }
            }
        }

        int BuildBlTree()
        {
            ScanTree(_l, _l.MaxCode); ScanTree(_d, _d.MaxCode);
            BuildTree(_bl);
            int maxBlIndex;
            for (maxBlIndex = BLCodes - 1; maxBlIndex >= 3; maxBlIndex--) if (_bl.Len[BlOrder[maxBlIndex]] != 0) break;
            _optLen += 3L * (maxBlIndex + 1) + 5 + 5 + 4;
            return maxBlIndex;
        }

        void CompressBlock(int[] lLen, int[] lCode, int[] dLen, int[] dCode)
        {
            for (int i = 0; i < _symNext; i++)
            {
                int dist = _symDist[i], lc = _symLc[i];
                if (dist == 0) SendBits(lCode[lc], lLen[lc]);
                else
                {
                    int code = LengthCode[lc];
                    SendBits(lCode[code + Literals + 1], lLen[code + Literals + 1]);
                    int extra = ExtraLBits[code];
                    if (extra != 0) SendBits(lc - BaseLength[code], extra);
                    dist--;
                    code = DCode(dist);
                    SendBits(dCode[code], dLen[code]);
                    extra = ExtraDBits[code];
                    if (extra != 0) SendBits(dist - BaseDist[code], extra);
                }
            }
            SendBits(lCode[EndBlock], lLen[EndBlock]);
        }

        void FlushBlockCore(int buf, int storedLen, bool last)
        {
            BuildTree(_l); BuildTree(_d);
            int maxBlIndex = BuildBlTree();
            long optLenb = (_optLen + 3 + 7) >> 3, staticLenb = (_staticLen + 3 + 7) >> 3;
            if (staticLenb <= optLenb) optLenb = staticLenb;
            if (storedLen + 4 <= optLenb && buf >= 0)
            {
                SendBits((0 << 1) + (last ? 1 : 0), 3);
                BiWindup();
                _out.WriteByte((byte)storedLen); _out.WriteByte((byte)(storedLen >> 8));
                _out.WriteByte((byte)~storedLen); _out.WriteByte((byte)(~storedLen >> 8));
                _out.Write(_window, buf, storedLen);
            }
            else if (staticLenb == optLenb)
            {
                SendBits((1 << 1) + (last ? 1 : 0), 3);
                CompressBlock(StaticLLen, StaticLCode, StaticDLen, StaticDCode);
            }
            else
            {
                SendBits((2 << 1) + (last ? 1 : 0), 3);
                SendBits(_l.MaxCode + 1 - 257, 5); SendBits(_d.MaxCode + 1 - 1, 5); SendBits(maxBlIndex + 1 - 4, 4);
                for (int rank = 0; rank < maxBlIndex + 1; rank++) SendBits(_bl.Len[BlOrder[rank]], 3);
                SendTree(_l, _l.MaxCode); SendTree(_d, _d.MaxCode);
                CompressBlock(_l.Len, _l.Code, _d.Len, _d.Code);
            }
            InitBlock();
            if (last) BiWindup();
        }
    }
}
