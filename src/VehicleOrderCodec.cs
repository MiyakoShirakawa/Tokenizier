using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;

namespace Bridge.IstaManualAuth
{
    public enum VehicleOrderFormat
    {
        Unknown = 0,
        EsysXml = 1,
        IstaXml = 2,
        CompactFaString = 3
    }

    public sealed class VehicleOrderHeaderChange
    {
        public string Field { get; private set; }
        public string Before { get; private set; }
        public string After { get; private set; }

        public VehicleOrderHeaderChange(string field, string before, string after)
        {
            Field = field ?? String.Empty;
            Before = before ?? String.Empty;
            After = after ?? String.Empty;
        }
    }

    public sealed class VehicleOrderDiff
    {
        public IList<VehicleOrderHeaderChange> HeaderChanges { get; private set; }
        public IList<string> AddedSa { get; private set; }
        public IList<string> RemovedSa { get; private set; }
        public IList<string> AddedEWords { get; private set; }
        public IList<string> RemovedEWords { get; private set; }
        public IList<string> AddedHoWords { get; private set; }
        public IList<string> RemovedHoWords { get; private set; }

        public VehicleOrderDiff()
        {
            HeaderChanges = new List<VehicleOrderHeaderChange>();
            AddedSa = new List<string>();
            RemovedSa = new List<string>();
            AddedEWords = new List<string>();
            RemovedEWords = new List<string>();
            AddedHoWords = new List<string>();
            RemovedHoWords = new List<string>();
        }

        public bool HasChanges
        {
            get
            {
                return HeaderChanges.Count > 0 ||
                       AddedSa.Count > 0 ||
                       RemovedSa.Count > 0 ||
                       AddedEWords.Count > 0 ||
                       RemovedEWords.Count > 0 ||
                       AddedHoWords.Count > 0 ||
                       RemovedHoWords.Count > 0;
            }
        }
    }

    public sealed class VehicleOrderValidationResult
    {
        public bool IsValid { get; internal set; }
        public IList<string> Errors { get; private set; }

        public VehicleOrderValidationResult()
        {
            Errors = new List<string>();
        }
    }

    public sealed class VehicleOrderParseResult
    {
        public bool Ok { get; internal set; }
        public VehicleOrderFormat Format { get; internal set; }
        public VehicleOrderData Data { get; internal set; }
        public string Error { get; internal set; }
        public IList<string> Errors { get; private set; }

        public VehicleOrderParseResult()
        {
            Error = String.Empty;
            Errors = new List<string>();
        }
    }

    public sealed class VehicleOrderData
    {
        public string Vin17 { get; set; }
        public string Series { get; set; }
        public string TypeKey { get; set; }
        public string Zeitkriterium { get; set; }
        public string PaintCode { get; set; }
        public string UpholsteryCode { get; set; }
        public int FaVersion { get; set; }
        public string VehicleCategory { get; set; }
        public string ControlClass { get; set; }
        public string Checksum { get; set; }
        public string CheckDigit { get; set; }
        public string Location { get; set; }
        public DateTime? TimestampUtc { get; set; }
        public List<string> SaCodes { get; private set; }
        public List<string> EWords { get; private set; }
        public List<string> HoWords { get; private set; }
        public VehicleOrderFormat SourceFormat { get; set; }

        public VehicleOrderData()
        {
            Vin17 = String.Empty;
            Series = String.Empty;
            TypeKey = String.Empty;
            Zeitkriterium = String.Empty;
            PaintCode = String.Empty;
            UpholsteryCode = String.Empty;
            FaVersion = 3;
            VehicleCategory = String.Empty;
            ControlClass = String.Empty;
            Checksum = String.Empty;
            CheckDigit = String.Empty;
            Location = String.Empty;
            SaCodes = new List<string>();
            EWords = new List<string>();
            HoWords = new List<string>();
            SourceFormat = VehicleOrderFormat.Unknown;
        }

        public VehicleOrderData Clone()
        {
            VehicleOrderData copy = new VehicleOrderData();
            copy.Vin17 = Vin17 ?? String.Empty;
            copy.Series = Series ?? String.Empty;
            copy.TypeKey = TypeKey ?? String.Empty;
            copy.Zeitkriterium = Zeitkriterium ?? String.Empty;
            copy.PaintCode = PaintCode ?? String.Empty;
            copy.UpholsteryCode = UpholsteryCode ?? String.Empty;
            copy.FaVersion = FaVersion;
            copy.VehicleCategory = VehicleCategory ?? String.Empty;
            copy.ControlClass = ControlClass ?? String.Empty;
            copy.Checksum = Checksum ?? String.Empty;
            copy.CheckDigit = CheckDigit ?? String.Empty;
            copy.Location = Location ?? String.Empty;
            copy.TimestampUtc = TimestampUtc;
            copy.SourceFormat = SourceFormat;
            copy.SaCodes.AddRange(SaCodes);
            copy.EWords.AddRange(EWords);
            copy.HoWords.AddRange(HoWords);
            return copy;
        }

        public void SetVin17(string vin17)
        {
            string normalized = VehicleOrderCodec.NormalizeCode(vin17);
            if (normalized.Length == 0) {
                Vin17 = String.Empty;
                return;
            }
            if (!VehicleOrderCodec.IsValidVin17(normalized)) {
                throw new ArgumentException("Invalid ISO 3779 17-character VIN: '" + normalized + "'.", "vin17");
            }
            Vin17 = normalized;
        }

        public void SetSeries(string series)
        {
            string normalized = VehicleOrderCodec.NormalizeCode(series);
            if (!VehicleOrderCodec.IsValidSeries(normalized)) {
                throw new ArgumentException("Invalid BMW series/Baureihe: '" + normalized + "'.", "series");
            }
            Series = normalized;
        }

        public void SetTypeKey(string typeKey)
        {
            string normalized = VehicleOrderCodec.NormalizeCode(typeKey);
            if (!VehicleOrderCodec.IsValidTypeKey(normalized)) {
                throw new ArgumentException("Invalid 4-character TypeKey: '" + normalized + "'.", "typeKey");
            }
            TypeKey = normalized;
        }

        public void SetZeitkriterium(string zeitkriterium)
        {
            string normalized = VehicleOrderCodec.NormalizeCode(zeitkriterium);
            if (!VehicleOrderCodec.IsValidZeitkriterium(normalized)) {
                throw new ArgumentException("Invalid Zeitkriterium (expected MMYY with month 01..12): '" + normalized + "'.", "zeitkriterium");
            }
            Zeitkriterium = normalized;
        }

        public void SetPaintCode(string paintCode)
        {
            string normalized = VehicleOrderCodec.NormalizeCode(paintCode);
            if (!VehicleOrderCodec.IsValidPaintCode(normalized)) {
                throw new ArgumentException("Invalid 4-character PaintCode: '" + normalized + "'.", "paintCode");
            }
            PaintCode = normalized;
        }

        public void SetUpholsteryCode(string upholsteryCode)
        {
            string normalized = VehicleOrderCodec.NormalizeCode(upholsteryCode);
            if (!VehicleOrderCodec.IsValidUpholsteryCode(normalized)) {
                throw new ArgumentException("Invalid 4-character UpholsteryCode: '" + normalized + "'.", "upholsteryCode");
            }
            UpholsteryCode = normalized;
        }

        public bool AddSaCode(string code)
        {
            return AddOptionToList(SaCodes, code, "SA");
        }

        public bool RemoveSaCode(string code)
        {
            return RemoveOptionFromList(SaCodes, code);
        }

        public int AddSaCodes(IEnumerable<string> codes)
        {
            return AddOptionsToList(SaCodes, codes, "SA");
        }

        public int RemoveSaCodes(IEnumerable<string> codes)
        {
            return RemoveOptionsFromList(SaCodes, codes);
        }

        public bool AddEWord(string code)
        {
            return AddOptionToList(EWords, code, "E-Word");
        }

        public bool RemoveEWord(string code)
        {
            return RemoveOptionFromList(EWords, code);
        }

        public int AddEWords(IEnumerable<string> codes)
        {
            return AddOptionsToList(EWords, codes, "E-Word");
        }

        public int RemoveEWords(IEnumerable<string> codes)
        {
            return RemoveOptionsFromList(EWords, codes);
        }

        public bool AddHoWord(string code)
        {
            return AddOptionToList(HoWords, code, "HO-Word");
        }

        public bool RemoveHoWord(string code)
        {
            return RemoveOptionFromList(HoWords, code);
        }

        public int AddHoWords(IEnumerable<string> codes)
        {
            return AddOptionsToList(HoWords, codes, "HO-Word");
        }

        public int RemoveHoWords(IEnumerable<string> codes)
        {
            return RemoveOptionsFromList(HoWords, codes);
        }

