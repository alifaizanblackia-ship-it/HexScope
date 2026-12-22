/*
 * test_asmcore.c - tests every routine in native/asmcore.asm.
 *
 * Each assembly routine is compared against a simple C version of the same
 * thing ("reference"), on hand-picked edge cases and on thousands of random
 * inputs. Builds on Linux (gcc) and Windows (cl); see run-tests.sh and the
 * GitHub workflow.
 */
#include <math.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

/* ---- the assembly routines ---------------------------------------------- */
int64_t  AsmCoreVersion(void);
int64_t  HexEncode(const uint8_t *src, int64_t len, char *dst, int64_t sep);
int64_t  BinEncode(const uint8_t *src, int64_t len, char *dst, int64_t sep);
int64_t  AsciiEncode(const uint8_t *src, int64_t len, char *dst);
int64_t  FindBytes(const uint8_t *hay, int64_t hayLen, const uint8_t *pat, int64_t patLen);
int64_t  FindBytesReverse(const uint8_t *hay, int64_t hayLen, const uint8_t *pat, int64_t patLen);
int64_t  ParseNumber(const char *text, int64_t len, int64_t base, uint64_t *out);
int64_t  FormatNumber(uint64_t value, int64_t base, char *dst, int64_t minDigits);
int64_t  ReadValue(const uint8_t *p, int64_t size, int64_t flags);
uint32_t ComputeCrc32(const uint8_t *p, int64_t len, uint32_t crc);
void     ByteHistogram(const uint8_t *p, int64_t len, uint64_t counts[256]);
double   Entropy(const uint64_t counts[256], uint64_t total);
int64_t  ToggleBit(uint8_t *p, int64_t bitIndex);
int64_t  SetBit(uint8_t *p, int64_t bitIndex, int64_t value);
int64_t  ReplaceNibble(int64_t value, int64_t high, int64_t hexChar);
int64_t  CountDiff(const uint8_t *a, const uint8_t *b, int64_t len);

/* ---- tiny test framework -------------------------------------------------- */
static int checks = 0, failures = 0;
#define CHECK(cond, ...)                                                    \
    do {                                                                    \
        checks++;                                                           \
        if (!(cond)) {                                                      \
            failures++;                                                     \
            if (failures <= 20) {                                           \
                printf("  FAIL %s:%d: ", __FILE__, __LINE__);               \
                printf(__VA_ARGS__);                                        \
                printf("\n");                                               \
            }                                                               \
        }                                                                   \
    } while (0)

static uint32_t rng_state = 12345;
static uint32_t rnd(void) { /* xorshift32: same random numbers on every run */
    rng_state ^= rng_state << 13;
    rng_state ^= rng_state >> 17;
    rng_state ^= rng_state << 5;
    return rng_state;
}
static uint64_t rnd64(void) { return ((uint64_t)rnd() << 32) | rnd(); }
static void fill_random(uint8_t *p, int64_t n, int range) {
    for (int64_t i = 0; i < n; i++) p[i] = (uint8_t)(rnd() % range);
}

