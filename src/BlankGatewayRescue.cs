using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace Bridge.IstaManualAuth
{
    public sealed class BlankRescueProfile
    {
        public const string SchemaId = "ista-blank-rescue/1";
        public const int MaxProfileBytes = 2 * 1024 * 1024;
        public const int MaxEcuAddresses = 128;
        public const int MaxSvksPerEcu = 64;

        private static readonly Regex SeriesRegex = new Regex("^[A-Z][A-Z0-9]{2,3}$", RegexOptions.Compiled);
        private static readonly Regex TypeKeyRegex = new Regex("^[A-Z0-9]{4}$", RegexOptions.Compiled);
        private static readonly Regex ILevelRegex = new Regex("^[A-Z][A-Z0-9]{2,3}-\\d{2}-(0[1-9]|1[0-2])-\\d{3}$", RegexOptions.Compiled);
        private static readonly Regex SgbmIdRegex = new Regex("^[A-Z0-9]{4}-[0-9A-F]{8}-[0-9]{3}[._][0-9]{3}[._][0-9]{3}$", RegexOptions.Compiled);
        private static readonly Regex VariantRegex = new Regex("^[A-Za-z0-9_.-]{1,64}$", RegexOptions.Compiled);

        public string Schema { get; set; }
        public string Vin17 { get; set; }
        public string Series { get; set; }
        public string TypeKey { get; set; }
        public string BuildILevel { get; set; }
        public string TargetILevel { get; set; }
        public IList<int> EcuAddresses { get; private set; }
        public IDictionary<int, string> EcuVariants { get; private set; }
        public IDictionary<int, IList<string>> EcuSvkMap { get; private set; }
        public string FaXml { get; set; }
        public string SvtXml { get; set; }

        public BlankRescueProfile()
        {
            Schema = SchemaId;
            Vin17 = String.Empty;
            Series = String.Empty;
            TypeKey = String.Empty;
            BuildILevel = String.Empty;
            TargetILevel = String.Empty;
            EcuAddresses = new List<int>();
            EcuVariants = new Dictionary<int, string>();
            EcuSvkMap = new Dictionary<int, IList<string>>();
            FaXml = String.Empty;
            SvtXml = String.Empty;
        }

        public static bool IsValidVin17(string vin)
        {
            if (String.IsNullOrEmpty(vin) || vin.Length != 17) return false;
            for (int i = 0; i < 17; i++) {
                char c = vin[i];
                bool isDigit = c >= '0' && c <= '9';
                bool isUpper = c >= 'A' && c <= 'Z';
                if (!isDigit && !isUpper) return false;
                if (c == 'I' || c == 'O' || c == 'Q') return false;
            }
            return true;
        }

        public static bool IsValidSeries(string series)
        {
            return !String.IsNullOrEmpty(series) && SeriesRegex.IsMatch(series);
        }

        public static bool IsValidTypeKey(string typeKey)
        {
            return !String.IsNullOrEmpty(typeKey) && TypeKeyRegex.IsMatch(typeKey);
        }

        public static bool IsValidILevel(string ilevel)
        {
            return !String.IsNullOrEmpty(ilevel) && ILevelRegex.IsMatch(ilevel);
        }

        public static bool IsValidSgbmId(string sgbmId)
        {
            return !String.IsNullOrEmpty(sgbmId) && SgbmIdRegex.IsMatch(sgbmId);
        }

        public static bool TryParseDiagAddress(string raw, out int address)
        {
            address = -1;
            if (String.IsNullOrWhiteSpace(raw)) return false;
            string trimmed = raw.Trim();
            if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) {
                trimmed = trimmed.Substring(2);
            }
            if (trimmed.Length == 0 || trimmed.Length > 2) return false;
            int parsed;
            if (!Int32.TryParse(trimmed, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out parsed)) {
                return false;
            }
            if (parsed < 0 || parsed > 0xFF) return false;
            address = parsed;
            return true;
        }

        public static string FormatDiagAddressHex(int address)
        {
            if (address < 0 || address > 0xFF) {
                throw new ArgumentOutOfRangeException("address");
            }
            return "0x" + address.ToString("X2", CultureInfo.InvariantCulture);
        }

        public static BlankRescueProfile Parse(string jsonText)
        {
            BlankRescueProfile profile;
            string errCode;
            string errMsg;
            if (!TryParse(jsonText, out profile, out errCode, out errMsg)) {
                throw new InvalidOperationException(String.IsNullOrEmpty(errMsg) ? errCode : errMsg);
            }
            return profile;
        }

        public static bool TryParse(string jsonText, out BlankRescueProfile profile, out string errorCode, out string errorMessage)
        {
            profile = null;
            errorCode = String.Empty;
            errorMessage = String.Empty;
            if (String.IsNullOrWhiteSpace(jsonText)) {
                errorCode = "ErrRescueEmpty";
                errorMessage = "Blank rescue profile is empty.";
                return false;
            }
            if (Encoding.UTF8.GetByteCount(jsonText) > MaxProfileBytes) {
                errorCode = "ErrRescueTooLarge";
                errorMessage = "Blank rescue profile exceeds maximum size (2 MB).";
                return false;
            }
            JsonObject root;
            try {
                root = StrictJson.ParseObject(jsonText);
            }
            catch (JsonFormatException ex) {
                errorCode = "ErrRescueJsonInvalid";
                errorMessage = "Invalid rescue profile JSON: " + ex.Message;
                return false;
            }
            catch (Exception ex) {
                errorCode = "ErrRescueJsonInvalid";
                errorMessage = "Failed to parse rescue profile JSON: " + ex.Message;
                return false;
            }
            return TryParseObject(root, out profile, out errorCode, out errorMessage);
        }

        internal static bool TryParseObject(JsonObject root, out BlankRescueProfile profile, out string errorCode, out string errorMessage)
        {
            profile = null;
            errorCode = String.Empty;
            errorMessage = String.Empty;
            if (root == null) {
                errorCode = "ErrRescueJsonInvalid";
                errorMessage = "Blank rescue profile root must be a JSON object.";
                return false;
            }

            string schema = ReadStringProp(root, "schema");
            if (!String.Equals(schema, SchemaId, StringComparison.Ordinal)) {
                errorCode = "ErrRescueSchema";
                errorMessage = "Unsupported rescue profile schema; expected '" + SchemaId + "'.";
                return false;
            }

            string vinRaw = ReadStringProp(root, "vin17");
            string vin = vinRaw == null ? String.Empty : vinRaw.Trim().ToUpperInvariant();
            if (!IsValidVin17(vin)) {
                errorCode = "ErrRescueVinInvalid";
                errorMessage = "Blank rescue profile requires a valid 17-character ISO 3779 VIN.";
                return false;
            }

            string seriesRaw = ReadStringProp(root, "series");
            string baureiheRaw = ReadStringProp(root, "baureihe");
            string series = seriesRaw == null ? String.Empty : seriesRaw.Trim().ToUpperInvariant();
            string baureihe = baureiheRaw == null ? String.Empty : baureiheRaw.Trim().ToUpperInvariant();
            if (!String.IsNullOrEmpty(series) && !String.IsNullOrEmpty(baureihe) &&
                !String.Equals(series, baureihe, StringComparison.Ordinal)) {
                errorCode = "ErrRescueSeriesInvalid";
                errorMessage = "Blank rescue profile has conflicting series and baureihe values.";
                return false;
            }
            string resolvedSeries = !String.IsNullOrEmpty(series) ? series : baureihe;
            if (!IsValidSeries(resolvedSeries)) {
                errorCode = "ErrRescueSeriesInvalid";
                errorMessage = "Blank rescue profile requires a valid series/baureihe (3-4 uppercase alphanumeric characters).";
                return false;
            }

            string typeKeyRaw = ReadStringProp(root, "typeKey");
            string typeKey = typeKeyRaw == null ? String.Empty : typeKeyRaw.Trim().ToUpperInvariant();
            if (!IsValidTypeKey(typeKey)) {
                errorCode = "ErrRescueTypeKeyInvalid";
                errorMessage = "Blank rescue profile requires a valid 4-character typeKey.";
                return false;
            }

            string buildRaw = ReadStringProp(root, "buildILevel");
            string buildILevel = buildRaw == null ? String.Empty : buildRaw.Trim().ToUpperInvariant();
            if (!IsValidILevel(buildILevel)) {
                errorCode = "ErrRescueILevelInvalid";
                errorMessage = "Blank rescue profile requires a valid buildILevel (e.g. S18A-20-07-500).";
                return false;
            }

            string targetRaw = ReadStringProp(root, "targetILevel");
            string targetILevel = targetRaw == null ? String.Empty : targetRaw.Trim().ToUpperInvariant();
            if (!String.IsNullOrEmpty(targetILevel) && !IsValidILevel(targetILevel)) {
                errorCode = "ErrRescueTargetILevelInvalid";
                errorMessage = "Blank rescue profile targetILevel has invalid format.";
                return false;
            }

            BlankRescueProfile parsed = new BlankRescueProfile {
                Schema = SchemaId,
                Vin17 = vin,
                Series = resolvedSeries,
                TypeKey = typeKey,
                BuildILevel = buildILevel,
                TargetILevel = targetILevel
            };

            JsonNode ecuAddrNode = root["ecuAddresses"];
            if (ecuAddrNode != null && ecuAddrNode.Kind != JsonKind.Null) {
                JsonArray arr = ecuAddrNode as JsonArray;
                if (arr == null) {
                    errorCode = "ErrRescueEcuListInvalid";
                    errorMessage = "ecuAddresses must be a JSON array.";
                    return false;
                }
                if (arr.Count > MaxEcuAddresses) {
                    errorCode = "ErrRescueEcuListInvalid";
                    errorMessage = "ecuAddresses exceeds maximum allowed count.";
                    return false;
                }
                HashSet<int> seenAddr = new HashSet<int>();
                List<int> addrList = new List<int>();
                for (int i = 0; i < arr.Count; i++) {
                    int addr;
                    if (!TryReadDiagAddressNode(arr[i], out addr)) {
                        errorCode = "ErrRescueEcuListInvalid";
                        errorMessage = "Invalid ECU diagnostic address in ecuAddresses.";
                        return false;
                    }
                    if (seenAddr.Add(addr)) {
                        addrList.Add(addr);
                    }
                }
                addrList.Sort();
                for (int i = 0; i < addrList.Count; i++) {
                    parsed.EcuAddresses.Add(addrList[i]);
                }
            }

            JsonNode variantsNode = root["ecuVariants"];
            if (variantsNode != null && variantsNode.Kind != JsonKind.Null) {
                JsonObject variantsObj = variantsNode as JsonObject;
                if (variantsObj == null) {
                    errorCode = "ErrRescueEcuListInvalid";
                    errorMessage = "ecuVariants must be a JSON object.";
                    return false;
                }
                int variantCount = 0;
                foreach (JsonPropertyEntry prop in variantsObj.Properties()) {
                    variantCount++;
                    if (variantCount > MaxEcuAddresses) {
                        errorCode = "ErrRescueEcuListInvalid";
                        errorMessage = "ecuVariants exceeds maximum allowed count.";
                        return false;
                    }
                    int addr;
                    if (!TryParseDiagAddress(prop.Name, out addr)) {
                        errorCode = "ErrRescueEcuListInvalid";
                        errorMessage = "Invalid ECU diagnostic address key in ecuVariants.";
                        return false;
                    }
                    if (prop.Value == null || prop.Value.Kind != JsonKind.String) {
                        errorCode = "ErrRescueEcuListInvalid";
                        errorMessage = "ecuVariants values must be strings.";
                        return false;
                    }
                    string variant = (prop.Value.AsString() ?? String.Empty).Trim();
                    if (!VariantRegex.IsMatch(variant)) {
                        errorCode = "ErrRescueEcuListInvalid";
                        errorMessage = "Invalid ECU variant identifier in ecuVariants.";
                        return false;
                    }
                    parsed.EcuVariants[addr] = variant;
                }
            }

            JsonNode svkNode = root["ecuSvkMap"];
            if (svkNode != null && svkNode.Kind != JsonKind.Null) {
                JsonObject svkObj = svkNode as JsonObject;
                if (svkObj == null) {
                    errorCode = "ErrRescueSvkInvalid";
                    errorMessage = "ecuSvkMap must be a JSON object.";
                    return false;
                }
                int mapCount = 0;
                foreach (JsonPropertyEntry prop in svkObj.Properties()) {
                    mapCount++;
                    if (mapCount > MaxEcuAddresses) {
                        errorCode = "ErrRescueSvkInvalid";
                        errorMessage = "ecuSvkMap exceeds maximum allowed ECU count.";
                        return false;
                    }
                    int addr;
                    if (!TryParseDiagAddress(prop.Name, out addr)) {
                        errorCode = "ErrRescueSvkInvalid";
                        errorMessage = "Invalid ECU diagnostic address key in ecuSvkMap.";
                        return false;
                    }
                    JsonArray svkArr = prop.Value as JsonArray;
                    if (svkArr == null || svkArr.Count == 0 || svkArr.Count > MaxSvksPerEcu) {
                        errorCode = "ErrRescueSvkInvalid";
                        errorMessage = "Each ecuSvkMap entry must be a non-empty SGBMID array.";
                        return false;
                    }
                    List<string> sgbmList = new List<string>(svkArr.Count);
                    HashSet<string> seenSgbm = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < svkArr.Count; i++) {
                        if (svkArr[i] == null || svkArr[i].Kind != JsonKind.String) {
                            errorCode = "ErrRescueSvkInvalid";
                            errorMessage = "SGBMID entries in ecuSvkMap must be strings.";
                            return false;
                        }
                        string sgbm = NormalizeSgbmId(svkArr[i].AsString());
                        if (!IsValidSgbmId(sgbm)) {
                            errorCode = "ErrRescueSvkInvalid";
                            errorMessage = "Invalid SGBMID format in ecuSvkMap: " + (svkArr[i].AsString() ?? String.Empty);
                            return false;
                        }
                        if (seenSgbm.Add(sgbm)) {
                            sgbmList.Add(sgbm);
                        }
                    }
                    parsed.EcuSvkMap[addr] = sgbmList;
                }
            }

            JsonNode faNode = root["faXml"];
            if (faNode != null && faNode.Kind != JsonKind.Null) {
                if (faNode.Kind != JsonKind.String) {
                    errorCode = "ErrRescueFaXmlInvalid";
                    errorMessage = "faXml must be a string.";
                    return false;
                }
                string faXml = faNode.AsString();
                if (!String.IsNullOrWhiteSpace(faXml)) {
                    OfflineVehicleOrderData voData;
                    string voErrCode;
                    string voErrMsg;
                    if (!OfflineVehicleOrderParser.TryParseXml(faXml, out voData, out voErrCode, out voErrMsg)) {
                        errorCode = "ErrRescueFaXmlInvalid";
                        errorMessage = "Embedded faXml is invalid: " + voErrMsg;
                        return false;
                    }
                    if (!String.IsNullOrEmpty(voData.Vin17) &&
                        !String.Equals(voData.Vin17, vin, StringComparison.OrdinalIgnoreCase)) {
                        errorCode = "ErrPkgVinMismatch";
                        errorMessage = "Embedded faXml VIN does not match profile vin17.";
                        return false;
                    }
                    parsed.FaXml = faXml;
                }
            }

            JsonNode svtNode = root["svtXml"];
            if (svtNode != null && svtNode.Kind != JsonKind.Null) {
                if (svtNode.Kind != JsonKind.String) {
                    errorCode = "ErrRescueSvtXmlInvalid";
                    errorMessage = "svtXml must be a string.";
                    return false;
                }
                string svtXml = svtNode.AsString();
                if (!String.IsNullOrWhiteSpace(svtXml)) {
                    IDictionary<int, IList<string>> svtSvk;
                    IDictionary<int, string> svtVariants;
                    string svtErr;
                    if (!OfflineSvtXmlParser.TryParse(svtXml, out svtSvk, out svtVariants, out svtErr)) {
                        errorCode = "ErrRescueSvtXmlInvalid";
                        errorMessage = "Embedded svtXml is invalid: " + svtErr;
                        return false;
                    }
                    parsed.SvtXml = svtXml;
                }
            }

            profile = parsed;
            return true;
        }

        public void Validate()
        {
            if (!String.Equals(Schema, SchemaId, StringComparison.Ordinal)) {
                throw new InvalidOperationException("Unsupported rescue profile schema.");
            }
            string vin = (Vin17 ?? String.Empty).Trim().ToUpperInvariant();
            if (!IsValidVin17(vin)) {
                throw new InvalidOperationException("Invalid VIN17 in blank rescue profile.");
            }
            string series = (Series ?? String.Empty).Trim().ToUpperInvariant();
            if (!IsValidSeries(series)) {
                throw new InvalidOperationException("Invalid series in blank rescue profile.");
            }
            string typeKey = (TypeKey ?? String.Empty).Trim().ToUpperInvariant();
            if (!IsValidTypeKey(typeKey)) {
                throw new InvalidOperationException("Invalid typeKey in blank rescue profile.");
            }
            string build = (BuildILevel ?? String.Empty).Trim().ToUpperInvariant();
            if (!IsValidILevel(build)) {
                throw new InvalidOperationException("Invalid buildILevel in blank rescue profile.");
            }
            string target = (TargetILevel ?? String.Empty).Trim().ToUpperInvariant();
            if (!String.IsNullOrEmpty(target) && !IsValidILevel(target)) {
                throw new InvalidOperationException("Invalid targetILevel in blank rescue profile.");
            }
            if (EcuAddresses.Count > MaxEcuAddresses) {
                throw new InvalidOperationException("Too many ECU addresses in blank rescue profile.");
            }
            for (int i = 0; i < EcuAddresses.Count; i++) {
                if (EcuAddresses[i] < 0 || EcuAddresses[i] > 0xFF) {
                    throw new InvalidOperationException("ECU diagnostic address out of range.");
                }
            }
            if (!String.IsNullOrWhiteSpace(FaXml)) {
                OfflineVehicleOrderData voData;
                string voErrCode;
                string voErrMsg;
                if (!OfflineVehicleOrderParser.TryParseXml(FaXml, out voData, out voErrCode, out voErrMsg)) {
                    throw new InvalidOperationException("Invalid embedded faXml: " + voErrMsg);
                }
                if (!String.IsNullOrEmpty(voData.Vin17) &&
                    !String.Equals(voData.Vin17, vin, StringComparison.OrdinalIgnoreCase)) {
                    throw new InvalidOperationException("Embedded faXml VIN does not match profile vin17.");
                }
            }
            if (!String.IsNullOrWhiteSpace(SvtXml)) {
                IDictionary<int, IList<string>> svtSvk;
                IDictionary<int, string> svtVariants;
                string svtErr;
                if (!OfflineSvtXmlParser.TryParse(SvtXml, out svtSvk, out svtVariants, out svtErr)) {
                    throw new InvalidOperationException("Invalid embedded svtXml: " + svtErr);
                }
            }
        }

        public string ToJson()
        {
            Validate();
            JsonObject root = new JsonObject();
            root["schema"] = JsonValue.FromString(SchemaId);
            root["vin17"] = JsonValue.FromString(Vin17.Trim().ToUpperInvariant());
            root["series"] = JsonValue.FromString(Series.Trim().ToUpperInvariant());
            root["typeKey"] = JsonValue.FromString(TypeKey.Trim().ToUpperInvariant());
            root["buildILevel"] = JsonValue.FromString(BuildILevel.Trim().ToUpperInvariant());
            if (!String.IsNullOrWhiteSpace(TargetILevel)) {
                root["targetILevel"] = JsonValue.FromString(TargetILevel.Trim().ToUpperInvariant());
            }
            if (EcuAddresses.Count > 0) {
                List<int> sorted = new List<int>();
                HashSet<int> seen = new HashSet<int>();
                for (int i = 0; i < EcuAddresses.Count; i++) {
                    if (seen.Add(EcuAddresses[i])) sorted.Add(EcuAddresses[i]);
                }
                sorted.Sort();
                JsonArray addrArr = new JsonArray();
                for (int i = 0; i < sorted.Count; i++) {
                    addrArr.Add(JsonValue.FromString(FormatDiagAddressHex(sorted[i])));
                }
                root["ecuAddresses"] = addrArr;
            }
            if (EcuVariants.Count > 0) {
                List<int> keys = new List<int>(EcuVariants.Keys);
                keys.Sort();
                JsonObject varObj = new JsonObject();
                for (int i = 0; i < keys.Count; i++) {
                    int addr = keys[i];
                    string variant = (EcuVariants[addr] ?? String.Empty).Trim();
                    if (!VariantRegex.IsMatch(variant)) {
                        throw new InvalidOperationException("Invalid ECU variant identifier.");
                    }
                    varObj[FormatDiagAddressHex(addr)] = JsonValue.FromString(variant);
                }
                root["ecuVariants"] = varObj;
            }
            if (EcuSvkMap.Count > 0) {
                List<int> keys = new List<int>(EcuSvkMap.Keys);
                keys.Sort();
                JsonObject svkObj = new JsonObject();
                for (int i = 0; i < keys.Count; i++) {
                    int addr = keys[i];
                    IList<string> list = EcuSvkMap[addr];
                    if (list == null || list.Count == 0) continue;
                    JsonArray svkArr = new JsonArray();
                    for (int j = 0; j < list.Count; j++) {
                        string sgbm = NormalizeSgbmId(list[j]);
                        if (!IsValidSgbmId(sgbm)) {
                            throw new InvalidOperationException("Invalid SGBMID in ecuSvkMap.");
                        }
                        svkArr.Add(JsonValue.FromString(sgbm));
                    }
                    svkObj[FormatDiagAddressHex(addr)] = svkArr;
                }
                if (svkObj.Count > 0) {
                    root["ecuSvkMap"] = svkObj;
                }
            }
            if (!String.IsNullOrWhiteSpace(FaXml)) {
                root["faXml"] = JsonValue.FromString(FaXml);
            }
            if (!String.IsNullOrWhiteSpace(SvtXml)) {
                root["svtXml"] = JsonValue.FromString(SvtXml);
            }
            return root.ToIndentedString();
        }

        public IDictionary<int, IList<string>> ResolveEffectiveSvkMap()
        {
            Dictionary<int, IList<string>> merged = new Dictionary<int, IList<string>>();
            if (!String.IsNullOrWhiteSpace(SvtXml)) {
                IDictionary<int, IList<string>> svtSvk;
                IDictionary<int, string> svtVariants;
                string svtErr;
                if (OfflineSvtXmlParser.TryParse(SvtXml, out svtSvk, out svtVariants, out svtErr)) {
                    foreach (KeyValuePair<int, IList<string>> kv in svtSvk) {
                        if (kv.Value != null && kv.Value.Count > 0) {
                            merged[kv.Key] = new List<string>(kv.Value);
                        }
                    }
                }
            }
            foreach (KeyValuePair<int, IList<string>> kv in EcuSvkMap) {
                if (kv.Value != null && kv.Value.Count > 0) {
                    merged[kv.Key] = new List<string>(kv.Value);
                }
            }
            return merged;
        }

        public IDictionary<int, string> ResolveEffectiveEcuVariants()
        {
            Dictionary<int, string> merged = new Dictionary<int, string>();
            if (!String.IsNullOrWhiteSpace(SvtXml)) {
                IDictionary<int, IList<string>> svtSvk;
                IDictionary<int, string> svtVariants;
                string svtErr;
                if (OfflineSvtXmlParser.TryParse(SvtXml, out svtSvk, out svtVariants, out svtErr)) {
                    foreach (KeyValuePair<int, string> kv in svtVariants) {
                        if (!String.IsNullOrWhiteSpace(kv.Value)) {
                            merged[kv.Key] = kv.Value;
                        }
                    }
                }
            }
            foreach (KeyValuePair<int, string> kv in EcuVariants) {
                if (!String.IsNullOrWhiteSpace(kv.Value)) {
                    merged[kv.Key] = kv.Value;
                }
            }
            return merged;
        }

        public IList<int> ResolveEffectiveEcuAddresses()
        {
            HashSet<int> set = new HashSet<int>();
            for (int i = 0; i < EcuAddresses.Count; i++) {
                if (EcuAddresses[i] >= 0 && EcuAddresses[i] <= 0xFF) set.Add(EcuAddresses[i]);
            }
            foreach (int addr in EcuVariants.Keys) {
                if (addr >= 0 && addr <= 0xFF) set.Add(addr);
            }
            foreach (int addr in EcuSvkMap.Keys) {
                if (addr >= 0 && addr <= 0xFF) set.Add(addr);
            }
            if (!String.IsNullOrWhiteSpace(SvtXml)) {
                IDictionary<int, IList<string>> svtSvk;
                IDictionary<int, string> svtVariants;
                string svtErr;
                if (OfflineSvtXmlParser.TryParse(SvtXml, out svtSvk, out svtVariants, out svtErr)) {
                    foreach (int addr in svtSvk.Keys) set.Add(addr);
                    foreach (int addr in svtVariants.Keys) set.Add(addr);
                }
            }
            List<int> list = new List<int>(set);
            list.Sort();
            return list;
        }

        public static IDictionary<string, string> ComputeRegistryKeys(BlankRescueProfile profile)
        {
            return ComputeRegistryKeys(profile, true, true, true, true);
        }

        public static IDictionary<string, string> ComputeRegistryKeys(
            BlankRescueProfile profile,
            bool enableWriteSvt,
            bool enableEarlyZgwRepair,
            bool deactivateILevelValidation,
            bool useFallbackILevel)
        {
            if (profile == null) throw new ArgumentNullException("profile");
            profile.Validate();
            Dictionary<string, string> keys = new Dictionary<string, string>(StringComparer.Ordinal);
            keys["BMW.Rheingold.Programming.BuildILevel"] = profile.BuildILevel.Trim().ToUpperInvariant();
            if (!String.IsNullOrWhiteSpace(profile.TargetILevel)) {
                keys["BMW.Rheingold.Programming.TargetILevel"] = profile.TargetILevel.Trim().ToUpperInvariant();
            }
            keys["BMW.Rheingold.CoreFramework.Start.EarlyZgwRepair"] = enableEarlyZgwRepair ? "true" : "false";
            keys["BMW.Rheingold.Programming.ZgwRepair.writeSvt.Enabled"] = enableWriteSvt ? "true" : "false";
            keys["BMW.Rheingold.Programming.DeactivateIntegrationLevelValidation"] = deactivateILevelValidation ? "true" : "false";
            keys["BMW.Rheingold.Programming.UseFallbackILevel"] = useFallbackILevel ? "true" : "false";
            return keys;
        }

        internal static string NormalizeSgbmId(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw)) return String.Empty;
            return raw.Trim().ToUpperInvariant().Replace('_', '.');
        }

        private static string ReadStringProp(JsonObject obj, string key)
        {
            JsonNode node = obj[key];
            if (node == null || node.Kind != JsonKind.String) return null;
            return node.AsString();
        }

        private static bool TryReadDiagAddressNode(JsonNode node, out int address)
        {
            address = -1;
            if (node == null) return false;
            if (node.Kind == JsonKind.Integer) {
                long? v = node.AsInt64();
                if (!v.HasValue || v.Value < 0 || v.Value > 0xFF) return false;
                address = (int)v.Value;
                return true;
            }
            if (node.Kind == JsonKind.String) {
                return TryParseDiagAddress(node.AsString(), out address);
            }
            return false;
        }
    }

    public sealed class OfflineVehicleOrderData
    {
        public string Format { get; set; }
        public string Vin17 { get; set; }
        public string Series { get; set; }
        public string TypeKey { get; set; }
        public string Zeitkriterium { get; set; }
        public string PaintCode { get; set; }
        public string Upholstery { get; set; }
        public string VehicleCategory { get; set; }
        public string ControlClass { get; set; }
        public IList<string> Options { get; private set; }
        public IList<string> EWords { get; private set; }
        public IList<string> HoWords { get; private set; }

        public OfflineVehicleOrderData()
        {
            Format = String.Empty;
            Vin17 = String.Empty;
            Series = String.Empty;
            TypeKey = String.Empty;
            Zeitkriterium = String.Empty;
            PaintCode = String.Empty;
            Upholstery = String.Empty;
            VehicleCategory = String.Empty;
            ControlClass = String.Empty;
            Options = new List<string>();
            EWords = new List<string>();
            HoWords = new List<string>();
        }
    }

    public static class OfflineVehicleOrderParser
    {
        public const int MaxXmlBytes = 1024 * 1024;
        public const int MaxXmlDepth = 64;
        private static readonly Regex ZeitRegex = new Regex("^(0[1-9]|1[0-2])\\d{2}$", RegexOptions.Compiled);
        private static readonly Regex Code4Regex = new Regex("^[A-Z0-9]{4}$", RegexOptions.Compiled);
        private static readonly Regex Code3Regex = new Regex("^[A-Z0-9]{3}$", RegexOptions.Compiled);
        private static readonly Regex SaCodeRegex = new Regex("^[A-Z0-9]{3,4}$", RegexOptions.Compiled);
        private static readonly Regex WordCodeRegex = new Regex("^[A-Z0-9]{3,4}$", RegexOptions.Compiled);

        public static bool TryDecodeXmlBytes(byte[] bytes, out string text)
        {
            text = null;
            if (bytes == null || bytes.Length == 0) return false;

            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) {
                try {
                    text = new UTF8Encoding(false, true).GetString(bytes, 3, bytes.Length - 3);
                    return text.TrimStart().StartsWith("<", StringComparison.Ordinal);
                }
                catch (Exception) {
                    return false;
                }
            }

            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) {
                if (bytes.Length >= 4 && bytes[2] == 0x00 && bytes[3] == 0x00) return false;
                try {
                    text = new UnicodeEncoding(false, false, true).GetString(bytes, 2, bytes.Length - 2);
                    return text.TrimStart().StartsWith("<", StringComparison.Ordinal);
                }
                catch (Exception) {
                    return false;
                }
            }

            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) {
                try {
                    text = new UnicodeEncoding(true, false, true).GetString(bytes, 2, bytes.Length - 2);
                    return text.TrimStart().StartsWith("<", StringComparison.Ordinal);
                }
                catch (Exception) {
                    return false;
                }
            }

            try {
                string utf8 = new UTF8Encoding(false, true).GetString(bytes);
                if (utf8.TrimStart().StartsWith("<", StringComparison.Ordinal)) {
                    text = utf8;
                    return true;
                }
                return false;
            }
            catch (DecoderFallbackException) { }
            catch (ArgumentException) { }

            try {
                string latin1 = Encoding.GetEncoding(28591).GetString(bytes);
                if (latin1.TrimStart().StartsWith("<", StringComparison.Ordinal)) {
                    text = latin1;
                    return true;
                }
            }
            catch (Exception) { }
            return false;
        }

        public static bool IsVehicleOrderXmlRoot(string xmlText, out string rootLocalName)
        {
            rootLocalName = String.Empty;
            if (String.IsNullOrWhiteSpace(xmlText) || Encoding.UTF8.GetByteCount(xmlText) > MaxXmlBytes) {
                return false;
            }
            try {
                using (XmlReader reader = XmlReader.Create(new StringReader(xmlText), CreateSafeSettings())) {
                    while (reader.Read()) {
                        if (reader.Depth > MaxXmlDepth) return false;
                        if (reader.NodeType == XmlNodeType.Element) {
                            rootLocalName = reader.LocalName ?? String.Empty;
                            if (String.Equals(rootLocalName, "vehicleOrders", StringComparison.OrdinalIgnoreCase)) {
                                return String.IsNullOrEmpty(reader.NamespaceURI);
                            }
                            return String.Equals(rootLocalName, "faList", StringComparison.OrdinalIgnoreCase);
                        }
                    }
                }
            }
            catch (Exception) {
                return false;
            }
            return false;
        }

        public static bool TryParseXml(string xmlText, out OfflineVehicleOrderData data, out string errorCode, out string errorMessage)
        {
            data = null;
            errorCode = String.Empty;
            errorMessage = String.Empty;
            if (String.IsNullOrWhiteSpace(xmlText)) {
                errorCode = "ErrVoEmpty";
                errorMessage = "Vehicle order XML is empty.";
                return false;
            }
            if (Encoding.UTF8.GetByteCount(xmlText) > MaxXmlBytes) {
                errorCode = "ErrVoTooLarge";
                errorMessage = "Vehicle order XML exceeds 1 MB limit.";
                return false;
            }

            string depthErr;
            if (!VerifyXmlDepth(xmlText, MaxXmlBytes, MaxXmlDepth, out depthErr)) {
                errorCode = "ErrPkgXmlInvalid";
                errorMessage = depthErr;
                return false;
            }

            XmlDocument doc = new XmlDocument();
            doc.XmlResolver = null;
            try {
                using (XmlReader reader = XmlReader.Create(new StringReader(xmlText), CreateSafeSettings())) {
                    doc.Load(reader);
                }
            }
            catch (XmlException ex) {
                errorCode = "ErrPkgXmlInvalid";
                errorMessage = "Invalid or unsafe XML: " + ex.Message;
                return false;
            }
            catch (Exception ex) {
                errorCode = "ErrPkgXmlInvalid";
                errorMessage = "XML parse failure: " + ex.Message;
                return false;
            }

            XmlElement root = doc.DocumentElement;
            if (root == null) {
                errorCode = "ErrVoInvalid";
                errorMessage = "XML has no root element.";
                return false;
            }

            if (String.Equals(root.LocalName, "vehicleOrders", StringComparison.OrdinalIgnoreCase)) {
                return ParseIstaVehicleOrders(root, out data, out errorCode, out errorMessage);
            }
            if (String.Equals(root.LocalName, "faList", StringComparison.OrdinalIgnoreCase)) {
                return ParseEsysFaList(root, out data, out errorCode, out errorMessage);
            }

            errorCode = "ErrVoInvalid";
            errorMessage = "Unsupported vehicle order XML root element: " + root.LocalName;
            return false;
        }

        internal static bool VerifyXmlDepth(string xmlText, int maxBytes, int maxDepth, out string errorMessage)
        {
            errorMessage = String.Empty;
            try {
                XmlReaderSettings settings = new XmlReaderSettings();
                settings.DtdProcessing = DtdProcessing.Prohibit;
                settings.XmlResolver = null;
                settings.MaxCharactersInDocument = maxBytes;
                settings.IgnoreComments = true;
                settings.IgnoreWhitespace = true;
                using (XmlReader reader = XmlReader.Create(new StringReader(xmlText), settings)) {
                    while (reader.Read()) {
                        if (reader.Depth > maxDepth) {
                            errorMessage = "XML exceeds maximum nesting depth (" + maxDepth + ").";
                            return false;
                        }
                    }
                }
                return true;
            }
            catch (Exception ex) {
                errorMessage = "Invalid or unsafe XML: " + ex.Message;
                return false;
            }
        }

        private static bool ParseIstaVehicleOrders(XmlElement root, out OfflineVehicleOrderData data, out string errorCode, out string errorMessage)
        {
            data = null;
            errorCode = String.Empty;
            errorMessage = String.Empty;

            if (!String.IsNullOrEmpty(root.NamespaceURI)) {
                errorCode = "ErrVoInvalid";
                errorMessage = "ISTA vehicleOrders XML must not declare an XML namespace.";
                return false;
            }

            XmlElement orderEl = FindFirstChildNoNamespace(root, "order");
            XmlElement codingEl = orderEl != null ? FindFirstChildNoNamespace(orderEl, "coding") : null;
            if (codingEl == null) {
                errorCode = "ErrVoInvalid";
                errorMessage = "ISTA vehicleOrders XML is missing <order>/<coding>.";
                return false;
            }

            string vinLong = (GetAttrIgnoreCase(codingEl, "vinLong") ?? String.Empty).Trim().ToUpperInvariant();
            if (!BlankRescueProfile.IsValidVin17(vinLong)) {
                errorCode = "ErrVoVinInvalid";
                errorMessage = "ISTA vehicleOrders XML requires a valid 17-character vinLong attribute.";
                return false;
            }

            XmlElement modelEl = FindFirstChildNoNamespace(codingEl, "model");
            if (modelEl == null) {
                errorCode = "ErrVoInvalid";
                errorMessage = "ISTA vehicleOrders XML is missing <model>.";
                return false;
            }
            string series = (modelEl.InnerText ?? String.Empty).Trim().ToUpperInvariant();
            string typeKey = (GetAttrIgnoreCase(modelEl, "type") ?? String.Empty).Trim().ToUpperInvariant();
            string buildVersion = (GetAttrIgnoreCase(modelEl, "buildVersion") ?? String.Empty).Trim().ToUpperInvariant();

            string paintCode = ReadChildTextNoNamespace(codingEl, "paintCode").ToUpperInvariant();
            string upholstery = ReadChildTextNoNamespace(codingEl, "upholstery").ToUpperInvariant();
            string vehicleCategory = ReadChildTextNoNamespace(codingEl, "vehicleCategory");
            string controlClass = ReadChildTextNoNamespace(codingEl, "controlClass");

            List<string> options = new List<string>();
            XmlElement optionsEl = FindFirstChildNoNamespace(codingEl, "options");
            if (optionsEl != null) {
                if (!CollectChildValuesNoNamespace(optionsEl, "option", options)) {
                    errorCode = "ErrVoInvalid";
                    errorMessage = "ISTA vehicleOrders <option> element must not declare an XML namespace.";
                    return false;
                }
            }
            List<string> eWords = new List<string>();
            XmlElement eWordsEl = FindFirstChildNoNamespace(codingEl, "eWords");
            if (eWordsEl != null) {
                if (!CollectChildValuesNoNamespace(eWordsEl, "eWord", eWords)) {
                    errorCode = "ErrVoInvalid";
                    errorMessage = "ISTA vehicleOrders <eWord> element must not declare an XML namespace.";
                    return false;
                }
            }
            List<string> hoWords = new List<string>();
            XmlElement hoWordsEl = FindFirstChildNoNamespace(codingEl, "hoWords");
            if (hoWordsEl != null) {
                if (!CollectChildValuesNoNamespace(hoWordsEl, "hoWord", hoWords)) {
                    errorCode = "ErrVoInvalid";
                    errorMessage = "ISTA vehicleOrders <hoWord> element must not declare an XML namespace.";
                    return false;
                }
            }

            return BuildValidatedVo("IstaXml", vinLong, series, typeKey, buildVersion, paintCode, upholstery,
                vehicleCategory, controlClass, options, eWords, hoWords, true, out data, out errorCode, out errorMessage);
        }

        private static bool ParseEsysFaList(XmlElement root, out OfflineVehicleOrderData data, out string errorCode, out string errorMessage)
        {
            data = null;
            errorCode = String.Empty;
            errorMessage = String.Empty;

            XmlElement faEl = FindDescendant(root, "fa");
            XmlElement stdEl = faEl != null ? FindFirstChild(faEl, "standardFA") : FindDescendant(root, "standardFA");
            if (stdEl == null) {
                errorCode = "ErrVoInvalid";
                errorMessage = "E-Sys FA XML is missing <standardFA>.";
                return false;
            }

            List<string> vinCandidates = new List<string>();
            CollectVinAttrs(root, vinCandidates);
            if (faEl != null) CollectVinAttrs(faEl, vinCandidates);
            CollectVinAttrs(stdEl, vinCandidates);

            List<XmlElement> headerEls = new List<XmlElement>();
            CollectDescendants(root, "header", headerEls);
            for (int i = 0; i < headerEls.Count; i++) {
                XmlElement headerEl = headerEls[i];
                CollectVinAttrs(headerEl, vinCandidates);
                XmlElement vlChild = FindFirstChild(headerEl, "vinLong");
                if (vlChild != null && !String.IsNullOrWhiteSpace(vlChild.InnerText)) vinCandidates.Add(vlChild.InnerText.Trim());
                XmlElement vChild = FindFirstChild(headerEl, "vin");
                if (vChild != null && !String.IsNullOrWhiteSpace(vChild.InnerText)) vinCandidates.Add(vChild.InnerText.Trim());
            }

            List<XmlElement> idEls = new List<XmlElement>();
            CollectDirectChildren(root, "id", idEls);
            if (faEl != null) CollectDirectChildren(faEl, "id", idEls);
            for (int i = 0; i < idEls.Count; i++) {
                XmlElement idEl = idEls[i];
                CollectVinAttrs(idEl, vinCandidates);
                if (!HasChildElement(idEl)) {
                    string idText = (idEl.InnerText ?? String.Empty).Trim().ToUpperInvariant();
                    if (BlankRescueProfile.IsValidVin17(idText)) {
                        vinCandidates.Add(idText);
                    }
                }
            }

            string vin17 = String.Empty;
            for (int i = 0; i < vinCandidates.Count; i++) {
                string cand = (vinCandidates[i] ?? String.Empty).Trim().ToUpperInvariant();
                if (String.IsNullOrEmpty(cand)) continue;
                if (!BlankRescueProfile.IsValidVin17(cand)) {
                    errorCode = "ErrVoVinInvalid";
                    errorMessage = "E-Sys FA XML contains an invalid VIN17.";
                    return false;
                }
                if (String.IsNullOrEmpty(vin17)) {
                    vin17 = cand;
                } else if (!String.Equals(vin17, cand, StringComparison.Ordinal)) {
                    errorCode = "ErrVoVinInvalid";
                    errorMessage = "E-Sys FA XML contains conflicting VIN17 values.";
                    return false;
                }
            }

            string series = (GetAttrIgnoreCase(stdEl, "entwicklungsbaureihe") ?? String.Empty).Trim().ToUpperInvariant();
            string typeKey = (GetAttrIgnoreCase(stdEl, "typschluessel") ?? GetAttrIgnoreCase(stdEl, "typeKey") ?? String.Empty).Trim().ToUpperInvariant();
            string zeit = (GetAttrIgnoreCase(stdEl, "zeitkriterium") ?? String.Empty).Trim().ToUpperInvariant();
            string paintCode = (GetAttrIgnoreCase(stdEl, "lackcode") ?? String.Empty).Trim().ToUpperInvariant();
            string upholstery = (GetAttrIgnoreCase(stdEl, "polstercode") ?? String.Empty).Trim().ToUpperInvariant();

            List<string> options = new List<string>();
            List<string> eWords = new List<string>();
            List<string> hoWords = new List<string>();
            CollectDescendantCodeElements(stdEl, "salapa", options);
            CollectDescendantCodeElements(stdEl, "eWort", eWords);
            CollectDescendantCodeElements(stdEl, "hoWort", hoWords);

            return BuildValidatedVo("EsysXml", vin17, series, typeKey, zeit, paintCode, upholstery,
                String.Empty, String.Empty, options, eWords, hoWords, false, out data, out errorCode, out errorMessage);
        }

        private static bool BuildValidatedVo(
            string format,
            string vin17,
            string series,
            string typeKey,
            string zeitkriterium,
            string paintCode,
            string upholstery,
            string vehicleCategory,
            string controlClass,
            List<string> rawOptions,
            List<string> rawEWords,
            List<string> rawHoWords,
            bool requireOptions,
            out OfflineVehicleOrderData data,
            out string errorCode,
            out string errorMessage)
        {
            data = null;
            errorCode = String.Empty;
            errorMessage = String.Empty;

            if (!BlankRescueProfile.IsValidSeries(series)) {
                errorCode = "ErrVoInvalid";
                errorMessage = "Vehicle order XML has invalid series: " + series;
                return false;
            }
            if (!BlankRescueProfile.IsValidTypeKey(typeKey)) {
                errorCode = "ErrVoInvalid";
                errorMessage = "Vehicle order XML has invalid typeKey: " + typeKey;
                return false;
            }
            if (!ZeitRegex.IsMatch(zeitkriterium)) {
                errorCode = "ErrVoInvalid";
                errorMessage = "Vehicle order XML has invalid zeitkriterium/buildVersion (expected MMYY): " + zeitkriterium;
                return false;
            }
            if (!Code4Regex.IsMatch(paintCode)) {
                errorCode = "ErrVoInvalid";
                errorMessage = "Vehicle order XML has invalid paintCode: " + paintCode;
                return false;
            }
            if (!Code4Regex.IsMatch(upholstery)) {
                errorCode = "ErrVoInvalid";
                errorMessage = "Vehicle order XML has invalid upholstery code: " + upholstery;
                return false;
            }

            Regex optRegex = requireOptions ? Code3Regex : SaCodeRegex;
            Regex wordRegex = requireOptions ? Code4Regex : WordCodeRegex;

            List<string> normalizedOptions = new List<string>();
            HashSet<string> seenOpt = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < rawOptions.Count; i++) {
                string code = (rawOptions[i] ?? String.Empty).Trim().ToUpperInvariant();
                if (String.IsNullOrEmpty(code)) continue;
                if (!optRegex.IsMatch(code)) {
                    errorCode = "ErrVoInvalid";
                    errorMessage = "Vehicle order XML has invalid SA code: " + code;
                    return false;
                }
                if (seenOpt.Add(code)) normalizedOptions.Add(code);
            }
            if (requireOptions && normalizedOptions.Count == 0) {
                errorCode = "ErrVoInvalid";
                errorMessage = "ISTA vehicleOrders XML requires at least one <option>.";
                return false;
            }

            List<string> normalizedEWords = new List<string>();
            HashSet<string> seenEw = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < rawEWords.Count; i++) {
                string code = (rawEWords[i] ?? String.Empty).Trim().ToUpperInvariant();
                if (String.IsNullOrEmpty(code)) continue;
                if (!wordRegex.IsMatch(code)) {
                    errorCode = "ErrVoInvalid";
                    errorMessage = "Vehicle order XML has invalid E-Word: " + code;
                    return false;
                }
                if (seenEw.Add(code)) normalizedEWords.Add(code);
            }

            List<string> normalizedHoWords = new List<string>();
            HashSet<string> seenHo = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < rawHoWords.Count; i++) {
                string code = (rawHoWords[i] ?? String.Empty).Trim().ToUpperInvariant();
                if (String.IsNullOrEmpty(code)) continue;
                if (!wordRegex.IsMatch(code)) {
                    errorCode = "ErrVoInvalid";
                    errorMessage = "Vehicle order XML has invalid HO-Word: " + code;
                    return false;
                }
                if (seenHo.Add(code)) normalizedHoWords.Add(code);
            }

            normalizedOptions.Sort(StringComparer.Ordinal);
            normalizedEWords.Sort(StringComparer.Ordinal);
            normalizedHoWords.Sort(StringComparer.Ordinal);

            OfflineVehicleOrderData vo = new OfflineVehicleOrderData {
                Format = format,
                Vin17 = vin17 ?? String.Empty,
                Series = series,
                TypeKey = typeKey,
                Zeitkriterium = zeitkriterium,
                PaintCode = paintCode,
                Upholstery = upholstery,
                VehicleCategory = vehicleCategory ?? String.Empty,
                ControlClass = controlClass ?? String.Empty
            };
            for (int i = 0; i < normalizedOptions.Count; i++) vo.Options.Add(normalizedOptions[i]);
            for (int i = 0; i < normalizedEWords.Count; i++) vo.EWords.Add(normalizedEWords[i]);
            for (int i = 0; i < normalizedHoWords.Count; i++) vo.HoWords.Add(normalizedHoWords[i]);
            data = vo;
            return true;
        }

        private static XmlReaderSettings CreateSafeSettings()
        {
            XmlReaderSettings settings = new XmlReaderSettings();
            settings.DtdProcessing = DtdProcessing.Prohibit;
            settings.XmlResolver = null;
            settings.MaxCharactersInDocument = MaxXmlBytes;
            settings.IgnoreComments = true;
            settings.IgnoreWhitespace = true;
            return settings;
        }

        private static XmlElement FindFirstChildNoNamespace(XmlElement parent, string localName)
        {
            if (parent == null) return null;
            for (XmlNode n = parent.FirstChild; n != null; n = n.NextSibling) {
                XmlElement el = n as XmlElement;
                if (el != null && String.IsNullOrEmpty(el.NamespaceURI) &&
                    String.Equals(el.LocalName, localName, StringComparison.OrdinalIgnoreCase)) {
                    return el;
                }
            }
            return null;
        }

        private static string ReadChildTextNoNamespace(XmlElement parent, string localName)
        {
            XmlElement child = FindFirstChildNoNamespace(parent, localName);
            return child == null ? String.Empty : (child.InnerText ?? String.Empty).Trim();
        }

        private static bool CollectChildValuesNoNamespace(XmlElement parent, string childLocalName, List<string> dest)
        {
            for (XmlNode n = parent.FirstChild; n != null; n = n.NextSibling) {
                XmlElement el = n as XmlElement;
                if (el != null && String.Equals(el.LocalName, childLocalName, StringComparison.OrdinalIgnoreCase)) {
                    if (!String.IsNullOrEmpty(el.NamespaceURI)) {
                        return false;
                    }
                    string val = (el.InnerText ?? String.Empty).Trim();
                    if (!String.IsNullOrEmpty(val)) dest.Add(val);
                }
            }
            return true;
        }

        private static void CollectVinAttrs(XmlElement el, List<string> dest)
        {
            if (el == null) return;
            string vl = GetAttrIgnoreCase(el, "vinLong");
            if (!String.IsNullOrWhiteSpace(vl)) dest.Add(vl.Trim());
            string v = GetAttrIgnoreCase(el, "vin");
            if (!String.IsNullOrWhiteSpace(v)) dest.Add(v.Trim());
        }

        private static void CollectDirectChildren(XmlElement parent, string localName, List<XmlElement> dest)
        {
            if (parent == null) return;
            for (XmlNode n = parent.FirstChild; n != null; n = n.NextSibling) {
                XmlElement el = n as XmlElement;
                if (el != null && String.Equals(el.LocalName, localName, StringComparison.OrdinalIgnoreCase)) {
                    dest.Add(el);
                }
            }
        }

        private static void CollectDescendants(XmlElement parent, string localName, List<XmlElement> dest)
        {
            if (parent == null) return;
            for (XmlNode n = parent.FirstChild; n != null; n = n.NextSibling) {
                XmlElement el = n as XmlElement;
                if (el == null) continue;
                if (String.Equals(el.LocalName, localName, StringComparison.OrdinalIgnoreCase)) {
                    dest.Add(el);
                }
                CollectDescendants(el, localName, dest);
            }
        }

        private static bool HasChildElement(XmlElement parent)
        {
            if (parent == null) return false;
            for (XmlNode n = parent.FirstChild; n != null; n = n.NextSibling) {
                if (n is XmlElement) return true;
            }
            return false;
        }

        private static XmlElement FindFirstChild(XmlElement parent, string localName)
        {
            if (parent == null) return null;
            for (XmlNode n = parent.FirstChild; n != null; n = n.NextSibling) {
                XmlElement el = n as XmlElement;
                if (el != null && String.Equals(el.LocalName, localName, StringComparison.OrdinalIgnoreCase)) {
                    return el;
                }
            }
            return null;
        }

        private static XmlElement FindDescendant(XmlElement parent, string localName)
        {
            if (parent == null) return null;
            for (XmlNode n = parent.FirstChild; n != null; n = n.NextSibling) {
                XmlElement el = n as XmlElement;
                if (el == null) continue;
                if (String.Equals(el.LocalName, localName, StringComparison.OrdinalIgnoreCase)) {
                    return el;
                }
                XmlElement nested = FindDescendant(el, localName);
                if (nested != null) return nested;
            }
            return null;
        }

        private static string GetAttrIgnoreCase(XmlElement el, string name)
        {
            if (el == null || el.Attributes == null) return null;
            for (int i = 0; i < el.Attributes.Count; i++) {
                XmlAttribute attr = el.Attributes[i];
                if (String.Equals(attr.LocalName, name, StringComparison.OrdinalIgnoreCase)) {
                    return attr.Value;
                }
            }
            return null;
        }

        private static void CollectDescendantCodeElements(XmlElement parent, string localName, List<string> dest)
        {
            for (XmlNode n = parent.FirstChild; n != null; n = n.NextSibling) {
                XmlElement el = n as XmlElement;
                if (el == null) continue;
                if (String.Equals(el.LocalName, localName, StringComparison.OrdinalIgnoreCase)) {
                    string raw = (el.InnerText ?? String.Empty).Trim();
                    if (!String.IsNullOrEmpty(raw)) {
                        string[] parts = raw.Split(new[] { ' ', '\t', '\r', '\n', ',' }, StringSplitOptions.RemoveEmptyEntries);
                        for (int i = 0; i < parts.Length; i++) {
                            dest.Add(parts[i]);
                        }
                    }
                } else {
                    CollectDescendantCodeElements(el, localName, dest);
                }
            }
        }
    }

    public static class OfflineSvtXmlParser
    {
        public const int MaxXmlBytes = 2 * 1024 * 1024;
        private static readonly Regex Hex8Regex = new Regex("^[0-9A-F]{1,8}$", RegexOptions.Compiled);

        public static bool TryParse(
            string xmlText,
            out IDictionary<int, IList<string>> svkByAddress,
            out IDictionary<int, string> variantByAddress,
            out string errorMessage)
        {
            svkByAddress = new Dictionary<int, IList<string>>();
            variantByAddress = new Dictionary<int, string>();
            errorMessage = String.Empty;
            if (String.IsNullOrWhiteSpace(xmlText)) {
                errorMessage = "SVT XML is empty.";
                return false;
            }
            if (Encoding.UTF8.GetByteCount(xmlText) > MaxXmlBytes) {
                errorMessage = "SVT XML exceeds 2 MB limit.";
                return false;
            }

            string depthErr;
            if (!OfflineVehicleOrderParser.VerifyXmlDepth(xmlText, MaxXmlBytes, OfflineVehicleOrderParser.MaxXmlDepth, out depthErr)) {
                errorMessage = depthErr;
                return false;
            }

            XmlDocument doc = new XmlDocument();
            doc.XmlResolver = null;
            try {
                XmlReaderSettings settings = new XmlReaderSettings();
                settings.DtdProcessing = DtdProcessing.Prohibit;
                settings.XmlResolver = null;
                settings.MaxCharactersInDocument = MaxXmlBytes;
                settings.IgnoreComments = true;
                settings.IgnoreWhitespace = true;
                using (XmlReader reader = XmlReader.Create(new StringReader(xmlText), settings)) {
                    doc.Load(reader);
                }
            }
            catch (Exception ex) {
                errorMessage = "Invalid or unsafe SVT XML: " + ex.Message;
                return false;
            }

            XmlElement root = doc.DocumentElement;
            if (root == null) {
                errorMessage = "SVT XML has no root element.";
                return false;
            }

            List<XmlElement> ecuElements = new List<XmlElement>();
            CollectElements(root, "ecu", ecuElements);
            if (ecuElements.Count == 0) {
                errorMessage = "SVT XML contains no <ecu> entries.";
                return false;
            }

            for (int i = 0; i < ecuElements.Count && svkByAddress.Count < BlankRescueProfile.MaxEcuAddresses; i++) {
                XmlElement ecu = ecuElements[i];
                int addr;
                if (!TryExtractEcuAddress(ecu, out addr)) {
                    errorMessage = "SVT XML <ecu> entry is missing a valid diagnostic address.";
                    return false;
                }
                string baseVariant = ReadDescendantText(ecu, "baseVariant");
                if (!String.IsNullOrWhiteSpace(baseVariant)) {
                    variantByAddress[addr] = baseVariant.Trim();
                }

                List<string> sgbms = new List<string>();
                HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
                List<XmlElement> partNodes = new List<XmlElement>();
                CollectElements(ecu, "partIdentification", partNodes);
                CollectElements(ecu, "sgbmId", partNodes);

                for (int j = 0; j < partNodes.Count && sgbms.Count < BlankRescueProfile.MaxSvksPerEcu; j++) {
                    string sgbm;
                    if (TryExtractSgbmId(partNodes[j], out sgbm) && seen.Add(sgbm)) {
                        sgbms.Add(sgbm);
                    }
                }
                svkByAddress[addr] = sgbms;
            }
            return true;
        }

        private static bool TryExtractEcuAddress(XmlElement ecu, out int addr)
        {
            addr = -1;
            string[] attrNames = { "diagAddress", "diagAddr", "address" };
            for (int i = 0; i < attrNames.Length; i++) {
                string raw = GetAttrIgnoreCase(ecu, attrNames[i]);
                if (!String.IsNullOrWhiteSpace(raw) && BlankRescueProfile.TryParseDiagAddress(raw, out addr)) {
                    return true;
                }
            }
            string[] elemNames = { "diagAddr", "diagAddress", "ecuAddress" };
            for (int i = 0; i < elemNames.Length; i++) {
                string raw = ReadDescendantText(ecu, elemNames[i]);
                if (!String.IsNullOrWhiteSpace(raw) && BlankRescueProfile.TryParseDiagAddress(raw, out addr)) {
                    return true;
                }
            }
            return false;
        }

        private static bool TryExtractSgbmId(XmlElement node, out string sgbmId)
        {
            sgbmId = String.Empty;
            string pc = ReadDescendantText(node, "processClass").ToUpperInvariant();
            string id = ReadDescendantText(node, "id").ToUpperInvariant();
            string main = ReadDescendantText(node, "mainVersion");
            string sub = ReadDescendantText(node, "subVersion");
            string patch = ReadDescendantText(node, "patchVersion");
            if (!String.IsNullOrEmpty(pc) && !String.IsNullOrEmpty(id)) {
                if (id.StartsWith("0X", StringComparison.Ordinal)) id = id.Substring(2);
                if (!Hex8Regex.IsMatch(id)) return false;
                id = id.PadLeft(8, '0');
                int mv, sv, pv;
                if (!Int32.TryParse(main, NumberStyles.Integer, CultureInfo.InvariantCulture, out mv) || mv < 0 || mv > 999) return false;
                if (!Int32.TryParse(sub, NumberStyles.Integer, CultureInfo.InvariantCulture, out sv) || sv < 0 || sv > 999) return false;
                if (!Int32.TryParse(patch, NumberStyles.Integer, CultureInfo.InvariantCulture, out pv) || pv < 0 || pv > 999) return false;
                string formatted = String.Format(CultureInfo.InvariantCulture, "{0}-{1}-{2:000}.{3:000}.{4:000}", pc, id, mv, sv, pv);
                if (BlankRescueProfile.IsValidSgbmId(formatted)) {
                    sgbmId = formatted;
                    return true;
                }
                return false;
            }
            string raw = BlankRescueProfile.NormalizeSgbmId(node.InnerText);
            if (BlankRescueProfile.IsValidSgbmId(raw)) {
                sgbmId = raw;
                return true;
            }
            return false;
        }

        private static void CollectElements(XmlElement parent, string localName, List<XmlElement> dest)
        {
            for (XmlNode n = parent.FirstChild; n != null; n = n.NextSibling) {
                XmlElement el = n as XmlElement;
                if (el == null) continue;
                if (String.Equals(el.LocalName, localName, StringComparison.OrdinalIgnoreCase)) {
                    dest.Add(el);
                } else {
                    CollectElements(el, localName, dest);
                }
            }
        }

        private static string GetAttrIgnoreCase(XmlElement el, string name)
        {
            if (el == null || el.Attributes == null) return null;
            for (int i = 0; i < el.Attributes.Count; i++) {
                if (String.Equals(el.Attributes[i].LocalName, name, StringComparison.OrdinalIgnoreCase)) {
                    return el.Attributes[i].Value;
                }
            }
            return null;
        }

        private static string ReadDescendantText(XmlElement parent, string localName)
        {
            for (XmlNode n = parent.FirstChild; n != null; n = n.NextSibling) {
                XmlElement el = n as XmlElement;
                if (el == null) continue;
                if (String.Equals(el.LocalName, localName, StringComparison.OrdinalIgnoreCase)) {
                    return (el.InnerText ?? String.Empty).Trim();
                }
                string nested = ReadDescendantText(el, localName);
                if (!String.IsNullOrEmpty(nested)) return nested;
            }
            return String.Empty;
        }
    }
}