        public void NormalizeAndSort()
        {
            Vin17 = VehicleOrderCodec.NormalizeCode(Vin17);
            Series = VehicleOrderCodec.NormalizeCode(Series);
            TypeKey = VehicleOrderCodec.NormalizeCode(TypeKey);
            Zeitkriterium = VehicleOrderCodec.NormalizeCode(Zeitkriterium);
            PaintCode = VehicleOrderCodec.NormalizeCode(PaintCode);
            UpholsteryCode = VehicleOrderCodec.NormalizeCode(UpholsteryCode);
            VehicleCategory = VehicleCategory == null ? String.Empty : VehicleCategory.Trim();
            ControlClass = ControlClass == null ? String.Empty : ControlClass.Trim();
            Checksum = Checksum == null ? String.Empty : Checksum.Trim();
            CheckDigit = CheckDigit == null ? String.Empty : CheckDigit.Trim();
            Location = Location == null ? String.Empty : Location.Trim();
            NormalizeCodeList(SaCodes);
            NormalizeCodeList(EWords);
            NormalizeCodeList(HoWords);
        }

        private static bool AddOptionToList(List<string> list, string code, string label)
        {
            string normalized = VehicleOrderCodec.NormalizeCode(code);
            if (!VehicleOrderCodec.IsValidOptionCode(normalized)) {
                throw new ArgumentException("Invalid " + label + " code: '" + normalized + "'.", "code");
            }
            NormalizeCodeList(list);
            int idx = list.BinarySearch(normalized, StringComparer.Ordinal);
            if (idx >= 0) {
                return false;
            }
            list.Insert(~idx, normalized);
            return true;
        }

        private static bool RemoveOptionFromList(List<string> list, string code)
        {
            string normalized = VehicleOrderCodec.NormalizeCode(code);
            if (normalized.Length == 0) return false;
            bool removed = false;
            for (int i = list.Count - 1; i >= 0; i--) {
                if (String.Equals(VehicleOrderCodec.NormalizeCode(list[i]), normalized, StringComparison.Ordinal)) {
                    list.RemoveAt(i);
                    removed = true;
                }
            }
            if (removed) {
                NormalizeCodeList(list);
            }
            return removed;
        }

        private static int AddOptionsToList(List<string> list, IEnumerable<string> codes, string label)
        {
            if (codes == null) throw new ArgumentNullException("codes");
            List<string> validated = new List<string>();
            foreach (string raw in codes) {
                string normalized = VehicleOrderCodec.NormalizeCode(raw);
                if (!VehicleOrderCodec.IsValidOptionCode(normalized)) {
                    throw new ArgumentException("Invalid " + label + " code: '" + normalized + "'.", "codes");
                }
                validated.Add(normalized);
            }
            int added = 0;
            for (int i = 0; i < validated.Count; i++) {
                if (AddOptionToList(list, validated[i], label)) {
                    added++;
                }
            }
            return added;
        }

        private static int RemoveOptionsFromList(List<string> list, IEnumerable<string> codes)
        {
            if (codes == null) throw new ArgumentNullException("codes");
            int removed = 0;
            foreach (string raw in codes) {
                if (RemoveOptionFromList(list, raw)) {
                    removed++;
                }
            }
            return removed;
        }