/* ---- C reference versions --------------------------------------------------- */
static int64_t ref_hex(const uint8_t *s, int64_t n, char *d, int sep) {
    static const char *H = "0123456789ABCDEF";
    int64_t k = 0;
    for (int64_t i = 0; i < n; i++) {
        if (i && sep) d[k++] = (char)sep;
        d[k++] = H[s[i] >> 4];
        d[k++] = H[s[i] & 15];
    }
    return k;
}
static int64_t ref_bin(const uint8_t *s, int64_t n, char *d, int sep) {
    int64_t k = 0;
    for (int64_t i = 0; i < n; i++) {
        if (i && sep) d[k++] = (char)sep;
        for (int b = 7; b >= 0; b--) d[k++] = (char)('0' + ((s[i] >> b) & 1));
    }
    return k;
}
static int64_t ref_find(const uint8_t *h, int64_t hn, const uint8_t *p, int64_t pn) {
    if (pn == 0 || pn > hn) return -1;
    for (int64_t i = 0; i + pn <= hn; i++)
        if (memcmp(h + i, p, (size_t)pn) == 0) return i;
    return -1;
}
static int64_t ref_rfind(const uint8_t *h, int64_t hn, const uint8_t *p, int64_t pn) {
    if (pn == 0 || pn > hn) return -1;
    for (int64_t i = hn - pn; i >= 0; i--)
        if (memcmp(h + i, p, (size_t)pn) == 0) return i;
    return -1;
}
static uint32_t ref_crc(const uint8_t *p, int64_t n) {
    uint32_t c = 0xFFFFFFFFu;
    for (int64_t i = 0; i < n; i++) {
        c ^= p[i];
        for (int b = 0; b < 8; b++) c = (c >> 1) ^ (0xEDB88320u & (0u - (c & 1)));
    }
    return ~c;
}
static double ref_entropy(const uint64_t *c, uint64_t n) {
    double h = 0;
    for (int i = 0; i < 256; i++)
        if (c[i]) { double p = (double)c[i] / (double)n; h -= p * log2(p); }
    return h;
}

/* ---- tests ------------------------------------------------------------------- */
static void test_version(void) {
    CHECK(AsmCoreVersion() == 0x0100, "version = %llx", (long long)AsmCoreVersion());
}

static void test_hex_bin_ascii(void) {
    uint8_t data[] = {0x00, 0x4F, 0xFF, 0x0A, 0x7E, 0x20, 0x80};
    char out[256];
    int64_t n = HexEncode(data, 7, out, ' ');
    out[n] = 0;
    CHECK(strcmp(out, "00 4F FF 0A 7E 20 80") == 0, "hex = '%s'", out);
    n = HexEncode(data, 3, out, 0);
    out[n] = 0;
    CHECK(strcmp(out, "004FFF") == 0, "hex no sep = '%s'", out);
    CHECK(HexEncode(data, 0, out, ' ') == 0, "hex empty");

    n = BinEncode(data + 1, 2, out, ' ');
    out[n] = 0;
    CHECK(strcmp(out, "01001111 11111111") == 0, "bin = '%s'", out);
    CHECK(BinEncode(data, 0, out, ' ') == 0, "bin empty");

    n = AsciiEncode(data, 7, out);
    out[n] = 0;
    CHECK(n == 7 && strcmp(out, ".O..~ .") == 0, "ascii = '%s'", out);

    /* every byte value, with and without separators, against the reference */
    uint8_t all[256];
    for (int i = 0; i < 256; i++) all[i] = (uint8_t)i;
    static char a[4096], b[4096];
    for (int sep = 0; sep <= ' '; sep += ' ') {
        int64_t na = HexEncode(all, 256, a, sep), nb = ref_hex(all, 256, b, sep);
        CHECK(na == nb && memcmp(a, b, (size_t)na) == 0, "hex all bytes sep=%d", sep);
        na = BinEncode(all, 256, a, sep);
        nb = ref_bin(all, 256, b, sep);
        CHECK(na == nb && memcmp(a, b, (size_t)na) == 0, "bin all bytes sep=%d", sep);
    }
    AsciiEncode(all, 256, a);
    for (int i = 0; i < 256; i++)
        CHECK(a[i] == ((i >= 0x20 && i <= 0x7E) ? (char)i : '.'), "ascii byte %d", i);
}

