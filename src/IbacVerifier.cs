using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Bridge.IstaManualAuth
{
    public sealed class IbacVerificationResult
    {
        public bool IsValid { get; internal set; }
        public string OrderCode { get; internal set; }
        public DateTime EndDate { get; internal set; }
        public byte KeyVersion { get; internal set; }
        public string NormalizedCode { get; internal set; }
        public string NormalizedVin7 { get; internal set; }
        public string ErrorCode { get; internal set; }
        public string DefaultMessage { get; internal set; }
        public string[] ErrorArgs { get; internal set; }

        public IbacVerificationResult()
        {
            OrderCode = string.Empty;
            NormalizedCode = string.Empty;
            NormalizedVin7 = string.Empty;
            ErrorCode = string.Empty;
            DefaultMessage = string.Empty;
            ErrorArgs = new string[0];
        }
    }

    public static class IbacVerifier
    {
        private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

        private static readonly byte[] Keycalc2 = new byte[] {
            0xF4, 0x7A, 0xDE, 0x59, 0xB2, 0x13, 0xF8, 0x16
        };

        private static readonly byte[][] KeyPart1Table = new byte[][] {
            null,
            new byte[] { 0x3A, 0xDA, 0xD6, 0x99, 0x01, 0x1E, 0x4A, 0x0A },
            new byte[] { 0x87, 0x87, 0x17, 0xC5, 0xE0, 0xF5, 0xF2, 0xF1 },
            new byte[] { 0x9B, 0x6E, 0x3B, 0x0E, 0x77, 0x5D, 0xCC, 0x7C },
            new byte[] { 0x25, 0x70, 0x0C, 0x06, 0x8A, 0xB3, 0x6C, 0xAA },
            new byte[] { 0x47, 0x28, 0x1D, 0x76, 0xFC, 0xB4, 0x56, 0x39 },
            new byte[] { 0x22, 0xC4, 0xDF, 0x55, 0x28, 0x83, 0x1F, 0xFB },
            new byte[] { 0x82, 0xFA, 0xF3, 0x92, 0x67, 0x5F, 0x39, 0xD8 },
            new byte[] { 0xD8, 0x46, 0x78, 0x13, 0x23, 0xFF, 0x51, 0x7C },
            new byte[] { 0xA0, 0x35, 0x33, 0xBA, 0xBB, 0x46, 0xE8, 0xE9 },
            new byte[] { 0xCF, 0x9A, 0x04, 0x9E, 0xB8, 0x9C, 0x37, 0x4E },
            new byte[] { 0x1E, 0x91, 0x54, 0xD5, 0xB9, 0x00, 0x3A, 0x3B },
            new byte[] { 0x95, 0x52, 0x37, 0xA6, 0x46, 0x1D, 0x6B, 0x35 },
            new byte[] { 0x6C, 0x83, 0x65, 0x67, 0xFD, 0x93, 0x17, 0xC5 }
        };

        public static bool LooksLikeIbacInput(string text)
        {
            if (String.IsNullOrWhiteSpace(text)) return false;
            string trimmed = text.Trim();
            if (trimmed.Length > 128) return false;
            if (trimmed.IndexOf('\n') >= 0 || trimmed.IndexOf('\r') >= 0) return false;
            if (trimmed.StartsWith("{", StringComparison.Ordinal) ||
                trimmed.StartsWith("<", StringComparison.Ordinal) ||
                trimmed.StartsWith("-----", StringComparison.Ordinal)) {
                return false;
            }
            if (trimmed.StartsWith("IBAC:", StringComparison.OrdinalIgnoreCase)) {
                return true;
            }

            string cleanAll = CleanCodeChars(trimmed);
            if (trimmed.IndexOf(':') < 0 && trimmed.IndexOf(',') < 0 &&
                cleanAll.Length == 15 && IsValidBase32(cleanAll)) {
                return true;
            }

            bool hasOrder;
            string orderTok;
            string codeTok;
            if (TrySplitOrderAndCode(trimmed, out hasOrder, out orderTok, out codeTok) && hasOrder) {
                if (IsAsciiAlnum(orderTok, 1, 8)) {
                    string cleanCode = CleanCodeChars(codeTok);
                    if (cleanCode.Length == 15 && IsValidBase32(cleanCode)) {
                        return true;
                    }
                }
            }
            return false;
        }

        public static IbacVerificationResult Verify(string rawInput, string expectedVinOrVin7, DateTime compareLocalNow)
        {
            if (String.IsNullOrWhiteSpace(rawInput)) {
                return Fail("ErrPkgIbacFormat", "IBAC code must be 15 valid Base32 characters.");
            }

            string trimmed = rawInput.Trim();
            if (trimmed.StartsWith("IBAC:", StringComparison.OrdinalIgnoreCase)) {
                trimmed = trimmed.Substring(5).Trim();
            }

            bool hasOrder;
            string orderToken;
            string codeToken;
            TrySplitOrderAndCode(trimmed, out hasOrder, out orderToken, out codeToken);

            string expectedOrderHex = string.Empty;
            if (hasOrder) {
                if (!IsHex4(orderToken)) {
                    return Fail("ErrPkgIbacOrderFormat", "IBAC order code must be 4 hexadecimal characters.");
                }
                expectedOrderHex = orderToken.ToUpperInvariant();
            }

            string cleanCode = CleanCodeChars(codeToken);
            if (cleanCode.Length != 15 || !IsValidBase32(cleanCode)) {
                return Fail("ErrPkgIbacFormat", "IBAC code must be 15 valid Base32 characters.");
            }

            string vin7;
            if (!TryExtractVin7(expectedVinOrVin7, out vin7)) {
                return Fail("ErrPkgIbacVinRequired", "A 17-character VIN or 7-character short VIN is required to verify IBAC.");
            }

            byte[] rawBytes = DecodeBase32(cleanCode);
            if (rawBytes.Length != 9) {
                return Fail("ErrPkgIbacFormat", "IBAC code must decode to 9 bytes.");
            }

            byte keyVersion = rawBytes[8];
            if (keyVersion < 1 || keyVersion >= KeyPart1Table.Length) {
                IbacVerificationResult verErr = Fail(
                    "ErrPkgIbacKeyVersion",
                    "Unsupported IBAC key version (" + keyVersion.ToString(CultureInfo.InvariantCulture) + ").",
                    keyVersion.ToString(CultureInfo.InvariantCulture));
                verErr.KeyVersion = keyVersion;
                verErr.NormalizedCode = cleanCode;
                verErr.NormalizedVin7 = vin7;
                return verErr;
            }

            byte[] mDek = DeriveDesKey(KeyPart1Table[keyVersion], vin7);
            byte[] plain;
            if (!TryDecryptDesCbc(mDek, rawBytes, out plain)) {
                IbacVerificationResult decErr = Fail("ErrPkgIbacInvalid", "IBAC verification failed.");
                decErr.KeyVersion = keyVersion;
                decErr.NormalizedCode = cleanCode;
                decErr.NormalizedVin7 = vin7;
                return decErr;
            }

            string decodedOrderHex = plain[0].ToString("X2", CultureInfo.InvariantCulture) +
                                     plain[1].ToString("X2", CultureInfo.InvariantCulture);

            DateTime endDate;
            if (!TryParseYyMmDd(plain, 2, out endDate)) {
                IbacVerificationResult dateErr = Fail("ErrPkgIbacInvalid", "IBAC verification failed.");
                dateErr.KeyVersion = keyVersion;
                dateErr.NormalizedCode = cleanCode;
                dateErr.NormalizedVin7 = vin7;
                return dateErr;
            }

            if (!String.IsNullOrEmpty(expectedOrderHex) &&
                !String.Equals(expectedOrderHex, decodedOrderHex, StringComparison.OrdinalIgnoreCase)) {
                IbacVerificationResult ordErr = Fail(
                    "ErrPkgIbacOrderMismatch",
                    "IBAC order code mismatch: expected " + expectedOrderHex + ", decoded " + decodedOrderHex + ".",
                    expectedOrderHex,
                    decodedOrderHex);
                ordErr.OrderCode = decodedOrderHex;
                ordErr.EndDate = endDate;
                ordErr.KeyVersion = keyVersion;
                ordErr.NormalizedCode = cleanCode;
                ordErr.NormalizedVin7 = vin7;
                return ordErr;
            }

            DateTime localNow = compareLocalNow.Kind == DateTimeKind.Utc
                ? compareLocalNow.ToLocalTime()
                : compareLocalNow;

            if (endDate.Date < localNow.Date) {
                IbacVerificationResult expErr = Fail(
                    "ErrPkgIbacExpired",
                    "IBAC code expired on " + endDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".",
                    endDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                expErr.OrderCode = decodedOrderHex;
                expErr.EndDate = endDate;
                expErr.KeyVersion = keyVersion;
                expErr.NormalizedCode = cleanCode;
                expErr.NormalizedVin7 = vin7;
                return expErr;
            }

            return new IbacVerificationResult {
                IsValid = true,
                OrderCode = decodedOrderHex,
                EndDate = endDate,
                KeyVersion = keyVersion,
                NormalizedCode = cleanCode,
                NormalizedVin7 = vin7,
                ErrorCode = string.Empty,
                DefaultMessage = string.Empty,
                ErrorArgs = new string[0]
            };
        }

        public static string GenerateCode(string orderCodeHex4, string vinOrVin7, DateTime endDate, byte keyVersion)
        {
            if (String.IsNullOrWhiteSpace(orderCodeHex4) || !IsHex4(orderCodeHex4.Trim())) {
                throw new ArgumentException("OrderCode must be 4 hexadecimal characters.");
            }
            string vin7;
            if (!TryExtractVin7(vinOrVin7, out vin7)) {
                throw new ArgumentException("VIN must be 7 or 17 alphanumeric characters.");
            }
            if (keyVersion < 1 || keyVersion >= KeyPart1Table.Length) {
                throw new ArgumentOutOfRangeException("keyVersion");
            }
            if (endDate.Year < 2000 || endDate.Year > 2099) {
                throw new ArgumentOutOfRangeException("endDate");
            }

            string cleanOrder = orderCodeHex4.Trim().ToUpperInvariant();
            byte[] plain = new byte[8];
            plain[0] = Convert.ToByte(cleanOrder.Substring(0, 2), 16);
            plain[1] = Convert.ToByte(cleanOrder.Substring(2, 2), 16);
            string yymmdd = (endDate.Year % 100).ToString("00", CultureInfo.InvariantCulture) +
                            endDate.Month.ToString("00", CultureInfo.InvariantCulture) +
                            endDate.Day.ToString("00", CultureInfo.InvariantCulture);
            byte[] dateBytes = Encoding.ASCII.GetBytes(yymmdd);
            Buffer.BlockCopy(dateBytes, 0, plain, 2, 6);

            byte[] mDek = DeriveDesKey(KeyPart1Table[keyVersion], vin7);
            byte[] encrypted;
            using (DESCryptoServiceProvider des = new DESCryptoServiceProvider()) {
                des.Mode = CipherMode.CBC;
                des.Padding = PaddingMode.None;
                using (ICryptoTransform enc = des.CreateEncryptor(mDek, new byte[8])) {
                    encrypted = enc.TransformFinalBlock(plain, 0, 8);
                }
            }

            byte[] raw9 = new byte[9];
            Buffer.BlockCopy(encrypted, 0, raw9, 0, 8);
            raw9[8] = keyVersion;
            return EncodeBase32(raw9);
        }

        internal static bool TryExtractVin7(string vinOrVin7, out string vin7)
        {
            vin7 = string.Empty;
            if (String.IsNullOrWhiteSpace(vinOrVin7)) return false;
            string clean = vinOrVin7.Trim().ToUpperInvariant();
            if (clean.Length != 7 && clean.Length != 17) return false;
            if (!IsAsciiAlnum(clean, clean.Length, clean.Length)) return false;
            vin7 = clean.Length == 17 ? clean.Substring(10, 7) : clean;
            return true;
        }

        private static IbacVerificationResult Fail(string code, string message, params string[] args)
        {
            return new IbacVerificationResult {
                IsValid = false,
                ErrorCode = code ?? string.Empty,
                DefaultMessage = message ?? string.Empty,
                ErrorArgs = args ?? new string[0]
            };
        }

        private static bool TrySplitOrderAndCode(string input, out bool hasOrder, out string orderToken, out string codeToken)
        {
            hasOrder = false;
            orderToken = string.Empty;
            codeToken = input ?? string.Empty;
            if (String.IsNullOrEmpty(input)) return false;

            int sepIdx = input.IndexOfAny(new[] { ':', ',' });
            if (sepIdx >= 0) {
                hasOrder = true;
                orderToken = input.Substring(0, sepIdx).Trim();
                codeToken = input.Substring(sepIdx + 1).Trim();
                return true;
            }

            int wsIdx = -1;
            for (int i = 0; i < input.Length; i++) {
                if (Char.IsWhiteSpace(input[i])) {
                    wsIdx = i;
                    break;
                }
            }
            if (wsIdx > 0) {
                string left = input.Substring(0, wsIdx).Trim();
                string right = input.Substring(wsIdx + 1).Trim();
                string rightClean = CleanCodeChars(right);
                if (IsAsciiAlnum(left, 1, 8) && rightClean.Length == 15 && IsValidBase32(rightClean)) {
                    hasOrder = true;
                    orderToken = left;
                    codeToken = right;
                    return true;
                }
            }
            return true;
        }

        private static string CleanCodeChars(string raw)
        {
            if (String.IsNullOrEmpty(raw)) return string.Empty;
            StringBuilder sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++) {
                char c = raw[i];
                if (c == '-' || Char.IsWhiteSpace(c)) continue;
                sb.Append(Char.ToUpperInvariant(c));
            }
            return sb.ToString();
        }

        private static bool IsValidBase32(string cleanUpper)
        {
            if (String.IsNullOrEmpty(cleanUpper)) return false;
            for (int i = 0; i < cleanUpper.Length; i++) {
                if (Base32Alphabet.IndexOf(cleanUpper[i]) < 0) return false;
            }
            return true;
        }

        private static bool IsHex4(string token)
        {
            if (String.IsNullOrEmpty(token) || token.Length != 4) return false;
            for (int i = 0; i < 4; i++) {
                char c = token[i];
                bool isHex = (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f');
                if (!isHex) return false;
            }
            return true;
        }

        private static bool IsAsciiAlnum(string text, int minLen, int maxLen)
        {
            if (String.IsNullOrEmpty(text) || text.Length < minLen || text.Length > maxLen) return false;
            for (int i = 0; i < text.Length; i++) {
                char c = text[i];
                bool ok = (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');
                if (!ok) return false;
            }
            return true;
        }

        private static byte[] DecodeBase32(string clean15)
        {
            int outLen = (int)Math.Floor(clean15.Length * 0.625);
            byte[] dst = new byte[outLen];
            int srcOffset = 0;
            int dstOffset = 0;
            while (srcOffset < clean15.Length) {
                int count = Math.Min(clean15.Length - srcOffset, 8);
                int byteCount = (int)Math.Floor(count * 0.625);
                ulong acc = 0UL;
                for (int j = 0; j < count; j++) {
                    int val = Base32Alphabet.IndexOf(clean15[srcOffset + j]);
                    int shift = (byteCount + 1) * 8 - j * 5 - 5;
                    acc |= ((ulong)val) << shift;
                }
                byte[] block = BitConverter.GetBytes(acc);
                if (BitConverter.IsLittleEndian) Array.Reverse(block);
                Array.Copy(block, 8 - (byteCount + 1), dst, dstOffset, byteCount);
                srcOffset += count;
                dstOffset += byteCount;
            }
            return dst;
        }

        private static string EncodeBase32(byte[] raw9)
        {
            StringBuilder sb = new StringBuilder(15);
            int offset = 0;
            while (offset < raw9.Length) {
                int byteCount = Math.Min(raw9.Length - offset, 5);
                int charCount = (int)Math.Ceiling(byteCount / 0.625);
                if (byteCount == 4) charCount = 7;
                byte[] block = new byte[8];
                Array.Copy(raw9, offset, block, 8 - (byteCount + 1), byteCount);
                if (BitConverter.IsLittleEndian) Array.Reverse(block);
                ulong acc = BitConverter.ToUInt64(block, 0);
                for (int j = 0; j < charCount; j++) {
                    int shift = (byteCount + 1) * 8 - j * 5 - 5;
                    int val = (int)((acc >> shift) & 0x1FUL);
                    sb.Append(Base32Alphabet[val]);
                }
                offset += byteCount;
            }
            return sb.ToString();
        }

        private static byte[] DeriveDesKey(byte[] keyPart1, string vin7Upper)
        {
            byte[] vinBytes = Encoding.ASCII.GetBytes(vin7Upper);
            byte[] material = new byte[keyPart1.Length + Keycalc2.Length + vinBytes.Length];
            Buffer.BlockCopy(keyPart1, 0, material, 0, keyPart1.Length);
            Buffer.BlockCopy(Keycalc2, 0, material, keyPart1.Length, Keycalc2.Length);
            Buffer.BlockCopy(vinBytes, 0, material, keyPart1.Length + Keycalc2.Length, vinBytes.Length);

            using (SHA1 sha1 = SHA1.Create()) {
                byte[] hash = sha1.ComputeHash(material);
                byte[] mDek = new byte[8];
                Buffer.BlockCopy(hash, 0, mDek, 0, 8);
                return mDek;
            }
        }

        private static bool TryDecryptDesCbc(byte[] mDek, byte[] raw9, out byte[] plain)
        {
            plain = null;
            try {
                using (DESCryptoServiceProvider des = new DESCryptoServiceProvider()) {
                    des.Mode = CipherMode.CBC;
                    des.Padding = PaddingMode.None;
                    using (ICryptoTransform dec = des.CreateDecryptor(mDek, new byte[8])) {
                        plain = dec.TransformFinalBlock(raw9, 0, 8);
                        return plain != null && plain.Length == 8;
                    }
                }
            }
            catch (CryptographicException) {
                return false;
            }
        }

        private static bool TryParseYyMmDd(byte[] buf, int offset, out DateTime date)
        {
            date = DateTime.MinValue;
            if (buf == null || buf.Length < offset + 6) return false;
            for (int i = 0; i < 6; i++) {
                byte b = buf[offset + i];
                if (b < (byte)'0' || b > (byte)'9') return false;
            }
            int yy = (buf[offset] - '0') * 10 + (buf[offset + 1] - '0');
            int mm = (buf[offset + 2] - '0') * 10 + (buf[offset + 3] - '0');
            int dd = (buf[offset + 4] - '0') * 10 + (buf[offset + 5] - '0');
            try {
                date = new DateTime(2000 + yy, mm, dd);
                return true;
            }
            catch (ArgumentOutOfRangeException) {
                return false;
            }
        }
    }
}