        private static void NormalizeCodeList(List<string> list)
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            List<string> cleaned = new List<string>(list.Count);
            for (int i = 0; i < list.Count; i++) {
                string normalized = VehicleOrderCodec.NormalizeCode(list[i]);
                if (normalized.Length == 0) continue;
                if (seen.Add(normalized)) {
                    cleaned.Add(normalized);
                }
            }
            cleaned.Sort(StringComparer.Ordinal);
            list.Clear();
            list.AddRange(cleaned);
        }
    }

    public static class VehicleOrderCodec
    {
        public const int MaxInputBytes = 1024 * 1024;
        public const string EsysFaNamespace = "http://bmw.com/2005/psdz.data.fa";
        private const int MaxMetaFieldLength = 64;
        private const int MaxXmlDepth = 32;
        private static readonly char[] CompactDelimiters = new char[] { '#', '*', '%', '&', '$', '-', '+', '\u00A7', '!' };
        private static readonly char[] TokenSplitChars = new char[] { ' ', '\t', '\r', '\n', ',', ';' };

        private sealed class Utf8StringWriter : StringWriter
        {
            private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

            public Utf8StringWriter() : base(CultureInfo.InvariantCulture) { }

            public override Encoding Encoding
            {
                get { return Utf8NoBom; }
            }
        }

        public static string NormalizeCode(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return String.Empty;
            return value.Trim().ToUpperInvariant();
        }

        public static bool IsValidVin17(string value)
        {
            if (value == null || value.Length != 17) return false;
            for (int i = 0; i < 17; i++) {
                char c = value[i];
                bool isDigit = c >= '0' && c <= '9';
                bool isUpperLetter = c >= 'A' && c <= 'Z';
                if (!isDigit && !isUpperLetter) return false;
                if (c == 'I' || c == 'O' || c == 'Q') return false;
            }
            return true;
        }

        public static bool IsValidSeries(string value)
        {
            if (value == null || value.Length < 3 || value.Length > 4) return false;
            char first = value[0];
            if (first < 'A' || first > 'Z') return false;
            for (int i = 1; i < value.Length; i++) {
                if (!IsAsciiUpperAlnum(value[i])) return false;
            }
            return true;
        }

        public static bool IsValidTypeKey(string value)
        {
            return IsFixedUpperAlnum(value, 4);
        }

        public static bool IsValidZeitkriterium(string value)
        {
            if (value == null || value.Length != 4) return false;
            for (int i = 0; i < 4; i++) {
                if (value[i] < '0' || value[i] > '9') return false;
            }
            int month = (value[0] - '0') * 10 + (value[1] - '0');
            return month >= 1 && month <= 12;
        }

        public static bool IsValidPaintCode(string value)
        {
            return IsFixedUpperAlnum(value, 4);
        }

        public static bool IsValidUpholsteryCode(string value)
        {
            return IsFixedUpperAlnum(value, 4);
        }

        public static bool IsValidOptionCode(string value)
        {
            if (value == null || value.Length < 3 || value.Length > 4) return false;
            for (int i = 0; i < value.Length; i++) {
                if (!IsAsciiUpperAlnum(value[i])) return false;
            }
            return true;
        }

        public static string FormatBn2020Series(string series)
        {
            string normalized = NormalizeCode(series);
            if (!IsValidSeries(normalized)) return normalized;
            if (normalized.StartsWith("NA", StringComparison.Ordinal)) return normalized;
            int split = 0;
            while (split < normalized.Length && normalized[split] >= 'A' && normalized[split] <= 'Z') {
                split++;
            }
            if (split == 0 || split == normalized.Length) return normalized;
            for (int i = split; i < normalized.Length; i++) {
                if (normalized[i] < '0' || normalized[i] > '9') return normalized;
            }
            string letters = normalized.Substring(0, split);
            string digits = normalized.Substring(split).TrimStart('0');
            if (digits.Length == 0) digits = "0";
            if (letters.Length + digits.Length > 4) return normalized;
            return letters + digits.PadLeft(4 - letters.Length, '0');
        }

        public static VehicleOrderFormat DetectFormat(string text)
        {
            if (String.IsNullOrWhiteSpace(text)) return VehicleOrderFormat.Unknown;
            if (text.Length > MaxInputBytes || Encoding.UTF8.GetByteCount(text) > MaxInputBytes) {
                return VehicleOrderFormat.Unknown;
            }
            string trimmed = StripLeadingBom(text).Trim();
            if (trimmed.Length == 0) return VehicleOrderFormat.Unknown;
            if (trimmed[0] == '<') {
                return DetectXmlRootFormat(trimmed);
            }
            if (LooksLikeCompactFaString(trimmed)) {
                return VehicleOrderFormat.CompactFaString;
            }
            return VehicleOrderFormat.Unknown;
        }

        public static VehicleOrderParseResult ParseFile(string filePath)
        {
            if (String.IsNullOrWhiteSpace(filePath)) {
                return FailParse("File path is empty.");
            }
            string trimmed = filePath.Trim();
            string pathError;
            string fullPath;
            if (!TryValidateLocalFilePath(trimmed, out fullPath, out pathError)) {
                return FailParse(pathError);
            }
            if (!File.Exists(fullPath)) {
                return FailParse("File not found: " + Path.GetFileName(fullPath));
            }
            try {
                EnsureNoReparseAncestors(fullPath);
            }
            catch (Exception ex) {
                return FailParse(ex.Message);
            }

            byte[] bytes;
            try {
                FileInfo info = new FileInfo(fullPath);
                if (!info.Exists || info.Length <= 0) {
                    return FailParse("Vehicle order file is empty.");
                }
                if (info.Length > MaxInputBytes) {
                    return FailParse("Vehicle order file exceeds maximum allowed size (1 MB).");
                }
                using (FileStream fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) {
                    EnsureNoReparseAncestors(fullPath);
                    if (!TryReadBoundedStream(fs, MaxInputBytes, out bytes)) {
                        return FailParse("Vehicle order file exceeds maximum allowed size (1 MB).");
                    }
                }
            }
            catch (Exception ex) {
                return FailParse("Failed to read vehicle order file: " + ex.Message);
            }

            return ParseBytes(bytes);
        }

        public static VehicleOrderParseResult ParseBytes(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) {
                return FailParse("Input payload is empty.");
            }
            if (bytes.Length > MaxInputBytes) {
                return FailParse("Input payload exceeds maximum allowed size (1 MB).");
            }
            if (LooksLikeXmlBytes(bytes)) {
                return ParseXmlStream(bytes);
            }
            string text;
            try {
                text = DecodeTextBytesStrict(bytes);
            }
            catch (Exception ex) {
                return FailParse("Invalid text payload encoding: " + ex.Message);
            }
            return Parse(text);
        }

        public static VehicleOrderParseResult Parse(string text)
        {
            if (String.IsNullOrWhiteSpace(text)) {
                return FailParse("Input text is empty.");
            }
            if (text.Length > MaxInputBytes || Encoding.UTF8.GetByteCount(text) > MaxInputBytes) {
                return FailParse("Input text exceeds maximum allowed size (1 MB).");
            }
            string trimmed = StripLeadingBom(text).Trim();
            if (trimmed.Length == 0) {
                return FailParse("Input text is empty.");
            }
            if (trimmed[0] == '<') {
                return ParseXmlString(trimmed);
            }
            return ParseCompactFaString(trimmed);
        }

        public static bool TryParse(string text, out VehicleOrderData data, out VehicleOrderFormat format, out string error)
        {
            VehicleOrderParseResult result = Parse(text);
            data = result.Data;
            format = result.Format;
            error = result.Error;
            return result.Ok;
        }

        public static VehicleOrderValidationResult Validate(VehicleOrderData data)
        {
            VehicleOrderValidationResult result = new VehicleOrderValidationResult();
            if (data == null) {
                result.Errors.Add("VehicleOrderData is null.");
                result.IsValid = false;
                return result;
            }

            if (!String.IsNullOrEmpty(data.Vin17) && !IsValidVin17(data.Vin17)) {
                result.Errors.Add("VIN17 must be 17 valid ISO 3779 uppercase characters (no I, O, Q): '" + data.Vin17 + "'.");
            }
            if (!IsValidSeries(data.Series)) {
                result.Errors.Add("Series/Baureihe must be 3-4 uppercase ASCII characters starting with A-Z: '" + (data.Series ?? String.Empty) + "'.");
            }
            if (!IsValidTypeKey(data.TypeKey)) {
                result.Errors.Add("TypeKey must be 4 uppercase ASCII alphanumeric characters: '" + (data.TypeKey ?? String.Empty) + "'.");
            }
            if (!IsValidZeitkriterium(data.Zeitkriterium)) {
                result.Errors.Add("Zeitkriterium must be MMYY with month 01..12: '" + (data.Zeitkriterium ?? String.Empty) + "'.");
            }
            if (!IsValidPaintCode(data.PaintCode)) {
                result.Errors.Add("PaintCode must be 4 uppercase ASCII alphanumeric characters: '" + (data.PaintCode ?? String.Empty) + "'.");
            }
            if (!IsValidUpholsteryCode(data.UpholsteryCode)) {
                result.Errors.Add("UpholsteryCode must be 4 uppercase ASCII alphanumeric characters: '" + (data.UpholsteryCode ?? String.Empty) + "'.");
            }
            if (data.FaVersion < 1 || data.FaVersion > 99) {
                result.Errors.Add("FaVersion must be between 1 and 99.");
            }
            ValidateCompactSafeMeta(data.VehicleCategory, "VehicleCategory", result.Errors);
            ValidateCompactSafeMeta(data.ControlClass, "ControlClass", result.Errors);
            ValidateOptionalMeta(data.Checksum, "Checksum", result.Errors);
            ValidateOptionalMeta(data.CheckDigit, "CheckDigit", result.Errors);
            ValidateOptionalMeta(data.Location, "Location", result.Errors);
            ValidateCodeCollection(data.SaCodes, "SA", result.Errors);
            ValidateCodeCollection(data.EWords, "E-Word", result.Errors);
            ValidateCodeCollection(data.HoWords, "HO-Word", result.Errors);

            result.IsValid = result.Errors.Count == 0;
            return result;
        }

        public static VehicleOrderValidationResult ValidateForIstaXml(VehicleOrderData data)
        {
            VehicleOrderValidationResult result = Validate(data);
            if (data == null) {
                return result;
            }
            if (!IsValidVin17(data.Vin17)) {
                if (String.IsNullOrEmpty(data.Vin17)) {
                    result.Errors.Add("ISTA VehicleOrder XML requires a valid 17-character VIN17.");
                }
            }
            if (data.SaCodes.Count == 0) {
                result.Errors.Add("ISTA VehicleOrder XML requires at least one SA option code.");
            }
            for (int i = 0; i < data.SaCodes.Count; i++) {
                string sa = data.SaCodes[i];
                if (sa == null) continue;
                if (sa.Length != 3 && !(sa.Length == 4 && sa[0] == '0')) {
                    result.Errors.Add("ISTA VehicleOrder XML requires 3-character option codes (or 4-character codes with leading '0'): '" + sa + "'.");
                }
            }
            for (int i = 0; i < data.EWords.Count; i++) {
                string ew = data.EWords[i];
                if (ew != null && ew.Length != 4) {
                    result.Errors.Add("ISTA VehicleOrder XML requires 4-character eWord codes: '" + ew + "'.");
                }
            }
            for (int i = 0; i < data.HoWords.Count; i++) {
                string ho = data.HoWords[i];
                if (ho != null && ho.Length != 4) {
                    result.Errors.Add("ISTA VehicleOrder XML requires 4-character hoWord codes: '" + ho + "'.");
                }
            }
            result.IsValid = result.Errors.Count == 0;
            return result;
        }

        public static VehicleOrderDiff ComputeDiff(VehicleOrderData before, VehicleOrderData after)
        {
            if (before == null) throw new ArgumentNullException("before");
            if (after == null) throw new ArgumentNullException("after");

            VehicleOrderData left = before.Clone();
            VehicleOrderData right = after.Clone();
            left.NormalizeAndSort();
            right.NormalizeAndSort();

            VehicleOrderDiff diff = new VehicleOrderDiff();
            CompareHeader(diff, "Vin17", left.Vin17, right.Vin17);
            CompareHeader(diff, "Series", left.Series, right.Series);
            CompareHeader(diff, "TypeKey", left.TypeKey, right.TypeKey);
            CompareHeader(diff, "Zeitkriterium", left.Zeitkriterium, right.Zeitkriterium);
            CompareHeader(diff, "PaintCode", left.PaintCode, right.PaintCode);
            CompareHeader(diff, "UpholsteryCode", left.UpholsteryCode, right.UpholsteryCode);
            CompareHeader(diff, "FaVersion", left.FaVersion.ToString(CultureInfo.InvariantCulture), right.FaVersion.ToString(CultureInfo.InvariantCulture));
            CompareHeader(diff, "VehicleCategory", left.VehicleCategory, right.VehicleCategory);
            CompareHeader(diff, "ControlClass", left.ControlClass, right.ControlClass);

            ComputeListDiff(left.SaCodes, right.SaCodes, diff.AddedSa, diff.RemovedSa);
            ComputeListDiff(left.EWords, right.EWords, diff.AddedEWords, diff.RemovedEWords);
            ComputeListDiff(left.HoWords, right.HoWords, diff.AddedHoWords, diff.RemovedHoWords);
            return diff;
        }

        public static string ToEsysXml(VehicleOrderData data)
        {
            if (data == null) throw new ArgumentNullException("data");
            RejectBlankListEntries(data);
            VehicleOrderData normalized = data.Clone();
            normalized.NormalizeAndSort();
            VehicleOrderValidationResult validation = Validate(normalized);
            if (!validation.IsValid) {
                throw new InvalidOperationException("Cannot export invalid VehicleOrderData to E-Sys XML: " + String.Join(" ", validation.Errors));
            }

            XmlWriterSettings settings = new XmlWriterSettings();
            settings.Indent = true;
            settings.IndentChars = "  ";
            settings.NewLineChars = "\n";
            settings.Encoding = new UTF8Encoding(false);
            settings.OmitXmlDeclaration = false;

            using (Utf8StringWriter sw = new Utf8StringWriter()) {
                using (XmlWriter writer = XmlWriter.Create(sw, settings)) {
                    writer.WriteStartDocument();
                    writer.WriteStartElement("faList", EsysFaNamespace);
                    writer.WriteStartElement("id", EsysFaNamespace);
                    writer.WriteAttributeString("name", "FA");
                    if (normalized.Vin17.Length > 0) {
                        writer.WriteAttributeString("vinLong", normalized.Vin17);
                    }
                    writer.WriteStartElement("header", EsysFaNamespace);
                    if (normalized.Vin17.Length > 0) {
                        writer.WriteAttributeString("vinLong", normalized.Vin17);
                    }
                    writer.WriteEndElement();
                    writer.WriteStartElement("fa", EsysFaNamespace);
                    writer.WriteStartElement("standardFA", EsysFaNamespace);
                    writer.WriteAttributeString("entwicklungsbaureihe", normalized.Series);
                    writer.WriteAttributeString("faVersion", normalized.FaVersion.ToString(CultureInfo.InvariantCulture));
                    writer.WriteAttributeString("lackcode", normalized.PaintCode);
                    writer.WriteAttributeString("polstercode", normalized.UpholsteryCode);
                    writer.WriteAttributeString("typschluessel", normalized.TypeKey);
                    writer.WriteAttributeString("zeitkriterium", normalized.Zeitkriterium);
                    if (normalized.VehicleCategory.Length > 0) {
                        writer.WriteAttributeString("fahrzeugKategorie", normalized.VehicleCategory);
                    }
                    if (normalized.ControlClass.Length > 0) {
                        writer.WriteAttributeString("kontrollKlasse", normalized.ControlClass);
                    }
                    for (int i = 0; i < normalized.EWords.Count; i++) {
                        writer.WriteElementString("eWort", EsysFaNamespace, normalized.EWords[i]);
                    }
                    for (int i = 0; i < normalized.HoWords.Count; i++) {
                        writer.WriteElementString("hoWort", EsysFaNamespace, normalized.HoWords[i]);
                    }
                    for (int i = 0; i < normalized.SaCodes.Count; i++) {
                        writer.WriteElementString("salapa", EsysFaNamespace, normalized.SaCodes[i]);
                    }
                    writer.WriteEndElement();
                    writer.WriteEndElement();
                    writer.WriteEndElement();
                    writer.WriteEndElement();
                    writer.WriteEndDocument();
                }
                return sw.ToString();
            }
        }

        public static string ToIstaXml(VehicleOrderData data)
        {
            return ToIstaXml(data, DateTime.UtcNow);
        }

        public static string ToIstaXml(VehicleOrderData data, DateTime utcNow)
        {
            if (data == null) throw new ArgumentNullException("data");
            RejectBlankListEntries(data);
            VehicleOrderData normalized = data.Clone();
            normalized.NormalizeAndSort();
            VehicleOrderValidationResult validation = ValidateForIstaXml(normalized);
            if (!validation.IsValid) {
                throw new InvalidOperationException("Cannot export VehicleOrderData to ISTA XML: " + String.Join(" ", validation.Errors));
            }

            List<string> istaOptions = new List<string>(normalized.SaCodes.Count);
            HashSet<string> seenOptions = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < normalized.SaCodes.Count; i++) {
                string sa = normalized.SaCodes[i];
                string code3 = sa.Length == 4 && sa[0] == '0' ? sa.Substring(1) : sa;
                if (seenOptions.Add(code3)) {
                    istaOptions.Add(code3);
                }
            }
            istaOptions.Sort(StringComparer.Ordinal);

            DateTime stamp = normalized.TimestampUtc.HasValue ? normalized.TimestampUtc.Value.ToUniversalTime() : utcNow.ToUniversalTime();
            string timeText = stamp.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
            string checkDigit = normalized.CheckDigit.Length > 0 ? normalized.CheckDigit : "0";
            string location = normalized.Location.Length > 0 ? normalized.Location : "OFFLINE";
            string checksum = normalized.Checksum.Length > 0 ? normalized.Checksum : "0000";

            XmlWriterSettings settings = new XmlWriterSettings();
            settings.Indent = true;
            settings.IndentChars = "  ";
            settings.NewLineChars = "\n";
            settings.Encoding = new UTF8Encoding(false);
            settings.OmitXmlDeclaration = false;

            using (Utf8StringWriter sw = new Utf8StringWriter()) {
                using (XmlWriter writer = XmlWriter.Create(sw, settings)) {
                    writer.WriteStartDocument();
                    writer.WriteStartElement("vehicleOrders");
                    writer.WriteStartElement("order");
                    writer.WriteStartElement("coding");
                    writer.WriteAttributeString("vinLong", normalized.Vin17);
                    writer.WriteAttributeString("checkDigit", checkDigit);
                    writer.WriteAttributeString("location", location);
                    writer.WriteAttributeString("time", timeText);

                    writer.WriteElementString("checksum", checksum);

                    writer.WriteStartElement("model");
                    writer.WriteAttributeString("type", normalized.TypeKey);
                    writer.WriteAttributeString("buildVersion", normalized.Zeitkriterium);
                    writer.WriteString(normalized.Series);
                    writer.WriteEndElement();

                    writer.WriteElementString("paintCode", normalized.PaintCode);
                    writer.WriteElementString("upholstery", normalized.UpholsteryCode);

                    if (normalized.VehicleCategory.Length > 0) {
                        writer.WriteElementString("vehicleCategory", normalized.VehicleCategory);
                    }
                    if (normalized.ControlClass.Length > 0) {
                        writer.WriteElementString("controlClass", normalized.ControlClass);
                    }

                    writer.WriteStartElement("options");
                    for (int i = 0; i < istaOptions.Count; i++) {
                        writer.WriteElementString("option", istaOptions[i]);
                    }
                    writer.WriteEndElement();

                    if (normalized.EWords.Count > 0) {
                        writer.WriteStartElement("eWords");
                        for (int i = 0; i < normalized.EWords.Count; i++) {
                            writer.WriteElementString("eWord", normalized.EWords[i]);
                        }
                        writer.WriteEndElement();
                    }

                    if (normalized.HoWords.Count > 0) {
                        writer.WriteStartElement("hoWords");
                        for (int i = 0; i < normalized.HoWords.Count; i++) {
                            writer.WriteElementString("hoWord", normalized.HoWords[i]);
                        }
                        writer.WriteEndElement();
                    }

                    writer.WriteEndElement();
                    writer.WriteEndElement();
                    writer.WriteEndElement();
                    writer.WriteEndDocument();
                }
                return sw.ToString();
            }
        }

        public static string ToCompactFaString(VehicleOrderData data)
        {
            if (data == null) throw new ArgumentNullException("data");
            RejectBlankListEntries(data);
            VehicleOrderData normalized = data.Clone();
            normalized.NormalizeAndSort();
            VehicleOrderValidationResult validation = Validate(normalized);
            if (!validation.IsValid) {
                throw new InvalidOperationException("Cannot export invalid VehicleOrderData to compact FA string: " + String.Join(" ", validation.Errors));
            }

            StringBuilder sb = new StringBuilder();
            sb.Append(normalized.Series);
            sb.Append('#').Append(normalized.Zeitkriterium);
            sb.Append('*').Append(normalized.TypeKey);
            sb.Append('%').Append(normalized.PaintCode);
            sb.Append('&').Append(normalized.UpholsteryCode);
            if (normalized.VehicleCategory.Length > 0) {
                sb.Append('\u00A7').Append(normalized.VehicleCategory);
            }
            if (normalized.ControlClass.Length > 0) {
                sb.Append('!').Append(normalized.ControlClass);
            }
            for (int i = 0; i < normalized.SaCodes.Count; i++) {
                sb.Append('$').Append(normalized.SaCodes[i]);
            }
            for (int i = 0; i < normalized.EWords.Count; i++) {
                sb.Append('-').Append(normalized.EWords[i]);
            }
            for (int i = 0; i < normalized.HoWords.Count; i++) {
                sb.Append('+').Append(normalized.HoWords[i]);
            }
            return sb.ToString();
        }

        private static XmlReaderSettings CreateSafeXmlReaderSettings()
        {
            XmlReaderSettings settings = new XmlReaderSettings();
            settings.DtdProcessing = DtdProcessing.Prohibit;
            settings.XmlResolver = null;
            settings.MaxCharactersInDocument = MaxInputBytes;
            settings.MaxCharactersFromEntities = 0;
            settings.IgnoreComments = true;
            settings.IgnoreProcessingInstructions = true;
            settings.IgnoreWhitespace = true;
            return settings;
        }

        private static VehicleOrderFormat DetectXmlRootFormat(string xml)
        {
            try {
                using (StringReader sr = new StringReader(xml))
                using (XmlReader reader = XmlReader.Create(sr, CreateSafeXmlReaderSettings())) {
                    while (reader.Read()) {
                        if (reader.NodeType == XmlNodeType.Element) {
                            string name = reader.LocalName;
                            if (String.Equals(name, "faList", StringComparison.Ordinal) ||
                                String.Equals(name, "fa", StringComparison.Ordinal)) {
                                return VehicleOrderFormat.EsysXml;
                            }
                            if (String.Equals(name, "vehicleOrders", StringComparison.Ordinal)) {
                                return String.IsNullOrEmpty(reader.NamespaceURI)
                                    ? VehicleOrderFormat.IstaXml
                                    : VehicleOrderFormat.Unknown;
                            }
                            return VehicleOrderFormat.Unknown;
                        }
                    }
                }
            }
            catch (Exception) {
                return VehicleOrderFormat.Unknown;
            }
            return VehicleOrderFormat.Unknown;
        }

        private static VehicleOrderParseResult ParseXmlString(string xml)
        {
            XmlDocument doc = new XmlDocument();
            doc.XmlResolver = null;
            try {
                using (StringReader checkReader = new StringReader(xml))
                using (XmlReader depthReader = XmlReader.Create(checkReader, CreateSafeXmlReaderSettings())) {
                    VerifyXmlDepth(depthReader);
                }
                using (StringReader sr = new StringReader(xml))
                using (XmlReader reader = XmlReader.Create(sr, CreateSafeXmlReaderSettings())) {
                    doc.Load(reader);
                }
            }
            catch (Exception ex) {
                return FailParse("Invalid or unsafe XML payload: " + ex.Message);
            }
            return ParseXmlDocument(doc);
        }

        private static VehicleOrderParseResult ParseXmlStream(byte[] bytes)
        {
            XmlDocument doc = new XmlDocument();
            doc.XmlResolver = null;
            try {
                using (MemoryStream checkStream = new MemoryStream(bytes, false))
                using (XmlReader depthReader = XmlReader.Create(checkStream, CreateSafeXmlReaderSettings())) {
                    VerifyXmlDepth(depthReader);
                }
                using (MemoryStream ms = new MemoryStream(bytes, false))
                using (XmlReader reader = XmlReader.Create(ms, CreateSafeXmlReaderSettings())) {
                    doc.Load(reader);
                }
            }
            catch (Exception ex) {
                return FailParse("Invalid or unsafe XML payload: " + ex.Message);
            }
            return ParseXmlDocument(doc);
        }

        private static void VerifyXmlDepth(XmlReader reader)
        {
            while (reader.Read()) {
                if (reader.Depth > MaxXmlDepth) {
                    throw new XmlException("XML nesting exceeds maximum allowed depth.");
                }
            }
        }

        private static VehicleOrderParseResult ParseXmlDocument(XmlDocument doc)
        {
            XmlElement root = doc.DocumentElement;
            if (root == null) {
                return FailParse("XML document has no root element.");
            }
            string rootName = root.LocalName;
            if (String.Equals(rootName, "faList", StringComparison.Ordinal) ||
                String.Equals(rootName, "fa", StringComparison.Ordinal)) {
                return ParseEsysXmlElement(root);
            }
            if (String.Equals(rootName, "vehicleOrders", StringComparison.Ordinal)) {
                return ParseIstaXmlElement(root);
            }
            return FailParse("Unsupported XML root element '<" + rootName + ">'. Expected '<faList>' or '<vehicleOrders>'.");
        }

        private static VehicleOrderParseResult ParseEsysXmlElement(XmlElement root)
        {
            VehicleOrderData data = new VehicleOrderData();
            data.SourceFormat = VehicleOrderFormat.EsysXml;

            List<string> vinCandidates = new List<string>();
            CollectEsysVinCandidates(root, vinCandidates);
            string resolvedVin = String.Empty;
            for (int i = 0; i < vinCandidates.Count; i++) {
                string cand = NormalizeCode(vinCandidates[i]);
                if (cand.Length == 0) continue;
                if (resolvedVin.Length == 0) {
                    resolvedVin = cand;
                } else if (!String.Equals(resolvedVin, cand, StringComparison.Ordinal)) {
                    return FailParse("Conflicting VIN values in E-Sys FA XML: '" + resolvedVin + "' vs '" + cand + "'.", VehicleOrderFormat.EsysXml);
                }
            }
            data.Vin17 = resolvedVin;

            XmlElement standardFa = FindFirstDescendantByLocalName(root, "standardFA");
            if (standardFa == null) {
                return FailParse("E-Sys FA XML is missing '<standardFA>' element.", VehicleOrderFormat.EsysXml);
            }

            data.Series = NormalizeCode(GetAttributeByLocalName(standardFa, "entwicklungsbaureihe"));
            string typeKey = GetAttributeByLocalName(standardFa, "typschluessel");
            if (String.IsNullOrWhiteSpace(typeKey)) {
                typeKey = GetAttributeByLocalName(standardFa, "typeKey");
            }
            data.TypeKey = NormalizeCode(typeKey);
            data.Zeitkriterium = NormalizeCode(GetAttributeByLocalName(standardFa, "zeitkriterium"));
            data.PaintCode = NormalizeCode(GetAttributeByLocalName(standardFa, "lackcode"));
            data.UpholsteryCode = NormalizeCode(GetAttributeByLocalName(standardFa, "polstercode"));

            string faVersionText = GetAttributeByLocalName(standardFa, "faVersion");
            if (!String.IsNullOrWhiteSpace(faVersionText)) {
                int parsedVer;
                if (!Int32.TryParse(faVersionText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedVer)) {
                    return FailParse("Invalid faVersion attribute in E-Sys FA XML: '" + faVersionText + "'.", VehicleOrderFormat.EsysXml);
                }
                data.FaVersion = parsedVer;
            }

            string vehicleCat = GetAttributeByLocalName(standardFa, "fahrzeugKategorie");
            if (String.IsNullOrWhiteSpace(vehicleCat)) {
                vehicleCat = GetAttributeByLocalName(standardFa, "vehicleCategory");
            }
            data.VehicleCategory = vehicleCat == null ? String.Empty : vehicleCat.Trim();

            string controlClass = GetAttributeByLocalName(standardFa, "kontrollKlasse");
            if (String.IsNullOrWhiteSpace(controlClass)) {
                controlClass = GetAttributeByLocalName(standardFa, "controlClass");
            }
            data.ControlClass = controlClass == null ? String.Empty : controlClass.Trim();

            foreach (XmlNode child in standardFa.ChildNodes) {
                XmlElement elem = child as XmlElement;
                if (elem == null) continue;
                if (String.Equals(elem.LocalName, "salapa", StringComparison.Ordinal)) {
                    AppendXmlCodes(elem.InnerText, data.SaCodes);
                } else if (String.Equals(elem.LocalName, "eWort", StringComparison.Ordinal)) {
                    AppendXmlCodes(elem.InnerText, data.EWords);
                } else if (String.Equals(elem.LocalName, "hoWort", StringComparison.Ordinal)) {
                    AppendXmlCodes(elem.InnerText, data.HoWords);
                }
            }

            return FinalizeParsedData(data, VehicleOrderFormat.EsysXml);
        }

        private static VehicleOrderParseResult ParseIstaXmlElement(XmlElement root)
        {
            if (!String.IsNullOrEmpty(root.NamespaceURI)) {
                return FailParse("ISTA VehicleOrder XML must use the empty namespace.", VehicleOrderFormat.IstaXml);
            }
            XmlElement order = null;
            foreach (XmlNode child in root.ChildNodes) {
                XmlElement elem = child as XmlElement;
                if (elem == null) continue;
                if (!String.IsNullOrEmpty(elem.NamespaceURI) || !String.Equals(elem.LocalName, "order", StringComparison.Ordinal)) {
                    return FailParse("ISTA VehicleOrder XML contains unexpected or namespaced element under '<vehicleOrders>'.", VehicleOrderFormat.IstaXml);
                }
                if (order == null) order = elem;
            }
            if (order == null) {
                return FailParse("ISTA VehicleOrder XML is missing '<order>' element.", VehicleOrderFormat.IstaXml);
            }

            XmlElement coding = null;
            foreach (XmlNode child in order.ChildNodes) {
                XmlElement elem = child as XmlElement;
                if (elem == null) continue;
                if (!String.IsNullOrEmpty(elem.NamespaceURI) || !String.Equals(elem.LocalName, "coding", StringComparison.Ordinal)) {
                    return FailParse("ISTA VehicleOrder XML contains unexpected or namespaced element under '<order>'.", VehicleOrderFormat.IstaXml);
                }
                if (coding != null) {
                    return FailParse("ISTA VehicleOrder XML '<order>' cannot contain multiple '<coding>' elements.", VehicleOrderFormat.IstaXml);
                }
                coding = elem;
            }
            if (coding == null) {
                return FailParse("ISTA VehicleOrder XML is missing '<coding>' element.", VehicleOrderFormat.IstaXml);
            }

            VehicleOrderData data = new VehicleOrderData();
            data.SourceFormat = VehicleOrderFormat.IstaXml;
            data.FaVersion = 3;

            string vinLong = GetAttributeNoNs(coding, "vinLong");
            if (String.IsNullOrWhiteSpace(vinLong)) {
                return FailParse("ISTA VehicleOrder XML '<coding>' is missing required 'vinLong' attribute.", VehicleOrderFormat.IstaXml);
            }
            data.Vin17 = NormalizeCode(vinLong);

            string checkDigit = GetAttributeNoNs(coding, "checkDigit");
            if (checkDigit == null) {
                return FailParse("ISTA VehicleOrder XML '<coding>' is missing required 'checkDigit' attribute.", VehicleOrderFormat.IstaXml);
            }
            data.CheckDigit = checkDigit.Trim();

            string location = GetAttributeNoNs(coding, "location");
            if (location == null) {
                return FailParse("ISTA VehicleOrder XML '<coding>' is missing required 'location' attribute.", VehicleOrderFormat.IstaXml);
            }
            data.Location = location.Trim();

            string timeAttr = GetAttributeNoNs(coding, "time");
            if (String.IsNullOrWhiteSpace(timeAttr)) {
                return FailParse("ISTA VehicleOrder XML '<coding>' is missing required 'time' attribute.", VehicleOrderFormat.IstaXml);
            }
            try {
                DateTime parsedTime = XmlConvert.ToDateTime(timeAttr.Trim(), XmlDateTimeSerializationMode.Utc);
                data.TimestampUtc = parsedTime;
            }
            catch (Exception) {
                return FailParse("ISTA VehicleOrder XML '<coding>' has invalid 'time' xs:dateTime attribute: '" + timeAttr + "'.", VehicleOrderFormat.IstaXml);
            }

            XmlElement checksumElem = null;
            XmlElement modelElem = null;
            XmlElement paintElem = null;
            XmlElement upholsteryElem = null;
            XmlElement categoryElem = null;
            XmlElement controlElem = null;
            XmlElement optionsElem = null;
            XmlElement eWordsElem = null;
            XmlElement hoWordsElem = null;

            int lastOrderIndex = -1;
            foreach (XmlNode child in coding.ChildNodes) {
                XmlElement elem = child as XmlElement;
                if (elem == null) continue;
                if (!String.IsNullOrEmpty(elem.NamespaceURI)) {
                    return FailParse("ISTA VehicleOrder XML element '<" + elem.LocalName + ">' must use the empty namespace.", VehicleOrderFormat.IstaXml);
                }
                int seqIndex = GetIstaCodingChildOrder(elem.LocalName);
                if (seqIndex < 0) {
                    return FailParse("ISTA VehicleOrder XML contains unexpected element '<" + elem.LocalName + ">' under '<coding>'.", VehicleOrderFormat.IstaXml);
                }
                if (seqIndex <= lastOrderIndex) {
                    return FailParse("ISTA VehicleOrder XML element '<" + elem.LocalName + ">' is duplicate or out of XSD sequence order.", VehicleOrderFormat.IstaXml);
                }
                lastOrderIndex = seqIndex;
                switch (seqIndex) {
                    case 0: checksumElem = elem; break;
                    case 1: modelElem = elem; break;
                    case 2: paintElem = elem; break;
                    case 3: upholsteryElem = elem; break;
                    case 4: categoryElem = elem; break;
                    case 5: controlElem = elem; break;
                    case 6: optionsElem = elem; break;
                    case 7: eWordsElem = elem; break;
                    case 8: hoWordsElem = elem; break;
                }
            }

            if (checksumElem == null) {
                return FailParse("ISTA VehicleOrder XML is missing required '<checksum>' element.", VehicleOrderFormat.IstaXml);
            }
            data.Checksum = checksumElem.InnerText == null ? String.Empty : checksumElem.InnerText.Trim();

            if (modelElem == null) {
                return FailParse("ISTA VehicleOrder XML is missing required '<model>' element.", VehicleOrderFormat.IstaXml);
            }
            data.Series = NormalizeCode(modelElem.InnerText);
            data.TypeKey = NormalizeCode(GetAttributeNoNs(modelElem, "type"));
            data.Zeitkriterium = NormalizeCode(GetAttributeNoNs(modelElem, "buildVersion"));

            if (paintElem == null) {
                return FailParse("ISTA VehicleOrder XML is missing required '<paintCode>' element.", VehicleOrderFormat.IstaXml);
            }
            data.PaintCode = NormalizeCode(paintElem.InnerText);

            if (upholsteryElem == null) {
                return FailParse("ISTA VehicleOrder XML is missing required '<upholstery>' element.", VehicleOrderFormat.IstaXml);
            }
            data.UpholsteryCode = NormalizeCode(upholsteryElem.InnerText);

            if (categoryElem != null) {
                data.VehicleCategory = categoryElem.InnerText == null ? String.Empty : categoryElem.InnerText.Trim();
            }
            if (controlElem != null) {
                data.ControlClass = controlElem.InnerText == null ? String.Empty : controlElem.InnerText.Trim();
            }

            if (optionsElem == null) {
                return FailParse("ISTA VehicleOrder XML is missing required '<options>' element.", VehicleOrderFormat.IstaXml);
            }
            foreach (XmlNode child in optionsElem.ChildNodes) {
                XmlElement elem = child as XmlElement;
                if (elem == null) continue;
                if (!String.IsNullOrEmpty(elem.NamespaceURI) || !String.Equals(elem.LocalName, "option", StringComparison.Ordinal)) {
                    return FailParse("ISTA VehicleOrder XML '<options>' contains unexpected or namespaced child element.", VehicleOrderFormat.IstaXml);
                }
                string optCode = NormalizeCode(elem.InnerText);
                if (optCode.Length != 3 || !IsValidOptionCode(optCode)) {
                    return FailParse("ISTA VehicleOrder XML '<option>' must be exactly 3 uppercase alphanumeric characters: '" + optCode + "'.", VehicleOrderFormat.IstaXml);
                }
                data.SaCodes.Add(optCode);
            }
            if (data.SaCodes.Count == 0) {
                return FailParse("ISTA VehicleOrder XML '<options>' must contain at least one '<option>' element.", VehicleOrderFormat.IstaXml);
            }

            if (eWordsElem != null) {
                foreach (XmlNode child in eWordsElem.ChildNodes) {
                    XmlElement elem = child as XmlElement;
                    if (elem == null) continue;
                    if (!String.IsNullOrEmpty(elem.NamespaceURI) || !String.Equals(elem.LocalName, "eWord", StringComparison.Ordinal)) {
                        return FailParse("ISTA VehicleOrder XML '<eWords>' contains unexpected or namespaced child element.", VehicleOrderFormat.IstaXml);
                    }
                    string eWord = NormalizeCode(elem.InnerText);
                    if (eWord.Length != 4 || !IsValidOptionCode(eWord)) {
                        return FailParse("ISTA VehicleOrder XML '<eWord>' must be exactly 4 uppercase alphanumeric characters: '" + eWord + "'.", VehicleOrderFormat.IstaXml);
                    }
                    data.EWords.Add(eWord);
                }
            }

            if (hoWordsElem != null) {
                foreach (XmlNode child in hoWordsElem.ChildNodes) {
                    XmlElement elem = child as XmlElement;
                    if (elem == null) continue;
                    if (!String.IsNullOrEmpty(elem.NamespaceURI) || !String.Equals(elem.LocalName, "hoWord", StringComparison.Ordinal)) {
                        return FailParse("ISTA VehicleOrder XML '<hoWords>' contains unexpected or namespaced child element.", VehicleOrderFormat.IstaXml);
                    }
                    string hoWord = NormalizeCode(elem.InnerText);
                    if (hoWord.Length != 4 || !IsValidOptionCode(hoWord)) {
                        return FailParse("ISTA VehicleOrder XML '<hoWord>' must be exactly 4 uppercase alphanumeric characters: '" + hoWord + "'.", VehicleOrderFormat.IstaXml);
                    }
                    data.HoWords.Add(hoWord);
                }
            }

            return FinalizeParsedData(data, VehicleOrderFormat.IstaXml);
        }

        private static int GetIstaCodingChildOrder(string localName)
        {
            if (String.Equals(localName, "checksum", StringComparison.Ordinal)) return 0;
            if (String.Equals(localName, "model", StringComparison.Ordinal)) return 1;
            if (String.Equals(localName, "paintCode", StringComparison.Ordinal)) return 2;
            if (String.Equals(localName, "upholstery", StringComparison.Ordinal)) return 3;
            if (String.Equals(localName, "vehicleCategory", StringComparison.Ordinal)) return 4;
            if (String.Equals(localName, "controlClass", StringComparison.Ordinal)) return 5;
            if (String.Equals(localName, "options", StringComparison.Ordinal)) return 6;
            if (String.Equals(localName, "eWords", StringComparison.Ordinal)) return 7;
            if (String.Equals(localName, "hoWords", StringComparison.Ordinal)) return 8;
            return -1;
        }

        private static string GetAttributeNoNs(XmlElement elem, string name)
        {
            if (elem == null || !elem.HasAttributes) return null;
            for (int i = 0; i < elem.Attributes.Count; i++) {
                XmlAttribute attr = elem.Attributes[i];
                if (String.IsNullOrEmpty(attr.NamespaceURI) && String.Equals(attr.LocalName, name, StringComparison.Ordinal)) {
                    return attr.Value;
                }
            }
            return null;
        }

        private static VehicleOrderParseResult ParseCompactFaString(string raw)
        {
            for (int i = 0; i < raw.Length; i++) {
                char c = raw[i];
                if (Char.IsWhiteSpace(c) || c < 0x20) {
                    return FailParse("Compact FA string cannot contain whitespace or control characters.", VehicleOrderFormat.Unknown);
                }
            }

            int firstDelim = raw.IndexOfAny(CompactDelimiters);
            if (firstDelim <= 0) {
                return FailParse("Unrecognized format. Expected E-Sys XML, ISTA VehicleOrder XML, or compact FA string.", VehicleOrderFormat.Unknown);
            }

            string seriesRaw = raw.Substring(0, firstDelim);
            if (seriesRaw.EndsWith("_", StringComparison.Ordinal)) {
                seriesRaw = seriesRaw.Substring(0, seriesRaw.Length - 1);
            }

            VehicleOrderData data = new VehicleOrderData();
            data.SourceFormat = VehicleOrderFormat.CompactFaString;
            data.Series = NormalizeCode(seriesRaw);

            bool hasTime = false;
            bool hasType = false;
            bool hasPaint = false;
            bool hasUpholstery = false;
            bool hasCategory = false;
            bool hasControl = false;

            int pos = firstDelim;
            while (pos < raw.Length) {
                char marker = raw[pos];
                int nextDelim = raw.IndexOfAny(CompactDelimiters, pos + 1);
                int end = nextDelim < 0 ? raw.Length : nextDelim;
                string value = raw.Substring(pos + 1, end - pos - 1);
                if (value.Length == 0) {
                    return FailParse("Empty token after '" + marker + "' in compact FA string.", VehicleOrderFormat.CompactFaString);
                }

                switch (marker) {
                    case '#':
                        if (hasTime) return FailParse("Duplicate Zeitkriterium ('#') token in compact FA string.", VehicleOrderFormat.CompactFaString);
                        hasTime = true;
                        data.Zeitkriterium = NormalizeCode(value);
                        break;
                    case '*':
                        if (hasType) return FailParse("Duplicate TypeKey ('*') token in compact FA string.", VehicleOrderFormat.CompactFaString);
                        hasType = true;
                        data.TypeKey = NormalizeCode(value);
                        break;
                    case '%':
                        if (hasPaint) return FailParse("Duplicate PaintCode ('%') token in compact FA string.", VehicleOrderFormat.CompactFaString);
                        hasPaint = true;
                        data.PaintCode = NormalizeCode(value);
                        break;
                    case '&':
                        if (hasUpholstery) return FailParse("Duplicate UpholsteryCode ('&') token in compact FA string.", VehicleOrderFormat.CompactFaString);
                        hasUpholstery = true;
                        data.UpholsteryCode = NormalizeCode(value);
                        break;
                    case '$':
                        data.SaCodes.Add(NormalizeCode(value));
                        break;
                    case '-':
                        data.EWords.Add(NormalizeCode(value));
                        break;
                    case '+':
                        data.HoWords.Add(NormalizeCode(value));
                        break;
                    case '\u00A7':
                        if (hasCategory) return FailParse("Duplicate VehicleCategory ('\u00A7') token in compact FA string.", VehicleOrderFormat.CompactFaString);
                        hasCategory = true;
                        data.VehicleCategory = value;
                        break;
                    case '!':
                        if (hasControl) return FailParse("Duplicate ControlClass ('!') token in compact FA string.", VehicleOrderFormat.CompactFaString);
                        hasControl = true;
                        data.ControlClass = value;
                        break;
                    default:
                        return FailParse("Unexpected delimiter '" + marker + "' in compact FA string.", VehicleOrderFormat.CompactFaString);
                }

                pos = end;
            }

            return FinalizeParsedData(data, VehicleOrderFormat.CompactFaString);
        }

        private static VehicleOrderParseResult FinalizeParsedData(VehicleOrderData data, VehicleOrderFormat format)
        {
            VehicleOrderValidationResult rawCheck = Validate(data);
            if (!rawCheck.IsValid) {
                return FailParseErrors(rawCheck.Errors, format);
            }
            data.NormalizeAndSort();
            VehicleOrderParseResult ok = new VehicleOrderParseResult();
            ok.Ok = true;
            ok.Format = format;
            ok.Data = data;
            return ok;
        }

        private static bool LooksLikeCompactFaString(string trimmed)
        {
            if (trimmed.IndexOf('#') < 3) return false;
            if (trimmed.IndexOf('*') < 0 || trimmed.IndexOf('%') < 0 || trimmed.IndexOf('&') < 0) return false;
            for (int i = 0; i < trimmed.Length; i++) {
                if (Char.IsWhiteSpace(trimmed[i]) || trimmed[i] < 0x20) return false;
            }
            int firstDelim = trimmed.IndexOfAny(CompactDelimiters);
            if (firstDelim < 3 || firstDelim > 5) return false;
            string prefix = trimmed.Substring(0, firstDelim);
            if (prefix.EndsWith("_", StringComparison.Ordinal)) {
                prefix = prefix.Substring(0, prefix.Length - 1);
            }
            return IsValidSeries(NormalizeCode(prefix));
        }

        private static bool LooksLikeXmlBytes(byte[] bytes)
        {
            if (IsUtf16LeBom(bytes)) {
                int i = 2;
                while (i + 1 < bytes.Length) {
                    char ch = (char)(bytes[i] | (bytes[i + 1] << 8));
                    if (ch == ' ' || ch == '\t' || ch == '\r' || ch == '\n') {
                        i += 2;
                        continue;
                    }
                    return ch == '<';
                }
                return false;
            }
            if (IsUtf16BeBom(bytes)) {
                int i = 2;
                while (i + 1 < bytes.Length) {
                    char ch = (char)((bytes[i] << 8) | bytes[i + 1]);
                    if (ch == ' ' || ch == '\t' || ch == '\r' || ch == '\n') {
                        i += 2;
                        continue;
                    }
                    return ch == '<';
                }
                return false;
            }
            int idx = 0;
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) {
                idx = 3;
            }
            while (idx < bytes.Length && (bytes[idx] == 0x20 || bytes[idx] == 0x09 || bytes[idx] == 0x0D || bytes[idx] == 0x0A)) {
                idx++;
            }
            return idx < bytes.Length && bytes[idx] == (byte)'<';
        }

        private static bool IsUtf16LeBom(byte[] bytes)
        {
            if (bytes.Length < 2 || bytes[0] != 0xFF || bytes[1] != 0xFE) return false;
            if (bytes.Length >= 4 && bytes[2] == 0x00 && bytes[3] == 0x00) return false;
            return true;
        }

        private static bool IsUtf16BeBom(byte[] bytes)
        {
            return bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF;
        }

        private static string DecodeTextBytesStrict(byte[] bytes)
        {
            if (IsUtf16LeBom(bytes)) {
                UnicodeEncoding strictLe = new UnicodeEncoding(false, false, true);
                return strictLe.GetString(bytes, 2, bytes.Length - 2);
            }
            if (IsUtf16BeBom(bytes)) {
                UnicodeEncoding strictBe = new UnicodeEncoding(true, false, true);
                return strictBe.GetString(bytes, 2, bytes.Length - 2);
            }
            byte[] clean = StripUtf8BomBytes(bytes);
            UTF8Encoding strictUtf8 = new UTF8Encoding(false, true);
            return strictUtf8.GetString(clean);
        }

        private static void CollectEsysVinCandidates(XmlElement root, List<string> candidates)
        {
            AddIfNotEmpty(GetAttributeByLocalName(root, "vinLong"), candidates);
            AddIfNotEmpty(GetAttributeByLocalName(root, "vin"), candidates);
            XmlElement idElem = FindFirstDescendantByLocalName(root, "id");
            if (idElem != null) {
                AddIfNotEmpty(GetAttributeByLocalName(idElem, "vinLong"), candidates);
                AddIfNotEmpty(GetAttributeByLocalName(idElem, "vin"), candidates);
            }
            XmlElement headerElem = FindFirstDescendantByLocalName(root, "header");
            if (headerElem != null) {
                AddIfNotEmpty(GetAttributeByLocalName(headerElem, "vinLong"), candidates);
                AddIfNotEmpty(GetAttributeByLocalName(headerElem, "vin"), candidates);
                XmlElement vinLongChild = FindFirstDirectChildByLocalName(headerElem, "vinLong");
                if (vinLongChild != null) AddIfNotEmpty(vinLongChild.InnerText, candidates);
                XmlElement vinChild = FindFirstDirectChildByLocalName(headerElem, "vin");
                if (vinChild != null) AddIfNotEmpty(vinChild.InnerText, candidates);
            }
            XmlElement faElem = String.Equals(root.LocalName, "fa", StringComparison.Ordinal)
                ? root
                : FindFirstDescendantByLocalName(root, "fa");
            if (faElem != null) {
                AddIfNotEmpty(GetAttributeByLocalName(faElem, "vinLong"), candidates);
                AddIfNotEmpty(GetAttributeByLocalName(faElem, "vin"), candidates);
            }
            XmlElement stdElem = FindFirstDescendantByLocalName(root, "standardFA");
            if (stdElem != null) {
                AddIfNotEmpty(GetAttributeByLocalName(stdElem, "vinLong"), candidates);
                AddIfNotEmpty(GetAttributeByLocalName(stdElem, "vin"), candidates);
            }
        }

        private static void AddIfNotEmpty(string value, List<string> target)
        {
            if (!String.IsNullOrWhiteSpace(value)) {
                target.Add(value.Trim());
            }
        }

        private static void AppendXmlCodes(string rawText, List<string> target)
        {
            if (String.IsNullOrWhiteSpace(rawText)) return;
            string[] tokens = rawText.Split(TokenSplitChars, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < tokens.Length; i++) {
                target.Add(NormalizeCode(tokens[i]));
            }
        }

        private static XmlElement FindFirstDirectChildByLocalName(XmlElement parent, string localName)
        {
            foreach (XmlNode node in parent.ChildNodes) {
                XmlElement elem = node as XmlElement;
                if (elem != null && String.Equals(elem.LocalName, localName, StringComparison.Ordinal)) {
                    return elem;
                }
            }
            return null;
        }

        private static XmlElement FindFirstDescendantByLocalName(XmlElement root, string localName)
        {
            foreach (XmlNode node in root.ChildNodes) {
                XmlElement elem = node as XmlElement;
                if (elem == null) continue;
                if (String.Equals(elem.LocalName, localName, StringComparison.Ordinal)) {
                    return elem;
                }
                XmlElement nested = FindFirstDescendantByLocalName(elem, localName);
                if (nested != null) return nested;
            }
            return null;
        }

        private static string GetAttributeByLocalName(XmlElement elem, string localName)
        {
            if (elem == null || !elem.HasAttributes) return null;
            for (int i = 0; i < elem.Attributes.Count; i++) {
                XmlAttribute attr = elem.Attributes[i];
                if (String.Equals(attr.LocalName, localName, StringComparison.Ordinal)) {
                    return attr.Value;
                }
            }
            return null;
        }

        private static void CompareHeader(VehicleOrderDiff diff, string field, string before, string after)
        {
            string b = before ?? String.Empty;
            string a = after ?? String.Empty;
            if (!String.Equals(b, a, StringComparison.Ordinal)) {
                diff.HeaderChanges.Add(new VehicleOrderHeaderChange(field, b, a));
            }
        }

        private static void ComputeListDiff(IList<string> before, IList<string> after, IList<string> added, IList<string> removed)
        {
            HashSet<string> beforeSet = new HashSet<string>(before, StringComparer.Ordinal);
            HashSet<string> afterSet = new HashSet<string>(after, StringComparer.Ordinal);
            List<string> addedList = new List<string>();
            List<string> removedList = new List<string>();
            foreach (string item in afterSet) {
                if (!beforeSet.Contains(item)) addedList.Add(item);
            }
            foreach (string item in beforeSet) {
                if (!afterSet.Contains(item)) removedList.Add(item);
            }
            addedList.Sort(StringComparer.Ordinal);
            removedList.Sort(StringComparer.Ordinal);
            for (int i = 0; i < addedList.Count; i++) added.Add(addedList[i]);
            for (int i = 0; i < removedList.Count; i++) removed.Add(removedList[i]);
        }

        private static void RejectBlankListEntries(VehicleOrderData data)
        {
            RejectBlankEntriesIn(data.SaCodes, "SA");
            RejectBlankEntriesIn(data.EWords, "E-Word");
            RejectBlankEntriesIn(data.HoWords, "HO-Word");
        }

        private static void RejectBlankEntriesIn(IList<string> list, string label)
        {
            if (list == null) return;
            for (int i = 0; i < list.Count; i++) {
                if (String.IsNullOrWhiteSpace(list[i])) {
                    throw new InvalidOperationException("VehicleOrderData contains an empty " + label + " code.");
                }
            }
        }

        private static void ValidateCompactSafeMeta(string value, string fieldName, IList<string> errors)
        {
            if (String.IsNullOrEmpty(value)) return;
            ValidateOptionalMeta(value, fieldName, errors);
            for (int i = 0; i < value.Length; i++) {
                char c = value[i];
                if (Char.IsWhiteSpace(c) || Array.IndexOf(CompactDelimiters, c) >= 0) {
                    errors.Add(fieldName + " contains unsupported whitespace or FA delimiter character.");
                    return;
                }
            }
        }

        private static void ValidateOptionalMeta(string value, string fieldName, IList<string> errors)
        {
            if (String.IsNullOrEmpty(value)) return;
            if (value.Length > MaxMetaFieldLength) {
                errors.Add(fieldName + " exceeds maximum length (" + MaxMetaFieldLength.ToString(CultureInfo.InvariantCulture) + ").");
                return;
            }
            for (int i = 0; i < value.Length; i++) {
                if (value[i] < 0x20) {
                    errors.Add(fieldName + " contains invalid control character.");
                    return;
                }
            }
        }

        private static void ValidateCodeCollection(IList<string> codes, string label, IList<string> errors)
        {
            if (codes == null) return;
            for (int i = 0; i < codes.Count; i++) {
                string code = codes[i];
                if (!IsValidOptionCode(code)) {
                    errors.Add("Invalid " + label + " code: '" + (code ?? String.Empty) + "'.");
                }
            }
        }

        private static bool IsFixedUpperAlnum(string value, int length)
        {
            if (value == null || value.Length != length) return false;
            for (int i = 0; i < length; i++) {
                if (!IsAsciiUpperAlnum(value[i])) return false;
            }
            return true;
        }

        private static bool IsAsciiUpperAlnum(char c)
        {
            return (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
        }

        private static string StripLeadingBom(string text)
        {
            if (String.IsNullOrEmpty(text)) return String.Empty;
            return text[0] == '\ufeff' ? text.Substring(1) : text;
        }

        private static byte[] StripUtf8BomBytes(byte[] bytes)
        {
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) {
                byte[] clean = new byte[bytes.Length - 3];
                Buffer.BlockCopy(bytes, 3, clean, 0, clean.Length);
                return clean;
            }
            return bytes;
        }

        private static bool TryValidateLocalFilePath(string rawPath, out string fullPath, out string error)
        {
            fullPath = null;
            error = null;
            for (int i = 0; i < rawPath.Length; i++) {
                if (rawPath[i] < 0x20) {
                    error = "File path contains invalid control character.";
                    return false;
                }
            }
            if (rawPath.StartsWith("\\\\", StringComparison.Ordinal) ||
                rawPath.StartsWith("//", StringComparison.Ordinal)) {
                error = "UNC, network, and device paths are not allowed.";
                return false;
            }
            string[] rawParts = rawPath.Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < rawParts.Length; i++) {
                if (String.Equals(rawParts[i], "..", StringComparison.Ordinal)) {
                    error = "Path traversal segments ('..') are not allowed.";
                    return false;
                }
            }
            try {
                fullPath = Path.GetFullPath(rawPath);
            }
            catch (Exception ex) {
                error = "Invalid file path: " + ex.Message;
                return false;
            }
            if (fullPath.StartsWith("\\\\", StringComparison.Ordinal)) {
                error = "UNC and network paths are not allowed.";
                return false;
            }
            try {
                string root = Path.GetPathRoot(fullPath);
                if (String.IsNullOrEmpty(root) || root.StartsWith("\\\\", StringComparison.Ordinal)) {
                    error = "Network or unrooted paths are not allowed.";
                    return false;
                }
                DriveInfo drive = new DriveInfo(root);
                if (drive.DriveType == DriveType.Network) {
                    error = "Network drives are not allowed.";
                    return false;
                }
            }
            catch (Exception ex) {
                error = "Invalid drive or path root: " + ex.Message;
                return false;
            }
            return true;
        }

        private static void EnsureNoReparseAncestors(string fullPath)
        {
            string root = Path.GetPathRoot(fullPath);
            string current = fullPath;
            while (!String.IsNullOrEmpty(current) && !String.Equals(current, root, StringComparison.OrdinalIgnoreCase)) {
                FileAttributes attrs = File.GetAttributes(current);
                if ((attrs & FileAttributes.ReparsePoint) != 0) {
                    throw new IOException("Reparse points and symbolic links are not allowed: " + current);
                }
                current = Path.GetDirectoryName(current);
            }
        }

        private static bool TryReadBoundedStream(Stream stream, int maxBytes, out byte[] data)
        {
            data = null;
            using (MemoryStream ms = new MemoryStream()) {
                byte[] buffer = new byte[8192];
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0) {
                    if (ms.Length + read > maxBytes) {
                        return false;
                    }
                    ms.Write(buffer, 0, read);
                }
                data = ms.ToArray();
                return true;
            }
        }

        private static VehicleOrderParseResult FailParse(string message)
        {
            return FailParse(message, VehicleOrderFormat.Unknown);
        }

        private static VehicleOrderParseResult FailParse(string message, VehicleOrderFormat format)
        {
            VehicleOrderParseResult res = new VehicleOrderParseResult();
            res.Ok = false;
            res.Format = format;
            res.Error = message ?? String.Empty;
            if (!String.IsNullOrEmpty(res.Error)) {
                res.Errors.Add(res.Error);
            }
            return res;
        }

        private static VehicleOrderParseResult FailParseErrors(IList<string> errors, VehicleOrderFormat format)
        {
            VehicleOrderParseResult res = new VehicleOrderParseResult();
            res.Ok = false;
            res.Format = format;
            if (errors != null) {
                for (int i = 0; i < errors.Count; i++) {
                    if (!String.IsNullOrEmpty(errors[i])) {
                        res.Errors.Add(errors[i]);
                    }
                }
            }
            res.Error = res.Errors.Count > 0 ? String.Join(" ", res.Errors) : "Validation failed.";
            return res;
        }
    }
}