static void test_find(void) {
    const uint8_t *hay = (const uint8_t *)"abcabcabd";
    CHECK(FindBytes(hay, 9, (const uint8_t *)"abd", 3) == 6, "find abd");
    CHECK(FindBytes(hay, 9, (const uint8_t *)"abc", 3) == 0, "find abc first");
    CHECK(FindBytesReverse(hay, 9, (const uint8_t *)"abc", 3) == 3, "rfind abc last");
    CHECK(FindBytes(hay, 9, (const uint8_t *)"xyz", 3) == -1, "find missing");
    CHECK(FindBytes(hay, 9, (const uint8_t *)"a", 0) == -1, "find empty pattern");
    CHECK(FindBytes(hay, 2, (const uint8_t *)"abc", 3) == -1, "pattern longer than data");
    CHECK(FindBytes(hay, 9, hay, 9) == 0, "pattern == whole data");
    CHECK(FindBytesReverse(hay, 9, (const uint8_t *)"d", 1) == 8, "rfind last byte");
    CHECK(FindBytesReverse(hay, 9, (const uint8_t *)"a", 1) == 6, "rfind single byte");
    CHECK(FindBytesReverse(hay, 1, (const uint8_t *)"a", 1) == 0, "rfind at index 0");

    /* random: small alphabet so matches are common */
    static uint8_t h[600], p[8];
    for (int t = 0; t < 3000; t++) {
        int64_t hn = rnd() % 600, pn = 1 + rnd() % 6;
        fill_random(h, hn, 3);
        fill_random(p, pn, 3);
        CHECK(FindBytes(h, hn, p, pn) == ref_find(h, hn, p, pn), "random find t=%d", t);
        CHECK(FindBytesReverse(h, hn, p, pn) == ref_rfind(h, hn, p, pn), "random rfind t=%d", t);
    }
}

static int64_t parse(const char *s, int base, uint64_t *v) {
    return ParseNumber(s, (int64_t)strlen(s), base, v);
}

static void test_parse_format(void) {
    uint64_t v = 0;
    CHECK(parse("255", 10, &v) == 1 && v == 255, "dec 255");
    CHECK(parse("FF", 16, &v) == 1 && v == 255, "hex FF");
    CHECK(parse("ff", 16, &v) == 1 && v == 255, "hex ff");
    CHECK(parse("1111 1111", 2, &v) == 1 && v == 255, "bin with space");
    CHECK(parse("DEAD_BEEF", 16, &v) == 1 && v == 0xDEADBEEF, "hex with underscore");
    CHECK(parse("0", 2, &v) == 1 && v == 0, "zero");
    CHECK(parse("18446744073709551615", 10, &v) == 1 && v == UINT64_MAX, "max uint64");
    CHECK(parse("18446744073709551616", 10, &v) == -1, "uint64 overflow on add");
    CHECK(parse("99999999999999999999", 10, &v) == -1, "uint64 overflow on mul");
    CHECK(parse("FFFFFFFFFFFFFFFF", 16, &v) == 1 && v == UINT64_MAX, "max hex");
    CHECK(parse("1FFFFFFFFFFFFFFFF", 16, &v) == -1, "hex overflow");
    CHECK(parse("12", 2, &v) == 0, "digit 2 not allowed in binary");
    CHECK(parse("1A", 10, &v) == 0, "letter not allowed in decimal");
    CHECK(parse("G", 16, &v) == 0, "G is not hex");
    CHECK(parse("", 10, &v) == 0, "empty");
    CHECK(parse("  _ ", 10, &v) == 0, "only separators");
    CHECK(parse("-5", 10, &v) == 0, "minus sign rejected");
    CHECK(parse("10", 1, &v) == 0 && parse("10", 17, &v) == 0, "bad base");
    CHECK(parse("777", 8, &v) == 1 && v == 511, "octal");

    char buf[80];
    int64_t n = FormatNumber(255, 16, buf, 0);
    buf[n] = 0;
    CHECK(strcmp(buf, "FF") == 0, "format FF = '%s'", buf);
    n = FormatNumber(255, 2, buf, 0);
    buf[n] = 0;
    CHECK(strcmp(buf, "11111111") == 0, "format bin = '%s'", buf);
    n = FormatNumber(5, 2, buf, 8);
    buf[n] = 0;
    CHECK(strcmp(buf, "00000101") == 0, "format padded = '%s'", buf);
    n = FormatNumber(0, 10, buf, 0);
    buf[n] = 0;
    CHECK(strcmp(buf, "0") == 0, "format zero = '%s'", buf);
    n = FormatNumber(0x1F, 16, buf, 8);
    buf[n] = 0;
    CHECK(strcmp(buf, "0000001F") == 0, "format offset = '%s'", buf);
    n = FormatNumber(UINT64_MAX, 10, buf, 0);
    buf[n] = 0;
    CHECK(strcmp(buf, "18446744073709551615") == 0, "format max = '%s'", buf);
    n = FormatNumber(UINT64_MAX, 2, buf, 0);
    CHECK(n == 64, "format max binary length %lld", (long long)n);
    CHECK(FormatNumber(5, 1, buf, 0) == 0, "format bad base");

    /* random round trips in every base, and compare with printf */
    for (int t = 0; t < 5000; t++) {
        uint64_t x = rnd64() >> (rnd() % 64);
        int base = 2 + (int)(rnd() % 15);
        n = FormatNumber(x, base, buf, 0);
        uint64_t back = 0;
        CHECK(ParseNumber(buf, n, base, &back) == 1 && back == x, "round trip base %d", base);
        char ref[40];
        if (base == 10) {
            snprintf(ref, sizeof ref, "%llu", (unsigned long long)x);
            buf[n] = 0;
            CHECK(strcmp(buf, ref) == 0, "dec %s vs %s", buf, ref);
        } else if (base == 16) {
            snprintf(ref, sizeof ref, "%llX", (unsigned long long)x);
            buf[n] = 0;
            CHECK(strcmp(buf, ref) == 0, "hex %s vs %s", buf, ref);
        }
    }
}

static void test_read_value(void) {
    const uint8_t b[8] = {0x80, 0x01, 0xFF, 0x7F, 0x12, 0x34, 0x56, 0x78};
    CHECK(ReadValue(b, 1, 0) == 0x80, "u8");
    CHECK(ReadValue(b, 1, 1) == -128, "i8");
    CHECK(ReadValue(b, 2, 0) == 0x0180, "u16 LE");
    CHECK(ReadValue(b, 2, 2) == 0x8001, "u16 BE");
    CHECK(ReadValue(b, 2, 3) == (int16_t)0x8001, "i16 BE");
    CHECK(ReadValue(b + 2, 2, 1) == 0x7FFF, "i16 LE positive");
    CHECK(ReadValue(b, 4, 0) == 0x7FFF0180, "u32 LE");
    CHECK(ReadValue(b, 4, 2) == 0x8001FF7F, "u32 BE");
    CHECK(ReadValue(b, 4, 3) == (int32_t)0x8001FF7F, "i32 BE");
    CHECK((uint64_t)ReadValue(b, 8, 0) == 0x785634127FFF0180ull, "u64 LE");
    CHECK((uint64_t)ReadValue(b, 8, 2) == 0x8001FF7F12345678ull, "u64 BE");
    CHECK(ReadValue(b, 3, 0) == 0, "unsupported size");
}

static void test_crc(void) {
    CHECK(ComputeCrc32((const uint8_t *)"123456789", 9, 0) == 0xCBF43926u, "crc check value");
    CHECK(ComputeCrc32((const uint8_t *)"", 0, 0) == 0, "crc empty");
    uint32_t part = ComputeCrc32((const uint8_t *)"12345", 5, 0);
    CHECK(ComputeCrc32((const uint8_t *)"6789", 4, part) == 0xCBF43926u, "crc in two parts");
    static uint8_t d[5000];
    for (int t = 0; t < 50; t++) {
        int64_t n = rnd() % 5000;
        fill_random(d, n, 256);
        CHECK(ComputeCrc32(d, n, 0) == ref_crc(d, n), "random crc t=%d", t);
    }
}

static void test_histogram_entropy(void) {
    uint64_t counts[256];
    memset(counts, 0xAB, sizeof counts); /* must be cleared by the routine */
    const uint8_t text[] = "hello";
    ByteHistogram(text, 5, counts);
    CHECK(counts['l'] == 2 && counts['h'] == 1 && counts['o'] == 1 && counts['z'] == 0, "histogram");

    CHECK(Entropy(counts, 0) == 0.0, "entropy of nothing");
    uint8_t same[100];
    memset(same, 7, sizeof same);
    ByteHistogram(same, 100, counts);
    CHECK(fabs(Entropy(counts, 100)) < 1e-9, "entropy of one repeated byte");

    uint8_t all[256 * 4];
    for (int i = 0; i < 1024; i++) all[i] = (uint8_t)i;
    ByteHistogram(all, 1024, counts);
    CHECK(fabs(Entropy(counts, 1024) - 8.0) < 1e-9, "entropy of uniform data = 8");

    uint8_t two[] = {0, 1, 0, 1};
    ByteHistogram(two, 4, counts);
    CHECK(fabs(Entropy(counts, 4) - 1.0) < 1e-9, "entropy of two equal values = 1");

    static uint8_t d[4000];
    for (int t = 0; t < 100; t++) {
        int64_t n = 1 + rnd() % 4000;
        fill_random(d, n, 1 + rnd() % 256);
        ByteHistogram(d, n, counts);
        double a = Entropy(counts, (uint64_t)n), r = ref_entropy(counts, (uint64_t)n);
        CHECK(fabs(a - r) < 1e-9, "random entropy %f vs %f", a, r);
    }
}

static void test_bits_and_nibbles(void) {
    uint8_t b[2] = {0x00, 0xFF};
    CHECK(ToggleBit(b, 0) == 1 && b[0] == 0x01, "toggle bit 0 on");
    CHECK(ToggleBit(b, 7) == 1 && b[0] == 0x81, "toggle bit 7 on");
    CHECK(ToggleBit(b, 0) == 0 && b[0] == 0x80, "toggle bit 0 off");
    CHECK(ToggleBit(b, 12) == 0 && b[1] == 0xEF, "toggle bit in second byte");
    CHECK(SetBit(b, 12, 1) == 0 && b[1] == 0xFF, "set bit, old value 0");
    CHECK(SetBit(b, 12, 1) == 1 && b[1] == 0xFF, "set bit already set");
    CHECK(SetBit(b, 15, 0) == 1 && b[1] == 0x7F, "clear top bit");
    CHECK(SetBit(b, 15, 0) == 0 && b[1] == 0x7F, "clear bit already clear");
    CHECK(b[0] == 0x80, "first byte untouched");

    CHECK(ReplaceNibble(0x4F, 1, 'A') == 0xAF, "high nibble");
    CHECK(ReplaceNibble(0x4F, 0, '0') == 0x40, "low nibble");
    CHECK(ReplaceNibble(0x00, 1, 'f') == 0xF0, "lowercase digit");
    CHECK(ReplaceNibble(0x12, 0, 'g') == -1, "invalid digit");
    CHECK(ReplaceNibble(0x12, 0, ' ') == -1, "space is invalid");
    for (int v = 0; v < 256; v++)
        for (int d = 0; d < 16; d++) {
            char c = "0123456789abcdef"[d];
            CHECK(ReplaceNibble(v, 1, c) == ((d << 4) | (v & 15)), "nibble hi %d %d", v, d);
            CHECK(ReplaceNibble(v, 0, c) == ((v & 0xF0) | d), "nibble lo %d %d", v, d);
        }
}

static void test_count_diff(void) {
    const uint8_t a[] = {1, 2, 3, 4, 5}, b[] = {1, 9, 3, 9, 9};
    CHECK(CountDiff(a, b, 5) == 3, "count diff");
    CHECK(CountDiff(a, a, 5) == 0, "no diff");
    CHECK(CountDiff(a, b, 0) == 0, "empty");
    CHECK(CountDiff(a, b, 1) == 0, "first byte equal");
}

int main(void) {
    test_version();
    test_hex_bin_ascii();
    test_find();
    test_parse_format();
    test_read_value();
    test_crc();
    test_histogram_entropy();
    test_bits_and_nibbles();
    test_count_diff();
    printf("%d checks, %d failed\n", checks, failures);
    return failures ? 1 : 0;
}
