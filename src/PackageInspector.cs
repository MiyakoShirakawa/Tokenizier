using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml;

namespace Bridge.IstaManualAuth
{
    public enum InspectedPackageKind
    {
        Unknown = 0,
        SfaToken = 1,
        KdsOffline = 2,
        ProgrammingProtection = 3,
        Sec4Diag = 4,
        SecureCodingJson = 5,
        SecureCodingNcdZip = 6,
        EcuValidation = 7,
        FscSwt = 8,
        X509Certificate = 9,
        IbacActivationCode = 10,
        VehicleOrderXml = 11,
        BlankGatewayRescue = 12
    }

    public enum CertValidityState
    {
        NotApplicable = 0,
        Valid = 1,
        ExpiringSoon = 2,
        NotYetValid = 3,
        Expired = 4,
        Invalid = 5
    }

    public sealed class InspectedCertInfo
    {
        public string Role { get; private set; }
        public string Subject { get; private set; }
        public DateTime NotBeforeUtc { get; private set; }
        public DateTime NotAfterUtc { get; private set; }
        public CertValidityState Validity { get; private set; }

        public InspectedCertInfo(
            string role,
            string subject,
            DateTime notBeforeUtc,
            DateTime notAfterUtc,
            CertValidityState validity)
        {
            Role = role ?? string.Empty;
            Subject = subject ?? string.Empty;
            NotBeforeUtc = notBeforeUtc;
            NotAfterUtc = notAfterUtc;
            Validity = validity;
        }
    }

    public sealed class InspectedNotice
    {
        public string Code { get; private set; }
        public string[] Args { get; private set; }
        public string DefaultMessage { get; private set; }

        public InspectedNotice(string code, string defaultMessage, params string[] args)
        {
            Code = code ?? string.Empty;
            DefaultMessage = defaultMessage ?? string.Empty;
            Args = args ?? new string[0];
        }
    }

    public sealed class InspectedPackageReport
    {
        public bool IsValid { get; internal set; }
        public InspectedPackageKind Kind { get; internal set; }
        public string SourceName { get; internal set; }
        public string Vin { get; internal set; }
        public bool? VinMatched { get; internal set; }
        public int ItemCount { get; internal set; }
        public string OverallStatus { get; internal set; }
        public CertValidityState CertValidity { get; internal set; }
        public IList<string> TargetIds { get; private set; }
        public IList<InspectedCertInfo> Certificates { get; private set; }
        public IList<string> Errors { get; private set; }
        public IList<string> Warnings { get; private set; }
        public IList<InspectedNotice> ErrorItems { get; private set; }
        public IList<InspectedNotice> WarningItems { get; private set; }

        public InspectedPackageReport()
        {
            SourceName = string.Empty;
            Vin = string.Empty;
            OverallStatus = string.Empty;
            TargetIds = new List<string>();
            Certificates = new List<InspectedCertInfo>();
            Errors = new List<string>();
            Warnings = new List<string>();
            ErrorItems = new List<InspectedNotice>();
            WarningItems = new List<InspectedNotice>();
        }
    }

    public static class PackageInspector
    {
        public const int MaxPayloadBytes = 16 * 1024 * 1024;
        public const int MaxZipTotalNcdFscBytes = MaxPayloadBytes * 2;
        public const int MaxZipEntriesKds = 64;
        public const int MaxZipEntriesFsc = 256;
        public const int MaxZipEntriesNcd = 512;
        public const int ExpiryWarningDays = 7;

        public static InspectedPackageReport InspectFile(string path, string expectedVin)
        {
            return InspectFile(path, expectedVin, DateTime.UtcNow);
        }

        private static void AddError(InspectedPackageReport report, string code, string defaultMessage, params string[] args)
        {
            report.Errors.Add(defaultMessage);
            report.ErrorItems.Add(new InspectedNotice(code, defaultMessage, args));
        }

        private static void AddWarning(InspectedPackageReport report, string code, string defaultMessage, params string[] args)
        {
            report.Warnings.Add(defaultMessage);
            report.WarningItems.Add(new InspectedNotice(code, defaultMessage, args));
        }

        public static InspectedPackageReport InspectFile(string path, string expectedVin, DateTime utcNow)
        {
            InspectedPackageReport report = new InspectedPackageReport();
            report.SourceName = SafeGetFileName(path);

            if (String.IsNullOrWhiteSpace(path)) {
                AddError(report, "ErrPkgPathEmpty", "File path is empty.");
                return FinalizeReport(report, expectedVin);
            }

            string fullPath;
            try {
                fullPath = Path.GetFullPath(path);
            }
            catch (Exception ex) {
                AddError(report, "ErrPkgPathInvalid", "Invalid file path: " + ex.Message);
                return FinalizeReport(report, expectedVin);
            }
            report.SourceName = SafeGetFileName(fullPath);

            if (!File.Exists(fullPath)) {
                AddError(report, "ErrPkgNotFound", "File not found: " + fullPath, report.SourceName);
                return FinalizeReport(report, expectedVin);
            }

            try {
                EnsureNoReparseAncestors(fullPath);
            }
            catch (Exception ex) {
                AddError(report, "ErrPkgReparse", ex.Message);
                return FinalizeReport(report, expectedVin);
            }

            byte[] bytes;
            try {
                FileInfo info = new FileInfo(fullPath);
                if (info.Length <= 0) {
                    AddError(report, "ErrPkgEmpty", "File is empty.");
                    return FinalizeReport(report, expectedVin);
                }
                if (info.Length > MaxPayloadBytes) {
                    AddError(report, "ErrPkgTooLarge", "File exceeds maximum allowed size (16 MB).");
                    return FinalizeReport(report, expectedVin);
                }
                using (FileStream fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) {
                    if (!TryReadBoundedStream(fs, MaxPayloadBytes, out bytes)) {
                        AddError(report, "ErrPkgTooLarge", "File exceeds maximum allowed size (16 MB).");
                        return FinalizeReport(report, expectedVin);
                    }
                }
            }
            catch (Exception ex) {
                AddError(report, "ErrPkgReadFail", "Failed to read file: " + ex.Message);
                return FinalizeReport(report, expectedVin);
            }

            return InspectBytes(bytes, SafeGetFileName(fullPath), expectedVin, utcNow);
        }

        public static InspectedPackageReport InspectText(string text, string expectedVin)
        {
            return InspectText(text, expectedVin, "clipboard.txt", DateTime.UtcNow);
        }

        public static InspectedPackageReport InspectText(string text, string expectedVin, string sourceName, DateTime utcNow)
        {
            InspectedPackageReport report = new InspectedPackageReport();
            report.SourceName = String.IsNullOrEmpty(sourceName) ? "clipboard.txt" : sourceName;

            if (String.IsNullOrWhiteSpace(text)) {
                AddError(report, "ErrPkgEmpty", "Input text is empty.");
                return FinalizeReport(report, expectedVin);
            }

            if (Encoding.UTF8.GetByteCount(text) > MaxPayloadBytes) {
                AddError(report, "ErrPkgTooLarge", "Input text exceeds maximum allowed size (16 MB).");
                return FinalizeReport(report, expectedVin);
            }

            string trimmed = text.Trim().TrimStart('\ufeff').Trim();
            if (trimmed.StartsWith("{", StringComparison.Ordinal)) {
                InspectJsonText(trimmed, report, utcNow);
                return FinalizeReport(report, expectedVin);
            }
            if (trimmed.StartsWith("<", StringComparison.Ordinal)) {
                InspectXmlText(trimmed, report, utcNow);
                return FinalizeReport(report, expectedVin);
            }
            if (trimmed.StartsWith("-----BEGIN CERTIFICATE-----", StringComparison.OrdinalIgnoreCase)) {
                byte[] der;
                if (!TryDecodePemCertificate(trimmed, out der)) {
                    report.Kind = InspectedPackageKind.X509Certificate;
                    report.CertValidity = CertValidityState.Invalid;
                    AddError(report, "ErrPkgPemInvalid", "Invalid PEM certificate payload.");
                    return FinalizeReport(report, expectedVin);
                }
                InspectX509Bytes(der, "pem", report, utcNow);
                return FinalizeReport(report, expectedVin);
            }
            if (IbacVerifier.LooksLikeIbacInput(trimmed)) {
                InspectIbacText(trimmed, expectedVin, report, utcNow);
                return report;
            }

            byte[] decoded;
            if (TryDecodeBase64(trimmed, out decoded) && decoded.Length > 0 && decoded.Length <= MaxPayloadBytes) {
                return InspectBytes(decoded, report.SourceName, expectedVin, utcNow);
            }

            AddError(report, "ErrPkgUnknownFormat", "Unrecognized text format. Expected JSON, XML, PEM, or Base64 payload.");
            return FinalizeReport(report, expectedVin);
        }

        public static bool TryMaterializeTextPayload(string rawInput, out byte[] payloadBytes, out string suggestedExtension)
        {
            payloadBytes = null;
            suggestedExtension = String.Empty;
            if (String.IsNullOrWhiteSpace(rawInput)) {
                return false;
            }
            if (Encoding.UTF8.GetByteCount(rawInput) > MaxPayloadBytes * 2) {
                return false;
            }

            string trimmed = rawInput.Trim().TrimStart('\ufeff').Trim();
            if (String.IsNullOrEmpty(trimmed)) {
                return false;
            }

            if (trimmed.StartsWith("{", StringComparison.Ordinal) || trimmed.StartsWith("[", StringComparison.Ordinal)) {
                byte[] utf8 = new UTF8Encoding(false).GetBytes(trimmed);
                if (utf8.Length == 0 || utf8.Length > MaxPayloadBytes) return false;
                payloadBytes = utf8;
                suggestedExtension = ".json";
                return true;
            }
            if (trimmed.StartsWith("<", StringComparison.Ordinal)) {
                byte[] utf8 = new UTF8Encoding(false).GetBytes(trimmed);
                if (utf8.Length == 0 || utf8.Length > MaxPayloadBytes) return false;
                payloadBytes = utf8;
                suggestedExtension = ".xml";
                return true;
            }
            if (trimmed.StartsWith("-----BEGIN CERTIFICATE-----", StringComparison.OrdinalIgnoreCase)) {
                byte[] der;
                if (!TryDecodePemCertificate(trimmed, out der) || der == null || der.Length == 0 || der.Length > MaxPayloadBytes) {
                    return false;
                }
                payloadBytes = der;
                suggestedExtension = ".cer";
                return true;
            }
            if (IbacVerifier.LooksLikeIbacInput(trimmed)) {
                return false;
            }

            byte[] decoded;
            if (TryDecodeBase64Bounded(trimmed, MaxPayloadBytes, out decoded) && decoded != null && decoded.Length > 0) {
                if (LooksLikeZip(decoded)) {
                    payloadBytes = decoded;
                    suggestedExtension = ".zip";
                    return true;
                }
                string decodedText;
                if (TryDecodeUtf8MarkupOrJson(decoded, out decodedText)) {
                    string cleanText = decodedText.Trim().TrimStart('\ufeff').Trim();
                    if (cleanText.StartsWith("{", StringComparison.Ordinal) || cleanText.StartsWith("[", StringComparison.Ordinal)) {
                        payloadBytes = new UTF8Encoding(false).GetBytes(cleanText);
                        suggestedExtension = ".json";
                        return true;
                    }
                    if (cleanText.StartsWith("<", StringComparison.Ordinal)) {
                        payloadBytes = new UTF8Encoding(false).GetBytes(cleanText);
                        suggestedExtension = ".xml";
                        return true;
                    }
                    if (cleanText.StartsWith("-----BEGIN CERTIFICATE-----", StringComparison.OrdinalIgnoreCase)) {
                        byte[] pemDer;
                        if (!TryDecodePemCertificate(cleanText, out pemDer) || pemDer == null || pemDer.Length == 0 || pemDer.Length > MaxPayloadBytes) {
                            return false;
                        }
                        payloadBytes = pemDer;
                        suggestedExtension = ".cer";
                        return true;
                    }
                }
                if (LooksLikeBinaryFsc(decoded)) {
                    payloadBytes = decoded;
                    suggestedExtension = ".fsc";
                    return true;
                }
                if (decoded.Length >= 4 && decoded[0] == 0x30 && CanParseX509Certificate(decoded)) {
                    payloadBytes = decoded;
                    suggestedExtension = ".der";
                    return true;
                }
            }

            return false;
        }

        private static bool CanParseX509Certificate(byte[] raw)
        {
            try {
                using (X509Certificate2 cert = new X509Certificate2(raw)) {
                    return cert.RawData != null && cert.RawData.Length > 0;
                }
            }
            catch (Exception) {
                return false;
            }
        }

        public static InspectedPackageReport InspectBytes(byte[] bytes, string sourceName, string expectedVin)
        {
            return InspectBytes(bytes, sourceName, expectedVin, DateTime.UtcNow);
        }

        public static InspectedPackageReport InspectBytes(byte[] bytes, string sourceName, string expectedVin, DateTime utcNow)
        {
            InspectedPackageReport report = new InspectedPackageReport();
            report.SourceName = sourceName ?? string.Empty;

            if (bytes == null || bytes.Length == 0) {
                AddError(report, "ErrPkgEmpty", "Input payload is empty.");
                return FinalizeReport(report, expectedVin);
            }
            if (bytes.Length > MaxPayloadBytes) {
                AddError(report, "ErrPkgTooLarge", "Input payload exceeds maximum allowed size (16 MB).");
                return FinalizeReport(report, expectedVin);
            }

            if (LooksLikeZip(bytes)) {
                InspectZipBytes(bytes, report, utcNow);
                return FinalizeReport(report, expectedVin);
            }

            string textCandidate;
            if (TryDecodeUtf8MarkupOrJson(bytes, out textCandidate)) {
                return InspectText(textCandidate, expectedVin, report.SourceName, utcNow);
            }

            string ext = SafeGetExtension(report.SourceName);
            bool certHint = String.Equals(ext, ".cer", StringComparison.OrdinalIgnoreCase) ||
                            String.Equals(ext, ".der", StringComparison.OrdinalIgnoreCase) ||
                            String.Equals(ext, ".crt", StringComparison.OrdinalIgnoreCase);

            if (certHint) {
                InspectX509Bytes(bytes, "x509", report, utcNow);
                return FinalizeReport(report, expectedVin);
            }

            if (LooksLikeBinaryFsc(bytes) || String.Equals(ext, ".fsc", StringComparison.OrdinalIgnoreCase)) {
                byte[] unsignedData;
                byte[] sig;
                int appNo, upgIdx;
                InspectBinaryFsc(bytes, report, out appNo, out upgIdx, out unsignedData, out sig);
                if (report.Errors.Count == 0) {
                    AddError(report, "ErrPkgFscNeedCert", "Standalone binary .fsc requires a companion certificate (.der/.cer/.crt).");
                }
                return FinalizeReport(report, expectedVin);
            }

            string ibacText;
            if (TryDecodeUtf8Ibac(bytes, out ibacText)) {
                return InspectText(ibacText, expectedVin, report.SourceName, utcNow);
            }

            if (bytes[0] == 0x30) {
                InspectX509Bytes(bytes, "x509", report, utcNow);
                return FinalizeReport(report, expectedVin);
            }

            AddError(report, "ErrPkgUnknownFormat", "Unsupported or unrecognized binary payload.");
            return FinalizeReport(report, expectedVin);
        }

        private static bool TryDecodeUtf8Ibac(byte[] bytes, out string text)
        {
            text = null;
            byte[] clean = StripUtf8Bom(bytes);
            if (clean.Length == 0 || clean.Length > 256) return false;
            try {
                UTF8Encoding strictUtf8 = new UTF8Encoding(false, true);
                text = strictUtf8.GetString(clean);
                return IbacVerifier.LooksLikeIbacInput(text);
            }
            catch (Exception) {
                return false;
            }
        }

        private static void InspectIbacText(string trimmed, string expectedVin, InspectedPackageReport report, DateTime utcNow)
        {
            report.Kind = InspectedPackageKind.IbacActivationCode;
            DateTime compareLocal = utcNow.Kind == DateTimeKind.Utc ? utcNow.ToLocalTime() : utcNow;
            IbacVerificationResult res = IbacVerifier.Verify(trimmed, expectedVin, compareLocal);

            string normExpected = expectedVin == null ? string.Empty : expectedVin.Trim().ToUpperInvariant();
            string unusedVin7;
            bool hasValidExpectedVin = IbacVerifier.TryExtractVin7(normExpected, out unusedVin7);

            if (res.IsValid) {
                report.IsValid = true;
                report.Vin = normExpected;
                report.VinMatched = true;
                report.ItemCount = 1;
                report.OverallStatus = "OK";
                report.TargetIds.Add("Order " + res.OrderCode + " (v" + res.KeyVersion.ToString(CultureInfo.InvariantCulture) + ")");
                CertValidityState validity = (res.EndDate.Date - compareLocal.Date).TotalDays <= ExpiryWarningDays
                    ? CertValidityState.ExpiringSoon
                    : CertValidityState.Valid;
                report.CertValidity = validity;
                report.Certificates.Add(new InspectedCertInfo("ibac", "Order " + res.OrderCode, DateTime.MinValue, res.EndDate, validity));
                if (validity == CertValidityState.ExpiringSoon) {
                    AddWarning(
                        report,
                        "WarnPkgIbacSoon",
                        String.Format(CultureInfo.InvariantCulture, "IBAC code expires within {0} days ({1:yyyy-MM-dd}).", ExpiryWarningDays, res.EndDate),
                        ExpiryWarningDays.ToString(CultureInfo.InvariantCulture),
                        res.EndDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                }
                return;
            }

            report.IsValid = false;
            if (res.ErrorCode == "ErrPkgIbacExpired") {
                report.CertValidity = CertValidityState.Expired;
                if (hasValidExpectedVin) {
                    report.Vin = normExpected;
                    report.VinMatched = true;
                }
                if (!String.IsNullOrEmpty(res.OrderCode)) {
                    report.TargetIds.Add("Order " + res.OrderCode + " (v" + res.KeyVersion.ToString(CultureInfo.InvariantCulture) + ")");
                    report.Certificates.Add(new InspectedCertInfo("ibac", "Order " + res.OrderCode, DateTime.MinValue, res.EndDate, CertValidityState.Expired));
                }
            } else if (res.ErrorCode == "ErrPkgIbacOrderMismatch") {
                if (res.EndDate != DateTime.MinValue) {
                    report.CertValidity = res.EndDate.Date < compareLocal.Date
                        ? CertValidityState.Expired
                        : ((res.EndDate.Date - compareLocal.Date).TotalDays <= ExpiryWarningDays ? CertValidityState.ExpiringSoon : CertValidityState.Valid);
                    report.Certificates.Add(new InspectedCertInfo("ibac", "Order " + res.OrderCode, DateTime.MinValue, res.EndDate, report.CertValidity));
                } else {
                    report.CertValidity = CertValidityState.NotApplicable;
                }
                if (hasValidExpectedVin) {
                    report.Vin = normExpected;
                    report.VinMatched = true;
                }
                if (!String.IsNullOrEmpty(res.OrderCode)) {
                    report.TargetIds.Add("Order " + res.OrderCode + " (v" + res.KeyVersion.ToString(CultureInfo.InvariantCulture) + ")");
                }
            } else if (res.ErrorCode == "ErrPkgIbacInvalid") {
                report.CertValidity = CertValidityState.NotApplicable;
                if (hasValidExpectedVin) {
                    report.Vin = normExpected;
                    report.VinMatched = false;
                }
            } else {
                report.CertValidity = CertValidityState.NotApplicable;
            }
            AddError(report, res.ErrorCode, res.DefaultMessage, res.ErrorArgs);
        }

        private static void InspectJsonText(string jsonText, InspectedPackageReport report, DateTime utcNow)
        {
            JsonObject root;
            try {
                root = StrictJson.ParseObject(jsonText);
            }
            catch (JsonFormatException ex) {
                AddError(report, "ErrPkgJsonInvalid", "Invalid JSON: " + ex.Message);
                return;
            }
            catch (Exception ex) {
                AddError(report, "ErrPkgJsonInvalid", "JSON parse failure: " + ex.Message);
                return;
            }

            InspectJsonObject(root, report, utcNow, report.SourceName ?? string.Empty);
        }

        private static void InspectJsonObject(JsonObject root, InspectedPackageReport report, DateTime utcNow, string entryPrefix)
        {
            string schemaVal = GetStringIgnoreCase(root, "schema");
            if (String.Equals(schemaVal, BlankRescueProfile.SchemaId, StringComparison.OrdinalIgnoreCase)) {
                if (report.Kind == InspectedPackageKind.Unknown) report.Kind = InspectedPackageKind.BlankGatewayRescue;
                InspectBlankRescueObject(root, report);
                return;
            }

            if (HasAnyKeyIgnoreCase(root, "TokenRequests", "certReqProfile", "publicKey", "calculateNcd", "ncdRequest", "calcEcuData", "ecuValidationRequest", "needed")
                || String.Equals(GetStringIgnoreCase(root, "flow"), "KdsOffline", StringComparison.OrdinalIgnoreCase)
                || String.Equals(GetStringIgnoreCase(root, "flow"), "VehicleOrder", StringComparison.OrdinalIgnoreCase)
                || String.Equals(GetStringIgnoreCase(root, "flow"), "BlankGatewayRescue", StringComparison.OrdinalIgnoreCase)) {
                AddError(report, "ErrPkgIsRequest", "This appears to be a request file rather than a response package.");
                return;
            }

            if (HasAnyKeyIgnoreCase(root, "certificate", "certificateChain")) {
                if (report.Kind == InspectedPackageKind.Unknown) report.Kind = InspectedPackageKind.Sec4Diag;
                InspectSec4DiagObject(root, report, utcNow);
                return;
            }

            if (HasAnyKeyIgnoreCase(root, "signedNcd", "scbResult")) {
                if (report.Kind == InspectedPackageKind.Unknown) report.Kind = InspectedPackageKind.SecureCodingJson;
                InspectSecureCodingObject(root, report);
                return;
            }

            if (HasAnyKeyIgnoreCase(root, "certificates", "ecuCertificates", "certificateBindings", "ecuBindings", "validationResults", "ecuValidation", "bindings", "certList", "keypacks", "ecuValidationResponse")) {
                if (report.Kind == InspectedPackageKind.Unknown) report.Kind = InspectedPackageKind.EcuValidation;
                InspectEcuValidationObject(root, report, utcNow);
                return;
            }

            if (HasAnyKeyIgnoreCase(root, "TokenPackage")) {
                bool isKds = LooksLikeKdsObject(root, entryPrefix);
                bool isSem = HasAnyKeyIgnoreCase(root, "Protection", "SecureEcuMode", "UnlockedUntil") ||
                             HasPathWordToken(entryPrefix, "protection") ||
                             HasPathWordToken(entryPrefix, "sem");

                if (report.Kind == InspectedPackageKind.Unknown) {
                    if (isKds) report.Kind = InspectedPackageKind.KdsOffline;
                    else if (isSem) report.Kind = InspectedPackageKind.ProgrammingProtection;
                    else report.Kind = InspectedPackageKind.SfaToken;
                }
                InspectTokenPackageObject(root, isSem, isKds, entryPrefix, report);
                return;
            }

            string kdsVin = GetStringIgnoreCase(root, "VIN17");
            if (LooksLikeKdsObject(root, entryPrefix) && !String.IsNullOrWhiteSpace(kdsVin) &&
                HasAnyKeyIgnoreCase(root, "Token", "Tokens", "MessageFormatVersion", "Status", "SecureToken", "SignedToken", "TokenRaw", "KdsResponse", "SfaPackage", "Response", "Data")) {
                int resolvedKdsId;
                if (!TryResolveKdsId(entryPrefix, root, out resolvedKdsId)) {
                    AddError(report, "ErrPkgJsonSchema", "KDS offline response requires a valid numeric KdsId.");
                    return;
                }
                if (report.Kind == InspectedPackageKind.Unknown) report.Kind = InspectedPackageKind.KdsOffline;
                ValidateKdsVin17(kdsVin, report);
                report.ItemCount++;
                report.TargetIds.Add("0x" + resolvedKdsId.ToString("X2", CultureInfo.InvariantCulture));
                return;
            }

            AddError(report, "ErrPkgJsonSchema", "JSON payload does not match any supported offline response schema.");
        }

        private static void InspectSec4DiagObject(JsonObject root, InspectedPackageReport report, DateTime utcNow)
        {
            if (HasWrongCaseKey(root, "vin17") || HasWrongCaseKey(root, "certificate") || HasWrongCaseKey(root, "certificateChain")) {
                AddError(report, "ErrPkgJsonSchema", "Sec4Diag payload uses invalid key casing.");
                return;
            }

            string exactVin = GetExactString(root, "vin17");
            if (String.IsNullOrWhiteSpace(exactVin)) {
                AddError(report, "ErrPkgSec4DiagVinMissing", "Sec4Diag response is missing vin17.");
            } else {
                RecordPackageVin(report, exactVin.ToUpperInvariant(), false);
            }

            string certB64 = GetExactString(root, "certificate");
            if (!String.IsNullOrWhiteSpace(certB64)) {
                AddBase64Certificate(certB64, "leaf", report, utcNow);
                report.ItemCount++;
            } else {
                AddError(report, "ErrPkgSec4DiagCertMissing", "Sec4Diag response is missing certificate.");
            }

            JsonNode chainNode = root["certificateChain"];
            JsonArray chain = chainNode as JsonArray;
            if (chain == null || chain.Count == 0) {
                AddError(report, "ErrPkgSec4DiagChainMissing", "Sec4Diag response requires at least one certificate chain entry.");
                return;
            }
            for (int i = 0; i < chain.Count; i++) {
                string oneBased = (i + 1).ToString(CultureInfo.InvariantCulture);
                JsonNode itemNode = chain[i];
                string entryB64 = itemNode != null && itemNode.Kind == JsonKind.String ? itemNode.AsString() : null;
                if (String.IsNullOrWhiteSpace(entryB64)) {
                    AddError(report, "ErrPkgSec4DiagChainEmpty", String.Format(CultureInfo.InvariantCulture, "Empty entry at certificateChain #{0}.", oneBased), oneBased);
                } else {
                    AddBase64Certificate(entryB64, "chain:" + oneBased, report, utcNow);
                    report.ItemCount++;
                }
            }
        }

        private static void InspectSecureCodingObject(JsonObject root, InspectedPackageReport report)
        {
            string scVin = FindScVinIgnoreCase(root);
            if (String.IsNullOrEmpty(scVin)) {
                AddError(report, "ErrPkgScVinMissing", "SecureCoding SCB response is missing VIN17.");
            } else {
                RecordPackageVin(report, scVin.ToUpperInvariant(), false);
            }

            JsonObject statusObj = GetValueIgnoreCase(root, "status") as JsonObject;
            string code = statusObj != null ? GetStringIgnoreCase(statusObj, "code") : null;
            if (statusObj == null || code == null || !String.Equals(code, "0200", StringComparison.Ordinal)) {
                string actual = String.IsNullOrWhiteSpace(code) ? "-" : code.Trim();
                report.OverallStatus = actual;
                AddError(report, "ErrPkgStatusFail", "SecureCoding response requires status.code=0200 (got " + actual + ").", actual);
            } else {
                report.OverallStatus = "0200";
            }

            JsonArray arr = GetValueIgnoreCase(root, "signedNcd") as JsonArray;
            if (arr == null || arr.Count == 0) {
                AddError(report, "ErrPkgScNoNcd", "SecureCoding response contains no signedNcd entries.");
                return;
            }

            for (int i = 0; i < arr.Count; i++) {
                string oneBased = (i + 1).ToString(CultureInfo.InvariantCulture);
                JsonObject item = arr[i] as JsonObject;
                if (item == null) {
                    AddError(report, "ErrPkgScItemInvalid", String.Format(CultureInfo.InvariantCulture, "signedNcd item #{0} is not a JSON object.", oneBased), oneBased);
                    continue;
                }
                string btld = GetStringIgnoreCase(item, "BTLD-SGBM-NO") ?? GetStringIgnoreCase(item, "btld");
                string cafd = GetStringIgnoreCase(item, "CAFD-SGBM-ID") ?? GetStringIgnoreCase(item, "cafd");
                string ncdData = GetStringIgnoreCase(item, "ncd");

                if (String.IsNullOrWhiteSpace(btld) || String.IsNullOrWhiteSpace(cafd)) {
                    AddError(report, "ErrPkgScTargetMissing", String.Format(CultureInfo.InvariantCulture, "signedNcd item #{0} lacks BTLD-SGBM-NO or CAFD-SGBM-ID.", oneBased), oneBased);
                } else {
                    string cleanBtld = SafeGetFileName(btld.Trim());
                    string cleanCafd = SafeGetFileName(cafd.Trim());
                    if (String.IsNullOrEmpty(cleanBtld) || String.IsNullOrEmpty(cleanCafd) ||
                        !String.Equals(cleanBtld, btld.Trim(), StringComparison.Ordinal) ||
                        !String.Equals(cleanCafd, cafd.Trim(), StringComparison.Ordinal)) {
                        AddError(report, "ErrPkgScItemInvalid", String.Format(CultureInfo.InvariantCulture, "signedNcd item #{0} has invalid identifier.", oneBased), oneBased);
                    }
                }

                if (String.IsNullOrWhiteSpace(ncdData)) {
                    AddError(report, "ErrPkgScEmptyNcd", String.Format(CultureInfo.InvariantCulture, "signedNcd item #{0} has empty ncd payload.", oneBased), oneBased);
                } else {
                    byte[] decodedNcd;
                    if (!TryDecodeBase64Bounded(ncdData, MaxPayloadBytes, out decodedNcd) || decodedNcd.Length == 0) {
                        AddError(report, "ErrPkgScItemInvalid", String.Format(CultureInfo.InvariantCulture, "signedNcd item #{0} has invalid ncd Base64.", oneBased), oneBased);
                    }
                }
                string label = !String.IsNullOrWhiteSpace(cafd) ? cafd.Trim() : (btld != null ? btld.Trim() : string.Empty);
                if (!String.IsNullOrWhiteSpace(btld) && !String.IsNullOrWhiteSpace(cafd)) label = btld.Trim() + " / " + cafd.Trim();
                if (!String.IsNullOrEmpty(label)) report.TargetIds.Add(label);
                report.ItemCount++;
            }

            string fp = GetStringIgnoreCase(root, "fp");
            if (!String.IsNullOrWhiteSpace(fp)) {
                byte[] fpBytes;
                if (!TryDecodeBase64Bounded(fp, MaxPayloadBytes, out fpBytes) || fpBytes.Length == 0) {
                    AddError(report, "ErrPkgScItemInvalid", "SecureCoding response has invalid fp Base64.", "1");
                }
            }
            string vpc = GetStringIgnoreCase(root, "vpcResponse");
            if (!String.IsNullOrWhiteSpace(vpc)) {
                if (!IsValidVpcText(vpc.Trim())) {
                    AddError(report, "ErrPkgScItemInvalid", "SecureCoding response has invalid vpcResponse.", "1");
                }
            }
        }

        private static void InspectEcuValidationObject(JsonObject root, InspectedPackageReport report, DateTime utcNow)
        {
            string rootVin = FindVinRecursive(root);
            if (!String.IsNullOrEmpty(rootVin)) {
                RecordPackageVin(report, rootVin.ToUpperInvariant(), false);
            }
            JsonObject nested = GetValueIgnoreCase(root, "ecuValidationResponse") as JsonObject;
            if (nested == null) nested = GetValueIgnoreCase(root, "ecuValidation") as JsonObject;
            JsonObject target = nested ?? root;
            if (nested != null) {
                string innerVin = FindVinRecursive(nested);
                if (!String.IsNullOrEmpty(innerVin)) {
                    RecordPackageVin(report, innerVin.ToUpperInvariant(), false);
                }
            }

            string errCode = ReadScalarString(GetValueIgnoreCase(root, "errorCode"));
            string errMsg = ReadScalarString(GetValueIgnoreCase(root, "errorMessage"));
            if (String.IsNullOrEmpty(errCode) && nested != null) errCode = ReadScalarString(GetValueIgnoreCase(nested, "errorCode"));
            if (String.IsNullOrEmpty(errMsg) && nested != null) errMsg = ReadScalarString(GetValueIgnoreCase(nested, "errorMessage"));
            if (!String.IsNullOrEmpty(errCode) && !String.Equals(errCode.Trim(), "0", StringComparison.OrdinalIgnoreCase)) {
                AddError(report, "ErrPkgEcuValErrCode", "ECU validation returned errorCode=" + errCode + (String.IsNullOrEmpty(errMsg) ? string.Empty : (" (" + errMsg + ")")), errCode);
            }
            InspectStatusField(root, report);
            if (nested != null) InspectStatusField(nested, report);

            JsonArray list = FindFirstEcuValidationArray(target);
            if (list == null && target != root) list = FindFirstEcuValidationArray(root);

            if (list == null || list.Count == 0) {
                AddError(report, "ErrPkgEcuValNoItems", "ECU validation response contains no certificate/binding entries.");
                return;
            }

            for (int i = 0; i < list.Count; i++) {
                JsonObject item = list[i] as JsonObject;
                if (item == null) continue;
                report.ItemCount++;
                string addr = GetFirstNonEmptyString(item, "diagAddress", "diagnosisAddress", "ecuAddress", "ecuId", "ecuName", "ecu");
                if (!String.IsNullOrEmpty(addr)) report.TargetIds.Add(addr);

                string certB64 = GetFirstNonEmptyString(item, "certificate", "cert", "x509", "certificateData");
                if (!String.IsNullOrWhiteSpace(certB64)) {
                    byte[] raw;
                    if (TryDecodeBase64(certB64, out raw) && raw.Length > 0 && raw[0] == 0x30) {
                        string certRole = String.IsNullOrEmpty(addr) ? ("ecu:" + (i + 1).ToString(CultureInfo.InvariantCulture)) : addr;
                        AddCertificateBytes(raw, certRole, report, utcNow, true);
                    }
                }
            }
        }

        private static JsonArray FindFirstEcuValidationArray(JsonObject obj)
        {
            string[] keys = { "certificates", "ecuCertificates", "certificateBindings", "ecuBindings", "validationResults", "ecuValidation", "bindings", "certList", "keypacks" };
            for (int i = 0; i < keys.Length; i++) {
                JsonArray arr = GetValueIgnoreCase(obj, keys[i]) as JsonArray;
                if (arr != null) return arr;
            }
            return null;
        }

        private static void InspectStatusField(JsonObject obj, InspectedPackageReport report)
        {
            JsonNode statusNode = GetValueIgnoreCase(obj, "status");
            if (statusNode == null) return;

            JsonObject statusObj = statusNode as JsonObject;
            if (statusObj != null) {
                string code = ReadScalarString(GetValueIgnoreCase(statusObj, "code"));
                string errMsg = ReadScalarString(GetValueIgnoreCase(statusObj, "errorMessage"));
                if (!String.IsNullOrWhiteSpace(code)) {
                    string trimmed = code.Trim();
                    report.OverallStatus = trimmed;
                    bool ok = String.Equals(trimmed, "0200", StringComparison.OrdinalIgnoreCase)
                        || String.Equals(trimmed, "200", StringComparison.OrdinalIgnoreCase)
                        || String.Equals(trimmed, "OK", StringComparison.OrdinalIgnoreCase)
                        || String.Equals(trimmed, "0", StringComparison.OrdinalIgnoreCase);
                    if (!ok) {
                        AddError(report, "ErrPkgStatusFail", "Response returned failure status code=" + trimmed
                            + (String.IsNullOrWhiteSpace(errMsg) ? string.Empty : (" (" + errMsg + ")")), trimmed);
                    }
                }
                return;
            }

            if (!(statusNode is JsonArray)) {
                string s = ReadScalarString(statusNode);
                if (!String.IsNullOrWhiteSpace(s)) {
                    string trimmed = s.Trim();
                    report.OverallStatus = trimmed;
                    bool ok = String.Equals(trimmed, "OK", StringComparison.OrdinalIgnoreCase)
                        || String.Equals(trimmed, "SUCCESS", StringComparison.OrdinalIgnoreCase)
                        || String.Equals(trimmed, "TRUE", StringComparison.OrdinalIgnoreCase)
                        || String.Equals(trimmed, "200", StringComparison.OrdinalIgnoreCase)
                        || String.Equals(trimmed, "0200", StringComparison.OrdinalIgnoreCase)
                        || String.Equals(trimmed, "0", StringComparison.OrdinalIgnoreCase);
                    if (!ok) {
                        AddError(report, "ErrPkgStatusFail", "Response returned failure status=" + trimmed, trimmed);
                    }
                }
            }
        }

        private static void InspectTokenPackageObject(JsonObject root, bool isProtection, bool isKds, string entryPrefix, InspectedPackageReport report)
        {
            if (isKds) {
                string kdsVin = GetStringIgnoreCase(root, "VIN17");
                if (String.IsNullOrWhiteSpace(kdsVin)) {
                    AddError(report, "ErrPkgTokenVinMissing", "Token response is missing VIN17.");
                } else {
                    ValidateKdsVin17(kdsVin, report);
                }
                int kdsId;
                if (!TryResolveKdsId(entryPrefix, root, out kdsId)) {
                    AddError(report, "ErrPkgJsonSchema", "KDS offline response requires a valid numeric KdsId.");
                }
            } else {
                string exactVin = GetExactString(root, "VIN17");
                if (String.IsNullOrWhiteSpace(exactVin)) {
                    AddError(report, "ErrPkgTokenVinMissing", "Token response is missing VIN17.");
                } else {
                    RecordPackageVin(report, exactVin.ToUpperInvariant(), false);
                }
                if (HasWrongCaseKey(root, "MessageFormatVersion") || HasWrongCaseKey(root, "Status") || HasWrongCaseKey(root, "TokenPackage")) {
                    AddError(report, "ErrPkgJsonSchema", "Token response uses invalid root key casing.");
                    return;
                }
            }

            JsonNode verNode = root["MessageFormatVersion"];
            long? verNum = verNode != null && verNode.Kind == JsonKind.Integer ? verNode.AsInt64() : null;
            if (!verNum.HasValue || (verNum.Value != 1 && verNum.Value != 2) || (isProtection && verNum.Value != 2)) {
                AddError(report, "ErrPkgTokenVersion", "Token response requires valid integer MessageFormatVersion.");
            }
            long ver = verNum.HasValue ? verNum.Value : 2;

            JsonObject statusObj = root["Status"] as JsonObject;
            JsonNode overallNode = statusObj != null ? statusObj["Overall"] : null;
            long? overallNum = overallNode != null && overallNode.Kind == JsonKind.Integer ? overallNode.AsInt64() : null;
            if (statusObj == null || !overallNum.HasValue) {
                AddError(report, "ErrPkgTokenStatusOverall", "Token response requires Status object with integer Overall.");
            } else {
                report.OverallStatus = overallNum.Value.ToString(CultureInfo.InvariantCulture);
                if (overallNum.Value != 0) {
                    AddWarning(report, "WarnPkgNonZeroOverall", "Nonzero status " + overallNum.Value.ToString(CultureInfo.InvariantCulture), overallNum.Value.ToString(CultureInfo.InvariantCulture));
                }
                JsonNode detailedNode = statusObj["Detailed"];
                JsonArray detailedArr = detailedNode as JsonArray;
                if (detailedNode == null) {
                    if (!isKds || isProtection || overallNum.Value == 0) {
                        AddError(report, "ErrPkgTokenStatusOverall", "Token response Status requires Detailed array.");
                    }
                } else if (detailedArr == null) {
                    AddError(report, "ErrPkgTokenStatusOverall", "Token response Status.Detailed must be an array.");
                } else {
                    for (int d = 0; d < detailedArr.Count; d++) {
                        JsonObject detail = detailedArr[d] as JsonObject;
                        if (detail == null) {
                            AddError(report, "ErrPkgTokenStatusOverall", "Token response Status.Detailed entry is invalid.");
                            break;
                        }
                        string dFeat = GetExactString(detail, "Feature");
                        long featNum;
                        if (String.IsNullOrEmpty(dFeat) || !TryDecodeRuntimeNumber(dFeat, Int64.MaxValue, out featNum)) {
                            AddError(report, "ErrPkgTokenStatusOverall", "Token response Status.Detailed entry has invalid Feature.");
                            break;
                        }
                        JsonNode dSt = detail[ver == 1 ? "Status" : "StatusCode"];
                        if (dSt == null || dSt.Kind != JsonKind.Integer) {
                            AddError(report, "ErrPkgTokenStatusOverall", "Token response Status.Detailed entry has invalid status code.");
                            break;
                        }
                        if (isProtection) {
                            JsonNode dAddr = detail["DiagnosisAddress"];
                            long addrNum;
                            if (dAddr != null && dAddr.Kind != JsonKind.Null &&
                                (dAddr.Kind != JsonKind.String || !TryDecodeRuntimeNumber(dAddr.AsString(), Int32.MaxValue, out addrNum) || addrNum != 0)) {
                                AddError(report, "ErrPkgTokenStatusOverall", "Protection detail DiagnosisAddress must be vehicle-level.");
                                break;
                            }
                        }
                    }
                }
            }

            JsonArray pkg = root["TokenPackage"] as JsonArray;
            if (pkg == null) {
                AddError(report, "ErrPkgTokenNoPkg", "Response is missing TokenPackage array.");
                return;
            }

            if (pkg.Count == 0 && (isProtection || !overallNum.HasValue || overallNum.Value == 0)) {
                AddError(report, "ErrPkgTokenEmptyPkg", "TokenPackage array is empty.");
                return;
            }

            HashSet<string> seenTargets = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < pkg.Count; i++) {
                string oneBased = (i + 1).ToString(CultureInfo.InvariantCulture);
                JsonObject tok = pkg[i] as JsonObject;
                if (tok == null) {
                    AddError(report, "ErrPkgTokenItemInvalid", String.Format(CultureInfo.InvariantCulture, "TokenPackage item #{0} is not a JSON object.", oneBased), oneBased);
                    continue;
                }
                string feat = GetExactString(tok, "Feature");
                long featNum;
                if (String.IsNullOrEmpty(feat)) {
                    AddError(report, "ErrPkgTokenMissingFeature", String.Format(CultureInfo.InvariantCulture, "TokenPackage item #{0} is missing Feature.", oneBased), oneBased);
                    continue;
                }
                if (!TryDecodeRuntimeNumber(feat, Int64.MaxValue, out featNum)) {
                    AddError(report, "ErrPkgTokenItemInvalid", String.Format(CultureInfo.InvariantCulture, "TokenPackage item #{0} has invalid Feature.", oneBased), oneBased);
                    continue;
                }

                string displayAddr = null;
                string canonAddr = "*";
                bool itemValid = true;

                if (isProtection) {
                    JsonNode pAddr = tok["DiagnosisAddress"];
                    if (pAddr != null && (pAddr.Kind != JsonKind.String || pAddr.AsString() != String.Empty)) {
                        itemValid = false;
                    }
                } else if (ver == 1) {
                    JsonNode daNode = tok["DiagAddr"];
                    if (daNode != null && daNode.Kind != JsonKind.Null) {
                        long? daVal = daNode.Kind == JsonKind.Integer ? daNode.AsInt64() : null;
                        if (!daVal.HasValue || daVal.Value < 0 || daVal.Value > Int32.MaxValue) {
                            itemValid = false;
                        } else {
                            canonAddr = daVal.Value.ToString(CultureInfo.InvariantCulture);
                            displayAddr = "0x" + daVal.Value.ToString("X2", CultureInfo.InvariantCulture);
                        }
                    }
                } else {
                    JsonNode daNode = tok["DiagnosisAddress"];
                    if (daNode != null) {
                        if (daNode.Kind != JsonKind.String) {
                            itemValid = false;
                        } else {
                            string s = daNode.AsString();
                            if (!String.IsNullOrEmpty(s)) {
                                long daNum;
                                if (!TryDecodeRuntimeNumber(s, Int32.MaxValue, out daNum)) {
                                    itemValid = false;
                                } else {
                                    canonAddr = daNum.ToString(CultureInfo.InvariantCulture);
                                    displayAddr = s;
                                }
                            }
                        }
                    }
                }

                if (ver == 1) {
                    string tid = GetExactString(tok, "TokenID");
                    string twc = GetExactString(tok, "TokenWithCert");
                    if (String.IsNullOrWhiteSpace(tid) || String.IsNullOrWhiteSpace(twc)) itemValid = false;
                } else {
                    string tid = GetExactString(tok, "TokenId");
                    string traw = GetExactString(tok, "TokenRaw");
                    string scert = GetExactString(tok, "SigningCert");
                    if (String.IsNullOrWhiteSpace(tid) || String.IsNullOrWhiteSpace(traw) || String.IsNullOrWhiteSpace(scert) || scert.Length < 2) {
                        itemValid = false;
                    }
                }

                string canonicalKey = featNum.ToString(CultureInfo.InvariantCulture) + ":" + canonAddr;
                if (!seenTargets.Add(canonicalKey)) itemValid = false;

                if (!itemValid) {
                    AddError(report, "ErrPkgTokenItemInvalid", String.Format(CultureInfo.InvariantCulture, "TokenPackage item #{0} is invalid or incomplete.", oneBased), oneBased);
                }

                report.TargetIds.Add(String.IsNullOrEmpty(displayAddr) ? feat : (displayAddr + ":" + feat));
                report.ItemCount++;
            }
        }

        private static void InspectZipBytes(byte[] bytes, InspectedPackageReport report, DateTime utcNow)
        {
            MemoryStream ms = new MemoryStream(bytes, false);
            try {
                using (ZipArchive archive = new ZipArchive(ms, ZipArchiveMode.Read, false)) {
                    if (archive.Entries.Count == 0) {
                        AddError(report, "ErrPkgZipEmpty", "ZIP archive is empty.");
                        return;
                    }

                    bool archiveHasNcd = false;
                    bool archiveHasFscLike = false;
                    bool archiveHasJson = false;
                    for (int i = 0; i < archive.Entries.Count; i++) {
                        string prePath = archive.Entries[i].FullName ?? string.Empty;
                        if (prePath.EndsWith(".ncd", StringComparison.OrdinalIgnoreCase)) archiveHasNcd = true;
                        else if (prePath.EndsWith(".fsc", StringComparison.OrdinalIgnoreCase) ||
                                 prePath.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                                 prePath.EndsWith(".der", StringComparison.OrdinalIgnoreCase) ||
                                 prePath.EndsWith(".cer", StringComparison.OrdinalIgnoreCase) ||
                                 prePath.EndsWith(".crt", StringComparison.OrdinalIgnoreCase)) archiveHasFscLike = true;
                        else if (prePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) archiveHasJson = true;
                    }

                    int entryLimit = archiveHasNcd ? MaxZipEntriesNcd : (archiveHasFscLike && !archiveHasJson ? MaxZipEntriesFsc : MaxZipEntriesKds);
                    if (archive.Entries.Count > entryLimit) {
                        AddError(report, "ErrPkgZipTooMany", String.Format(CultureInfo.InvariantCulture, "ZIP archive exceeds maximum entry count ({0}).", entryLimit), entryLimit.ToString(CultureInfo.InvariantCulture));
                        return;
                    }

                    bool allowDoubleZipTotal = archiveHasNcd || (archiveHasFscLike && !archiveHasJson);
                    bool allowShortArchiveVin = archiveHasFscLike && !archiveHasJson;
                    long maxZipTotalBytes = allowDoubleZipTotal ? MaxZipTotalNcdFscBytes : MaxPayloadBytes;
                    string maxZipTotalMbArg = ((int)(maxZipTotalBytes / (1024L * 1024L))).ToString(CultureInfo.InvariantCulture);

                    long totalBytes = 0;
                    List<string> jsonEntries = new List<string>();
                    List<string> ncdEntries = new List<string>();
                    HashSet<string> seenNcdNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    bool seenNcdJson = false;
                    HashSet<int> seenKdsIds = new HashSet<int>();
                    List<KeyValuePair<byte[], byte[]>> zipFscPayloads = new List<KeyValuePair<byte[], byte[]>>();
                    List<byte[]> zipCerts = new List<byte[]>();
                    bool hasFpXml = false;
                    int fscCount = 0;

                    for (int i = 0; i < archive.Entries.Count; i++) {
                        ZipArchiveEntry entry = archive.Entries[i];
                        string normalizedPath = entry.FullName;

                        string pathError;
                        if (!TryValidateSafeZipEntryPath(normalizedPath, out pathError)) {
                            string badEntryDisplay = SafeGetFileName(normalizedPath);
                            if (String.IsNullOrEmpty(badEntryDisplay)) {
                                badEntryDisplay = SafeGetFileName(normalizedPath.TrimEnd('/', '\\'));
                            }
                            if (String.IsNullOrEmpty(badEntryDisplay)) {
                                badEntryDisplay = "/";
                            }
                            AddError(report, "ErrPkgZipEntryPath", pathError + " (" + normalizedPath + ")", badEntryDisplay);
                            return;
                        }

                        if (normalizedPath.EndsWith("/", StringComparison.Ordinal) ||
                            normalizedPath.EndsWith("\\", StringComparison.Ordinal)) {
                            continue;
                        }

                        if (entry.Length < 0 || entry.Length > MaxPayloadBytes) {
                            AddError(report, "ErrPkgZipEntryTooLarge", "ZIP entry exceeds 16 MB limit: " + normalizedPath, SafeGetFileName(normalizedPath));
                            return;
                        }
                        if (totalBytes + entry.Length > maxZipTotalBytes) {
                            AddError(report, "ErrPkgZipTotalTooLarge", String.Format(CultureInfo.InvariantCulture, "ZIP total uncompressed size exceeds {0} MB limit.", maxZipTotalMbArg), maxZipTotalMbArg);
                            return;
                        }

                        byte[] entryData;
                        using (Stream es = entry.Open()) {
                            long remaining = maxZipTotalBytes - totalBytes;
                            if (remaining < 0) remaining = 0;
                            if (!TryReadBoundedStream(es, (int)Math.Min(MaxPayloadBytes, remaining), out entryData)) {
                                if (remaining < MaxPayloadBytes) {
                                    AddError(report, "ErrPkgZipTotalTooLarge", String.Format(CultureInfo.InvariantCulture, "ZIP total uncompressed size exceeds {0} MB limit.", maxZipTotalMbArg), maxZipTotalMbArg);
                                } else {
                                    AddError(report, "ErrPkgZipEntryTooLarge", "ZIP entry exceeds 16 MB limit: " + normalizedPath, SafeGetFileName(normalizedPath));
                                }
                                return;
                            }
                            totalBytes += entryData.Length;
                        }

                        string fileName = SafeGetFileName(normalizedPath);
                        string ext = SafeGetExtension(fileName).ToLowerInvariant();

                        if (ext == ".ncd") {
                            report.Kind = InspectedPackageKind.SecureCodingNcdZip;
                            ExtractZipPathVin(normalizedPath, report, false);
                            if (!seenNcdNames.Add(fileName)) {
                                AddError(report, "ErrPkgZipInvalid", "Duplicate .ncd entry in archive: " + fileName);
                            } else if (entryData.Length == 0) {
                                AddError(report, "ErrPkgZipEmptyNcd", "Empty .ncd file in archive: " + normalizedPath, fileName);
                            } else {
                                ncdEntries.Add(fileName);
                                report.TargetIds.Add(fileName);
                                report.ItemCount++;
                            }
                        } else if (archiveHasNcd && ext == ".xml" && fileName.IndexOf("fp", StringComparison.OrdinalIgnoreCase) >= 0) {
                            hasFpXml = true;
                            ValidateXmlStructureOnly(entryData, normalizedPath, report);
                        } else if (archiveHasNcd && fileName.IndexOf("vpc", StringComparison.OrdinalIgnoreCase) >= 0) {
                            string vpcText;
                            if (TryDecodeUtf8Strict(entryData, normalizedPath, report, out vpcText)) {
                                if (!IsValidVpcText(vpcText.Trim())) {
                                    AddError(report, "ErrPkgScItemInvalid", "Invalid vpc payload in NCD archive: " + normalizedPath, "1");
                                }
                            }
                        } else if (ext == ".json") {
                            if (archiveHasNcd) {
                                if (seenNcdJson) {
                                    AddError(report, "ErrPkgZipInvalid", "Multiple JSON files in NCD archive.");
                                    continue;
                                }
                                seenNcdJson = true;
                            }
                            ExtractZipPathVin(normalizedPath, report, allowShortArchiveVin);
                            jsonEntries.Add(normalizedPath);
                            InspectJsonEntryInZip(entryData, normalizedPath, report, utcNow, archiveHasNcd ? null : seenKdsIds);
                        } else if (archiveHasNcd) {
                            AddError(report, "ErrPkgZipUnknownEntry", "Unsupported file in NCD archive: " + fileName, fileName);
                        } else if (ext == ".xml") {
                            ExtractZipPathVin(normalizedPath, report, true);
                            fscCount++;
                            string xmlText;
                            if (TryDecodeUtf8Strict(entryData, normalizedPath, report, out xmlText)) {
                                InspectXmlText(xmlText, report, utcNow);
                            }
                        } else if (ext == ".fsc") {
                            ExtractZipPathVin(normalizedPath, report, true);
                            fscCount++;
                            if (report.Kind == InspectedPackageKind.Unknown) report.Kind = InspectedPackageKind.FscSwt;
                            int binAppNo, binUpgIdx;
                            byte[] unsignedData, sig;
                            InspectBinaryFsc(entryData, report, out binAppNo, out binUpgIdx, out unsignedData, out sig);
                            if (unsignedData != null && sig != null) {
                                zipFscPayloads.Add(new KeyValuePair<byte[], byte[]>(unsignedData, sig));
                            }
                        } else if (ext == ".cer" || ext == ".der" || ext == ".crt") {
                            if (report.Kind == InspectedPackageKind.Unknown) report.Kind = InspectedPackageKind.FscSwt;
                            if (AddCertificateBytes(entryData, fileName, report, utcNow, false)) {
                                zipCerts.Add(entryData);
                            }
                        }
                    }

                    if (zipFscPayloads.Count > 0) {
                        if (zipCerts.Count == 0) {
                            AddError(report, "ErrPkgFscNeedCert", "Binary .fsc in archive requires a companion certificate (.der/.cer/.crt).");
                        } else {
                            for (int i = 0; i < zipFscPayloads.Count; i++) {
                                if (!MatchesAnyFscCert(zipFscPayloads[i].Key, zipFscPayloads[i].Value, zipCerts)) {
                                    AddError(report, "ErrPkgFscBadSig", "FSC RSA-MD5 signature failed verification against archive certificate.");
                                    break;
                                }
                            }
                        }
                    }

                    if (report.Kind == InspectedPackageKind.SecureCodingNcdZip) {
                        if (!hasFpXml) {
                            AddWarning(report, "WarnPkgNoFpXml", "Precomputed .ncd archive does not contain fp.xml.");
                        }
                        if (ncdEntries.Count == 0 && report.Errors.Count == 0) {
                            AddError(report, "ErrPkgZipNoNcd", "Archive contains no valid .ncd payloads.");
                        }
                    } else if (jsonEntries.Count > 1 && report.Kind == InspectedPackageKind.SfaToken) {
                        report.Kind = InspectedPackageKind.KdsOffline;
                    } else if (jsonEntries.Count == 0 && ncdEntries.Count == 0 && fscCount == 0 && report.Certificates.Count == 0 && report.Errors.Count == 0) {
                        AddError(report, "ErrPkgZipNoFiles", "ZIP archive contains no recognized response files.");
                    }
                }
            }
            catch (InvalidDataException ex) {
                AddError(report, "ErrPkgZipInvalid", "Invalid ZIP archive: " + ex.Message);
            }
            catch (ArgumentException ex) {
                AddError(report, "ErrPkgZipInvalid", "Invalid ZIP entry path: " + ex.Message);
            }
            finally {
                ms.Dispose();
            }
        }

        private static void InspectJsonEntryInZip(byte[] entryData, string entryPath, InspectedPackageReport report, DateTime utcNow, HashSet<int> seenKdsIds)
        {
            string text;
            if (!TryDecodeUtf8Strict(entryData, entryPath, report, out text)) return;
            JsonObject obj;
            try {
                obj = StrictJson.ParseObject(text);
            }
            catch (Exception ex) {
                AddError(report, "ErrPkgJsonInvalid", "Invalid JSON in " + entryPath + ": " + ex.Message);
                return;
            }
            if (seenKdsIds != null && LooksLikeKdsObject(obj, entryPath)) {
                int kdsId;
                if (TryResolveKdsId(entryPath, obj, out kdsId) && !seenKdsIds.Add(kdsId)) {
                    AddError(report, "ErrPkgZipInvalid", "Duplicate KDS ID in archive: 0x" + kdsId.ToString("X2", CultureInfo.InvariantCulture));
                }
            }
            InspectJsonObject(obj, report, utcNow, entryPath);
        }

        private static void ValidateXmlStructureOnly(byte[] xmlBytes, string entryPath, InspectedPackageReport report)
        {
            string xmlText;
            if (!TryDecodeUtf8Strict(xmlBytes, entryPath, report, out xmlText)) return;
            XmlReaderSettings settings = CreateSafeXmlSettings();
            try {
                using (XmlReader reader = XmlReader.Create(new StringReader(xmlText), settings)) {
                    while (reader.Read()) { }
                }
            }
            catch (Exception ex) {
                AddError(report, "ErrPkgXmlInvalid", "Invalid or unsafe XML in " + entryPath + ": " + ex.Message);
            }
        }

        private static void InspectBlankRescueObject(JsonObject root, InspectedPackageReport report)
        {
            BlankRescueProfile profile;
            string errCode;
            string errMsg;
            if (!BlankRescueProfile.TryParseObject(root, out profile, out errCode, out errMsg)) {
                AddError(report, String.IsNullOrEmpty(errCode) ? "ErrPkgJsonSchema" : errCode, errMsg);
                return;
            }
            RecordPackageVin(report, profile.Vin17, false);
            report.OverallStatus = "OK";
            IList<int> addrs = profile.ResolveEffectiveEcuAddresses();
            report.ItemCount += addrs.Count > 0 ? addrs.Count : 1;
            string modelTag = profile.Series + "/" + profile.TypeKey;
            if (!report.TargetIds.Contains(modelTag)) report.TargetIds.Add(modelTag);
            if (!report.TargetIds.Contains(profile.BuildILevel)) report.TargetIds.Add(profile.BuildILevel);
            for (int i = 0; i < addrs.Count && i < 8; i++) {
                string hex = BlankRescueProfile.FormatDiagAddressHex(addrs[i]);
                if (!report.TargetIds.Contains(hex)) report.TargetIds.Add(hex);
            }
        }

        private static void InspectXmlText(string xmlText, InspectedPackageReport report, DateTime utcNow)
        {
            string rootLocalName;
            if (OfflineVehicleOrderParser.IsVehicleOrderXmlRoot(xmlText, out rootLocalName)) {
                if (report.Kind == InspectedPackageKind.Unknown) report.Kind = InspectedPackageKind.VehicleOrderXml;
                OfflineVehicleOrderData vo;
                string errCode;
                string errMsg;
                if (!OfflineVehicleOrderParser.TryParseXml(xmlText, out vo, out errCode, out errMsg)) {
                    AddError(report, String.IsNullOrEmpty(errCode) ? "ErrVoInvalid" : errCode, errMsg);
                    return;
                }
                if (!String.IsNullOrEmpty(vo.Vin17)) {
                    RecordPackageVin(report, vo.Vin17, false);
                }
                report.OverallStatus = "OK";
                report.ItemCount += vo.Options.Count > 0 ? vo.Options.Count : 1;
                string modelTag = vo.Series + "/" + vo.TypeKey;
                if (!report.TargetIds.Contains(modelTag)) report.TargetIds.Add(modelTag);
                string zeitTag = "#" + vo.Zeitkriterium;
                if (!report.TargetIds.Contains(zeitTag)) report.TargetIds.Add(zeitTag);
                if (vo.Options.Count > 0) {
                    string saTag = "SA:" + vo.Options.Count.ToString(CultureInfo.InvariantCulture);
                    if (!report.TargetIds.Contains(saTag)) report.TargetIds.Add(saTag);
                }
                return;
            }

            if (report.Kind == InspectedPackageKind.Unknown) report.Kind = InspectedPackageKind.FscSwt;

            XmlReaderSettings settings = CreateSafeXmlSettings();
            string appNo = null;
            string upgIdx = null;
            string lastAppNo = null;
            string lastUpgIdx = null;
            int foundFscNodes = 0;
            List<string> xmlTargets = new List<string>();
            List<KeyValuePair<byte[], byte[]>> xmlFscs = new List<KeyValuePair<byte[], byte[]>>();
            List<byte[]> xmlCerts = new List<byte[]>();

            try {
                string currentElement = null;
                StringBuilder textBuf = new StringBuilder();
                using (XmlReader reader = XmlReader.Create(new StringReader(xmlText), settings)) {
                    while (reader.Read()) {
                        if (reader.NodeType == XmlNodeType.Element) {
                            currentElement = reader.IsEmptyElement ? null : reader.LocalName;
                            textBuf.Length = 0;
                        } else if (reader.NodeType == XmlNodeType.Text || reader.NodeType == XmlNodeType.CDATA) {
                            if (currentElement != null) textBuf.Append(reader.Value);
                        } else if (reader.NodeType == XmlNodeType.EndElement) {
                            if (currentElement != null) {
                                string elemName = currentElement;
                                string val = textBuf.ToString().Trim();
                                currentElement = null;
                                textBuf.Length = 0;

                                if (String.Equals(elemName, "applicationNo", StringComparison.OrdinalIgnoreCase) ||
                                    String.Equals(elemName, "appNo", StringComparison.OrdinalIgnoreCase)) {
                                    CollectXmlFscTarget(ref appNo, ref upgIdx, xmlTargets);
                                    appNo = val;
                                    lastAppNo = val;
                                    lastUpgIdx = null;
                                } else if (String.Equals(elemName, "upgradeIndex", StringComparison.OrdinalIgnoreCase)) {
                                    upgIdx = val;
                                    lastUpgIdx = val;
                                    CollectXmlFscTarget(ref appNo, ref upgIdx, xmlTargets);
                                } else if (String.Equals(elemName, "vin", StringComparison.OrdinalIgnoreCase) ||
                                           String.Equals(elemName, "vin17", StringComparison.OrdinalIgnoreCase) ||
                                           String.Equals(elemName, "vinLong", StringComparison.OrdinalIgnoreCase) ||
                                           String.Equals(elemName, "vinShort", StringComparison.OrdinalIgnoreCase) ||
                                           String.Equals(elemName, "vin7", StringComparison.OrdinalIgnoreCase)) {
                                    RecordXmlVin(val, report);
                                } else if (String.Equals(elemName, "fsc", StringComparison.OrdinalIgnoreCase)) {
                                    byte[] fscBytes;
                                    if (TryDecodeBase64(val, out fscBytes) && fscBytes.Length > 0) {
                                        foundFscNodes++;
                                        int binAppNo, binUpgIdx;
                                        byte[] unsignedData, sig;
                                        InspectBinaryFsc(fscBytes, report, out binAppNo, out binUpgIdx, out unsignedData, out sig);
                                        if (unsignedData != null && sig != null) {
                                            xmlFscs.Add(new KeyValuePair<byte[], byte[]>(unsignedData, sig));
                                        }
                                        if (binAppNo >= 0 && !String.IsNullOrEmpty(lastAppNo)) {
                                            int xmlApp;
                                            if (TryParseHexInt(lastAppNo, out xmlApp) && xmlApp != binAppNo) {
                                                AddError(report, "ErrPkgXmlAppMismatch", String.Format(CultureInfo.InvariantCulture,
                                                    "XML applicationNo ({0}) does not match binary <fsc> AppNo (0x{1:X4}).", lastAppNo, binAppNo),
                                                    lastAppNo, String.Format(CultureInfo.InvariantCulture, "0x{0:X4}", binAppNo));
                                            }
                                        }
                                        if (binUpgIdx >= 0 && !String.IsNullOrEmpty(lastUpgIdx)) {
                                            int xmlUpg;
                                            if (TryParseHexInt(lastUpgIdx, out xmlUpg) && xmlUpg != binUpgIdx) {
                                                AddError(report, "ErrPkgXmlUiMismatch", String.Format(CultureInfo.InvariantCulture,
                                                    "XML upgradeIndex ({0}) does not match binary <fsc> UpgradeIndex (0x{1:X4}).", lastUpgIdx, binUpgIdx),
                                                    lastUpgIdx, String.Format(CultureInfo.InvariantCulture, "0x{0:X4}", binUpgIdx));
                                            }
                                        }
                                        lastAppNo = null;
                                        lastUpgIdx = null;
                                    } else {
                                        AddError(report, "ErrPkgFscInvalid", "Invalid or empty Base64 in <fsc> element.");
                                    }
                                } else if (String.Equals(elemName, "fscCert", StringComparison.OrdinalIgnoreCase) ||
                                           String.Equals(elemName, "sigCert", StringComparison.OrdinalIgnoreCase) ||
                                           String.Equals(elemName, "certificate", StringComparison.OrdinalIgnoreCase)) {
                                    if (!String.IsNullOrEmpty(val)) {
                                        byte[] certBytes;
                                        if (TryDecodeBase64(val, out certBytes) && certBytes.Length > 0) {
                                            if (AddCertificateBytes(certBytes, "fsc", report, utcNow, false)) {
                                                xmlCerts.Add(certBytes);
                                            }
                                        } else {
                                            report.CertValidity = MergeCertState(report.CertValidity, CertValidityState.Invalid);
                                            AddError(report, "ErrPkgCertInvalid", "Invalid Base64 certificate in FSC XML.", "fsc");
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch (XmlException ex) {
                AddError(report, "ErrPkgXmlInvalid", "XML rejected (syntax or prohibited DTD): " + ex.Message);
                return;
            }
            catch (Exception ex) {
                AddError(report, "ErrPkgXmlInvalid", "XML inspection failed: " + ex.Message);
                return;
            }

            CollectXmlFscTarget(ref appNo, ref upgIdx, xmlTargets);
            for (int i = 0; i < xmlTargets.Count; i++) {
                if (!report.TargetIds.Contains(xmlTargets[i])) report.TargetIds.Add(xmlTargets[i]);
            }

            if (foundFscNodes == 0) {
                AddError(report, "ErrPkgFscInvalid", "XML does not contain a valid <fsc> element.");
                return;
            }

            if (xmlFscs.Count > 0 && xmlCerts.Count > 0) {
                for (int i = 0; i < xmlFscs.Count; i++) {
                    if (!MatchesAnyFscCert(xmlFscs[i].Key, xmlFscs[i].Value, xmlCerts)) {
                        AddError(report, "ErrPkgFscBadSig", "FSC RSA-MD5 signature failed verification against XML certificate.");
                        break;
                    }
                }
            }
        }

        private static void RecordXmlVin(string rawVal, InspectedPackageReport report)
        {
            if (String.IsNullOrWhiteSpace(rawVal)) return;
            RecordPackageVin(report, rawVal.Trim().ToUpperInvariant(), true);
        }

        private static bool TryParseHexInt(string raw, out int value)
        {
            value = 0;
            if (String.IsNullOrWhiteSpace(raw)) return false;
            string s = raw.Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s.Substring(2);
            return Int32.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        }

        private static void CollectXmlFscTarget(ref string appNo, ref string upgIdx, List<string> xmlTargets)
        {
            if (String.IsNullOrEmpty(appNo)) return;
            int aNum, uNum;
            string id;
            if (TryParseHexInt(appNo, out aNum) && !String.IsNullOrEmpty(upgIdx) && TryParseHexInt(upgIdx, out uNum)) {
                id = String.Format(CultureInfo.InvariantCulture, "0x{0:X4}/0x{1:X4}", aNum, uNum);
            } else {
                id = appNo + (String.IsNullOrEmpty(upgIdx) ? string.Empty : ("/" + upgIdx));
            }
            if (!xmlTargets.Contains(id)) xmlTargets.Add(id);
            appNo = null;
            upgIdx = null;
        }

        private static void InspectBinaryFsc(byte[] data, InspectedPackageReport report, out int parsedAppNo, out int parsedUpgIdx, out byte[] unsignedData, out byte[] signature)
        {
            parsedAppNo = -1;
            parsedUpgIdx = -1;
            unsignedData = null;
            signature = null;
            if (report.Kind == InspectedPackageKind.Unknown) report.Kind = InspectedPackageKind.FscSwt;
            const int MinimalSize = 179;
            const int SignatureSize = 128;

            if (data == null || data.Length < MinimalSize) {
                AddError(report, "ErrPkgFscTooShort", "Binary FSC payload is shorter than minimum valid size (179 bytes).");
                return;
            }

            int appNo = (data[2] << 8) | data[3];
            int upgIdx = (data[4] << 8) | data[5];
            parsedAppNo = appNo;
            parsedUpgIdx = upgIdx;
            int pos = 14;
            byte reqIdType = data[pos];
            int reqIdLen;
            if (reqIdType == 0 || reqIdType == 3) reqIdLen = 4;
            else if (reqIdType == 1) reqIdLen = 2;
            else if (reqIdType == 2) reqIdLen = 5;
            else {
                AddError(report, "ErrPkgFscInvalid", "Binary FSC has unsupported request ID type.");
                return;
            }

            pos = 23 + reqIdLen;
            if (pos >= data.Length) {
                AddError(report, "ErrPkgFscInvalid", "Binary FSC truncated before VIN field.");
                return;
            }

            byte individType = data[pos++];
            int vinLen = individType == 0 ? 0 : (individType == 1 ? 7 : (individType == 2 ? 17 : -1));
            if (vinLen < 0 || pos + vinLen >= data.Length) {
                AddError(report, "ErrPkgFscInvalid", "Binary FSC has invalid individualization/VIN block.");
                return;
            }

            string fscVin = vinLen > 0 ? Encoding.ASCII.GetString(data, pos, vinLen).Trim('\0', ' ') : string.Empty;
            pos += vinLen;

            while (pos < data.Length && data[pos] != 0) {
                do {
                    pos++;
                    if (pos >= data.Length) {
                        AddError(report, "ErrPkgFscInvalid", "Binary FSC truncated inside validity block.");
                        return;
                    }
                    int condLen = data[pos++];
                    if (condLen > 0) pos += condLen;
                    if (pos >= data.Length) {
                        AddError(report, "ErrPkgFscInvalid", "Binary FSC validity length out of bounds.");
                        return;
                    }
                } while (data[pos] != 0);
                pos++;
            }
            if (pos >= data.Length) {
                AddError(report, "ErrPkgFscInvalid", "Binary FSC missing validity terminator.");
                return;
            }
            pos++;

            if (pos + 8 + 14 > data.Length) {
                AddError(report, "ErrPkgFscInvalid", "Binary FSC truncated before timestamp.");
                return;
            }
            pos += 8;
            int timeLen = data[pos + 12] == 90 ? 14 : 18;
            if (pos + timeLen >= data.Length) {
                AddError(report, "ErrPkgFscInvalid", "Binary FSC timestamp out of bounds.");
                return;
            }
            pos += timeLen;

            while (pos < data.Length && data[pos] != 0) {
                int extHeaderLen = data[pos] & 127;
                int afterHeader = pos + extHeaderLen;
                if (afterHeader >= data.Length) {
                    AddError(report, "ErrPkgFscInvalid", "Binary FSC extension header out of bounds.");
                    return;
                }
                int extDataLen = data[afterHeader];
                int nextPos = afterHeader + extDataLen;
                if (nextPos <= pos || nextPos > data.Length) {
                    AddError(report, "ErrPkgFscInvalid", "Binary FSC extension data out of bounds.");
                    return;
                }
                pos = nextPos;
            }
            if (pos >= data.Length) {
                AddError(report, "ErrPkgFscInvalid", "Binary FSC missing extension terminator.");
                return;
            }
            pos++;

            if (pos + SignatureSize != data.Length) {
                AddError(report, "ErrPkgFscInvalid", "Binary FSC trailing RSA-MD5 signature length mismatch.");
                return;
            }

            signature = new byte[SignatureSize];
            Buffer.BlockCopy(data, pos, signature, 0, SignatureSize);
            unsignedData = new byte[pos];
            Buffer.BlockCopy(data, 0, unsignedData, 0, pos);

            if (!String.IsNullOrEmpty(fscVin)) {
                RecordPackageVin(report, fscVin, true);
            }

            string id = String.Format(CultureInfo.InvariantCulture, "0x{0:X4}/0x{1:X4}", appNo, upgIdx);
            if (!report.TargetIds.Contains(id)) report.TargetIds.Add(id);
            report.ItemCount++;
        }

        private static bool MatchesAnyFscCert(byte[] unsignedData, byte[] signature, List<byte[]> certs)
        {
            for (int i = 0; i < certs.Count; i++) {
                if (VerifyFscRsaMd5Signature(unsignedData, signature, certs[i])) return true;
            }
            return false;
        }

        private static bool VerifyFscRsaMd5Signature(byte[] unsignedData, byte[] signature, byte[] certBytes)
        {
            if (unsignedData == null || signature == null || certBytes == null || certBytes.Length == 0)
                return false;
            try {
                using (X509Certificate2 cert = new X509Certificate2(certBytes)) {
                    System.Security.Cryptography.RSACryptoServiceProvider rsa = cert.PublicKey != null
                        ? (cert.PublicKey.Key as System.Security.Cryptography.RSACryptoServiceProvider)
                        : null;
                    if (rsa == null) return false;
                    string md5Oid = System.Security.Cryptography.CryptoConfig.MapNameToOID("MD5");
                    return rsa.VerifyData(unsignedData, md5Oid, signature);
                }
            }
            catch (Exception) {
                return false;
            }
        }

        private static void InspectX509Bytes(byte[] derBytes, string role, InspectedPackageReport report, DateTime utcNow)
        {
            report.Kind = InspectedPackageKind.X509Certificate;
            AddCertificateBytes(derBytes, role, report, utcNow, false);
            if (report.Certificates.Count > 0) report.ItemCount = report.Certificates.Count;
        }

        private static void AddBase64Certificate(string base64, string role, InspectedPackageReport report, DateTime utcNow)
        {
            byte[] raw;
            if (!TryDecodeBase64(base64, out raw) || raw.Length == 0) {
                AddError(report, "ErrPkgCertInvalid", "Invalid Base64 certificate in " + role + ".", role);
                report.CertValidity = MergeCertState(report.CertValidity, CertValidityState.Invalid);
                return;
            }
            AddCertificateBytes(raw, role, report, utcNow, false);
        }

        private static bool AddCertificateBytes(byte[] raw, string role, InspectedPackageReport report, DateTime utcNow, bool warnOnlyOnFailure)
        {
            try {
                using (X509Certificate2 cert = new X509Certificate2(raw)) {
                    DateTime notBefore = cert.NotBefore.ToUniversalTime();
                    DateTime notAfter = cert.NotAfter.ToUniversalTime();
                    CertValidityState state;
                    if (utcNow < notBefore) {
                        state = CertValidityState.NotYetValid;
                        AddError(report, "ErrPkgCertNotYetValid", String.Format(CultureInfo.InvariantCulture, "Certificate '{0}' is not yet valid (NotBefore={1:yyyy-MM-dd}).", role, notBefore),
                            role, notBefore.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                    } else if (utcNow > notAfter) {
                        state = CertValidityState.Expired;
                        AddError(report, "ErrPkgCertExpired", String.Format(CultureInfo.InvariantCulture, "Certificate '{0}' expired (NotAfter={1:yyyy-MM-dd}).", role, notAfter),
                            role, notAfter.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                    } else if ((notAfter - utcNow).TotalDays <= ExpiryWarningDays) {
                        state = CertValidityState.ExpiringSoon;
                        AddWarning(report, "WarnPkgCertSoon", String.Format(CultureInfo.InvariantCulture, "Certificate '{0}' expires within {1} days ({2:yyyy-MM-dd}).", role, ExpiryWarningDays, notAfter),
                            role, ExpiryWarningDays.ToString(CultureInfo.InvariantCulture), notAfter.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                    } else {
                        state = CertValidityState.Valid;
                    }

                    report.Certificates.Add(new InspectedCertInfo(role, cert.Subject, notBefore, notAfter, state));
                    report.CertValidity = MergeCertState(report.CertValidity, state);
                    return true;
                }
            }
            catch (Exception ex) {
                report.CertValidity = MergeCertState(report.CertValidity, CertValidityState.Invalid);
                if (warnOnlyOnFailure) AddWarning(report, "WarnPkgCertUnparsed", "Could not parse X.509 certificate in " + role + ": " + ex.Message, role);
                else AddError(report, "ErrPkgCertInvalid", "Invalid X.509 certificate in " + role + ": " + ex.Message, role);
                return false;
            }
        }

        private static CertValidityState MergeCertState(CertValidityState current, CertValidityState incoming)
        {
            if (current == CertValidityState.Invalid || incoming == CertValidityState.Invalid) return CertValidityState.Invalid;
            if (current == CertValidityState.Expired || incoming == CertValidityState.Expired) return CertValidityState.Expired;
            if (current == CertValidityState.NotYetValid || incoming == CertValidityState.NotYetValid) return CertValidityState.NotYetValid;
            if (current == CertValidityState.ExpiringSoon || incoming == CertValidityState.ExpiringSoon) return CertValidityState.ExpiringSoon;
            if (incoming == CertValidityState.Valid) return CertValidityState.Valid;
            return current;
        }

        private static InspectedPackageReport FinalizeReport(InspectedPackageReport report, string expectedVin)
        {
            string cleanExpected = expectedVin == null ? string.Empty : expectedVin.Trim().ToUpperInvariant();
            if (!String.IsNullOrEmpty(cleanExpected)) {
                if (String.IsNullOrEmpty(report.Vin)) {
                    if (report.Kind == InspectedPackageKind.VehicleOrderXml) {
                        report.VinMatched = null;
                        AddWarning(report, "WarnPkgVoNoVin", "Vehicle order XML does not contain an embedded VIN.");
                    } else {
                        report.VinMatched = false;
                        AddError(report, "ErrPkgVinMissing", "Expected VIN '" + cleanExpected + "' could not be verified because payload contains no VIN.", cleanExpected);
                    }
                } else {
                    bool allowShort = report.Kind == InspectedPackageKind.FscSwt ||
                                      report.Kind == InspectedPackageKind.IbacActivationCode;
                    bool match = VinMatches(cleanExpected, report.Vin, allowShort);
                    report.VinMatched = match;
                    if (!match) {
                        AddError(report, "ErrPkgVinMismatch", "VIN mismatch: expected " + cleanExpected + ", found " + report.Vin + ".", cleanExpected, report.Vin);
                    }
                }
            } else if (!String.IsNullOrEmpty(report.Vin) && report.Vin != report.Vin.Trim()) {
                AddError(report, "ErrPkgVinMismatch", "VIN contains leading or trailing whitespace: '" + report.Vin + "'.", report.Vin.Trim(), report.Vin);
            }

            report.IsValid = report.Errors.Count == 0 && report.Kind != InspectedPackageKind.Unknown;
            return report;
        }

        private static XmlReaderSettings CreateSafeXmlSettings()
        {
            XmlReaderSettings settings = new XmlReaderSettings();
            settings.DtdProcessing = DtdProcessing.Prohibit;
            settings.XmlResolver = null;
            settings.MaxCharactersInDocument = MaxPayloadBytes;
            settings.IgnoreComments = true;
            settings.IgnoreWhitespace = true;
            return settings;
        }

        private static bool LooksLikeZip(byte[] bytes)
        {
            return bytes.Length >= 4 && bytes[0] == 0x50 && bytes[1] == 0x4B &&
                   ((bytes[2] == 0x03 && bytes[3] == 0x04) || (bytes[2] == 0x05 && bytes[3] == 0x06));
        }

        private static bool TryDecodeUtf8MarkupOrJson(byte[] bytes, out string text)
        {
            text = null;
            if (bytes == null || bytes.Length == 0) return false;
            if (bytes.Length >= 2 && ((bytes[0] == 0xFF && bytes[1] == 0xFE) || (bytes[0] == 0xFE && bytes[1] == 0xFF))) {
                return OfflineVehicleOrderParser.TryDecodeXmlBytes(bytes, out text);
            }
            byte[] clean = StripUtf8Bom(bytes);
            if (clean.Length == 0) return false;
            int idx = 0;
            while (idx < clean.Length && (clean[idx] == 0x20 || clean[idx] == 0x09 || clean[idx] == 0x0D || clean[idx] == 0x0A)) idx++;
            if (idx >= clean.Length) return false;
            byte first = clean[idx];
            if (first != (byte)'{' && first != (byte)'<' && first != (byte)'-') return false;
            try {
                UTF8Encoding strictUtf8 = new UTF8Encoding(false, true);
                text = strictUtf8.GetString(clean);
                string trimmed = text.TrimStart();
                return trimmed.StartsWith("{", StringComparison.Ordinal) ||
                       trimmed.StartsWith("<", StringComparison.Ordinal) ||
                       trimmed.StartsWith("-----BEGIN CERTIFICATE-----", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception) {
                if (first == (byte)'<') {
                    return OfflineVehicleOrderParser.TryDecodeXmlBytes(bytes, out text);
                }
                return false;
            }
        }

        private static bool LooksLikeBinaryFsc(byte[] bytes)
        {
            return bytes.Length >= 179 && bytes[0] >= 0x01 && bytes[0] <= 0x0A && bytes[1] <= 0x10;
        }

        private static byte[] StripUtf8Bom(byte[] data)
        {
            if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF) {
                byte[] clean = new byte[data.Length - 3];
                Buffer.BlockCopy(data, 3, clean, 0, clean.Length);
                return clean;
            }
            return data;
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

        private static bool TryValidateSafeZipEntryPath(string entryPath, out string error)
        {
            error = null;
            if (String.IsNullOrWhiteSpace(entryPath)) {
                error = "ZIP archive contains an empty entry path.";
                return false;
            }
            for (int i = 0; i < entryPath.Length; i++) {
                char ch = entryPath[i];
                if (ch < 0x20 || ch == ':' || ch == '<' || ch == '>' || ch == '"' || ch == '|' || ch == '?' || ch == '*') {
                    error = "ZIP entry path contains invalid character.";
                    return false;
                }
            }
            if (entryPath.StartsWith("/", StringComparison.Ordinal) || entryPath.StartsWith("\\", StringComparison.Ordinal)) {
                error = "ZIP entry path cannot be rooted.";
                return false;
            }
            if (entryPath.IndexOf("..", StringComparison.Ordinal) >= 0) {
                error = "ZIP entry path contains directory traversal (..).";
                return false;
            }
            return true;
        }

        private static bool TryDecodeUtf8Strict(byte[] data, string entryPath, InspectedPackageReport report, out string text)
        {
            text = null;
            try {
                UTF8Encoding strictUtf8 = new UTF8Encoding(false, true);
                text = strictUtf8.GetString(StripUtf8Bom(data));
                return true;
            }
            catch (DecoderFallbackException) {
                AddError(report, "ErrPkgZipBadUtf8", "Invalid UTF-8 encoding in " + entryPath + ".");
                return false;
            }
            catch (ArgumentException ex) {
                AddError(report, "ErrPkgZipBadUtf8", "Invalid UTF-8 encoding in " + entryPath + ": " + ex.Message);
                return false;
            }
        }

        private static void ExtractZipPathVin(string entryPath, InspectedPackageReport report, bool allowShortVin)
        {
            if (String.IsNullOrWhiteSpace(entryPath)) return;
            string[] segs = entryPath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < segs.Length; i++) {
                string seg = segs[i].Trim();
                if (seg.Length != 17 || !IsAlnum17(seg)) continue;
                RecordPackageVin(report, seg.ToUpperInvariant(), allowShortVin);
            }
        }

        private static bool IsAlnum17(string value)
        {
            for (int i = 0; i < value.Length; i++) {
                char c = value[i];
                bool ok = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9');
                if (!ok) return false;
            }
            return true;
        }

        private static string SafeGetFileName(string path)
        {
            if (String.IsNullOrEmpty(path)) return string.Empty;
            int idx = path.LastIndexOfAny(new[] { '/', '\\' });
            string leaf = idx >= 0 ? path.Substring(idx + 1) : path;
            char[] invalid = Path.GetInvalidFileNameChars();
            StringBuilder sb = null;
            for (int i = 0; i < leaf.Length; i++) {
                char ch = leaf[i];
                bool bad = false;
                for (int j = 0; j < invalid.Length; j++) {
                    if (ch == invalid[j]) { bad = true; break; }
                }
                if (bad) {
                    if (sb == null) {
                        sb = new StringBuilder(leaf.Length);
                        sb.Append(leaf, 0, i);
                    }
                    sb.Append('_');
                } else if (sb != null) {
                    sb.Append(ch);
                }
            }
            return sb == null ? leaf : sb.ToString();
        }

        private static string SafeGetExtension(string path)
        {
            string leaf = SafeGetFileName(path);
            if (String.IsNullOrEmpty(leaf)) return string.Empty;
            int dot = leaf.LastIndexOf('.');
            if (dot < 0 || dot == leaf.Length - 1) return string.Empty;
            return leaf.Substring(dot);
        }

        private static bool TryDecodePemCertificate(string pem, out byte[] der)
        {
            der = null;
            const string header = "-----BEGIN CERTIFICATE-----";
            const string footer = "-----END CERTIFICATE-----";
            int start = pem.IndexOf(header, StringComparison.OrdinalIgnoreCase);
            int end = pem.IndexOf(footer, StringComparison.OrdinalIgnoreCase);
            if (start < 0 || end <= start) return false;
            string body = pem.Substring(start + header.Length, end - (start + header.Length));
            return TryDecodeBase64(body, out der);
        }

        private static bool TryDecodeBase64(string text, out byte[] bytes)
        {
            bytes = null;
            if (String.IsNullOrWhiteSpace(text)) return false;
            StringBuilder clean = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++) {
                char c = text[i];
                if (!Char.IsWhiteSpace(c)) clean.Append(c);
            }
            if (clean.Length == 0 || (clean.Length % 4) != 0) return false;
            try {
                bytes = Convert.FromBase64String(clean.ToString());
                return true;
            }
            catch (FormatException) {
                return false;
            }
        }

        private static bool TryDecodeBase64Bounded(string text, int maxDecodedBytes, out byte[] bytes)
        {
            bytes = null;
            if (!TryDecodeBase64(text, out bytes)) return false;
            return bytes != null && bytes.Length <= maxDecodedBytes;
        }

        private static bool IsValidVpcText(string vpc)
        {
            if (vpc.Length > 4096) return false;
            for (int i = 0; i < vpc.Length; i++) {
                if (vpc[i] < 0x20) return false;
            }
            return true;
        }

        private static bool HasWrongCaseKey(JsonObject obj, string exactKey)
        {
            if (obj == null || String.IsNullOrEmpty(exactKey)) return false;
            IList<JsonPropertyEntry> props = obj.Properties();
            for (int i = 0; i < props.Count; i++) {
                string name = props[i].Name;
                if (!String.Equals(name, exactKey, StringComparison.Ordinal) &&
                    String.Equals(name, exactKey, StringComparison.OrdinalIgnoreCase)) {
                    return true;
                }
            }
            return false;
        }

        private static string GetExactString(JsonObject obj, string exactKey)
        {
            if (obj == null || String.IsNullOrEmpty(exactKey)) return null;
            JsonNode node = obj[exactKey];
            return node != null ? node.AsString() : null;
        }

        private static bool TryDecodeRuntimeNumber(string input, long max, out long value)
        {
            value = 0;
            if (String.IsNullOrEmpty(input)) return false;
            try {
                string s = input;
                if (s.StartsWith("+", StringComparison.Ordinal)) s = s.Substring(1);
                int radix = 10;
                if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) { radix = 16; s = s.Substring(2); }
                else if (s.StartsWith("#", StringComparison.Ordinal)) { radix = 16; s = s.Substring(1); }
                else if (s.Length > 1 && s[0] == '0') {
                    bool allOctal = true;
                    for (int i = 1; i < s.Length; i++) {
                        if (s[i] < '0' || s[i] > '7') {
                            allOctal = false;
                            break;
                        }
                    }
                    if (allOctal) {
                        radix = 8;
                        s = s.Substring(1);
                    }
                }
                if (s.Length == 0) return false;
                long parsed = Convert.ToInt64(s, radix);
                if (parsed < 0 || parsed > max) return false;
                value = parsed;
                return true;
            }
            catch (FormatException) { return false; }
            catch (OverflowException) { return false; }
            catch (ArgumentException) { return false; }
        }

        private static bool TryResolveKdsId(string candidateFileName, JsonObject obj, out int kdsId)
        {
            kdsId = -1;
            string leaf = SafeGetFileName(candidateFileName ?? string.Empty);
            if (!String.IsNullOrEmpty(leaf)) {
                System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(
                    leaf, @"KdsId_0x(?<KdsId>\d+)_", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (m.Success) {
                    return Int32.TryParse(m.Groups["KdsId"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out kdsId);
                }
            }
            if (obj != null) {
                string[] idKeys = { "KdsId", "kdsId", "EcuId", "DiagnosisAddress", "DiagAddr" };
                for (int i = 0; i < idKeys.Length; i++) {
                    JsonNode node = GetValueIgnoreCase(obj, idKeys[i]);
                    if (node == null) continue;
                    long? num = node.AsInt64();
                    if (num.HasValue && num.Value >= 0 && num.Value <= 0xFFFF) {
                        string hex = num.Value.ToString("X2", CultureInfo.InvariantCulture);
                        if (IsAsciiDigits(hex) && Int32.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out kdsId)) {
                            return true;
                        }
                        return false;
                    }
                    string raw = node.AsString();
                    if (String.IsNullOrWhiteSpace(raw)) continue;
                    string s = raw.Trim();
                    if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s.Substring(2);
                    if (IsAsciiDigits(s) && Int32.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out kdsId)) {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool IsAsciiDigits(string value)
        {
            if (String.IsNullOrEmpty(value)) return false;
            for (int i = 0; i < value.Length; i++) {
                if (value[i] < '0' || value[i] > '9') return false;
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
                    throw new IOException("Reparse points are not allowed in inspected path: " + current);
                }
                current = Path.GetDirectoryName(current);
            }
        }

        private static void ValidateKdsVin17(string kdsVin, InspectedPackageReport report)
        {
            if (String.IsNullOrEmpty(kdsVin)) return;
            string clean = kdsVin.Trim().ToUpperInvariant();
            if (kdsVin.Length != 17 || !IsAlnum17(kdsVin)) {
                AddError(report, "ErrPkgVinMismatch", "KDS VIN17 must be a 17-character alphanumeric VIN: '" + kdsVin + "'.", clean, kdsVin);
            }
            RecordPackageVin(report, kdsVin.ToUpperInvariant(), false);
        }

        private static void RecordPackageVin(InspectedPackageReport report, string vin, bool allowShortVin)
        {
            if (String.IsNullOrEmpty(vin)) return;
            bool allowShort = allowShortVin ||
                              report.Kind == InspectedPackageKind.FscSwt ||
                              report.Kind == InspectedPackageKind.IbacActivationCode;
            if (String.IsNullOrEmpty(report.Vin)) {
                report.Vin = vin;
            } else if (!VinMatches(report.Vin, vin, allowShort)) {
                AddError(report, "ErrPkgVinConflict", "Conflicting VIN17 values across entries: " + report.Vin + " vs " + vin, report.Vin, vin);
            } else if (vin.Length > report.Vin.Length) {
                report.Vin = vin;
            }
        }

        private static bool VinMatches(string a, string b, bool allowShortVin)
        {
            if (String.IsNullOrEmpty(a) || String.IsNullOrEmpty(b)) return false;
            string left = a.ToUpperInvariant();
            string right = b.ToUpperInvariant();
            if (String.Equals(left, right, StringComparison.Ordinal)) return true;
            if (!allowShortVin) return false;
            if (left.Length == 7 && right.Length == 17) return right.EndsWith(left, StringComparison.Ordinal);
            if (right.Length == 7 && left.Length == 17) return left.EndsWith(right, StringComparison.Ordinal);
            return false;
        }

        private static JsonNode GetValueIgnoreCase(JsonObject obj, string key)
        {
            if (obj == null || String.IsNullOrEmpty(key)) return null;
            IList<JsonPropertyEntry> props = obj.Properties();
            for (int i = 0; i < props.Count; i++) {
                if (String.Equals(props[i].Name, key, StringComparison.OrdinalIgnoreCase)) {
                    return props[i].Value;
                }
            }
            return null;
        }

        private static bool HasAnyKeyIgnoreCase(JsonObject obj, params string[] keys)
        {
            for (int i = 0; i < keys.Length; i++) {
                if (GetValueIgnoreCase(obj, keys[i]) != null) return true;
            }
            return false;
        }

        private static string GetStringIgnoreCase(JsonObject obj, string key)
        {
            JsonNode node = GetValueIgnoreCase(obj, key);
            return node != null ? node.AsString() : null;
        }

        private static string ReadScalarString(JsonNode node)
        {
            if (node == null || node.Kind == JsonKind.Null) return null;
            if (node.Kind == JsonKind.String) return node.AsString();
            if (node.Kind == JsonKind.Integer) {
                long? v = node.AsInt64();
                return v.HasValue ? v.Value.ToString(CultureInfo.InvariantCulture) : null;
            }
            if (node.Kind == JsonKind.Boolean) {
                bool? b = node.AsBoolean();
                return b.HasValue ? (b.Value ? "true" : "false") : null;
            }
            if (node.Kind == JsonKind.Double) {
                JsonValue jv = node as JsonValue;
                if (jv != null && jv.RawValue is double) {
                    return ((double)jv.RawValue).ToString("R", CultureInfo.InvariantCulture);
                }
                return null;
            }
            return null;
        }

        private static string GetFirstNonEmptyString(JsonObject obj, params string[] keys)
        {
            for (int i = 0; i < keys.Length; i++) {
                string val = GetStringIgnoreCase(obj, keys[i]);
                if (!String.IsNullOrWhiteSpace(val)) return val.Trim();
            }
            return null;
        }

        private static string FindScVinIgnoreCase(JsonObject root)
        {
            string[] keys = { "vin17", "vin", "vehicleVin", "vehicleId" };
            for (int i = 0; i < keys.Length; i++) {
                string val = GetStringIgnoreCase(root, keys[i]);
                if (!String.IsNullOrWhiteSpace(val)) return val.Trim();
            }
            return string.Empty;
        }

        private static string FindVinRecursive(JsonNode value)
        {
            JsonObject obj = value as JsonObject;
            if (obj != null) {
                string direct = FindScVinIgnoreCase(obj);
                if (!String.IsNullOrEmpty(direct)) return direct;
                string[] containers = { "ecuValidationResponse", "response", "data", "result", "vehicle", "bindings", "certificates", "certList", "ecus" };
                for (int i = 0; i < containers.Length; i++) {
                    JsonNode child = GetValueIgnoreCase(obj, containers[i]);
                    if (child == null) continue;
                    string nested = FindVinRecursive(child);
                    if (!String.IsNullOrEmpty(nested)) return nested;
                }
            }
            JsonArray arr = value as JsonArray;
            if (arr != null) {
                for (int i = 0; i < arr.Count; i++) {
                    string nested = FindVinRecursive(arr[i]);
                    if (!String.IsNullOrEmpty(nested)) return nested;
                }
            }
            return string.Empty;
        }

        private static bool HasPathWordToken(string path, string token)
        {
            if (String.IsNullOrEmpty(path) || String.IsNullOrEmpty(token)) return false;
            int start = -1;
            for (int i = 0; i <= path.Length; i++) {
                bool isWordChar = i < path.Length && Char.IsLetterOrDigit(path[i]);
                if (isWordChar) {
                    if (start < 0) start = i;
                } else if (start >= 0) {
                    int len = i - start;
                    if (len == token.Length && String.Compare(path, start, token, 0, len, StringComparison.OrdinalIgnoreCase) == 0) {
                        return true;
                    }
                    start = -1;
                }
            }
            return false;
        }

        private static bool LooksLikeKdsObject(JsonObject root, string entryPrefix)
        {
            if (!String.IsNullOrEmpty(entryPrefix) &&
                entryPrefix.IndexOf("kds", StringComparison.OrdinalIgnoreCase) >= 0) {
                return true;
            }
            if (HasAnyKeyIgnoreCase(root, "KdsId", "ComponentTheftProtection", "KdsResponse")) {
                return true;
            }
            JsonArray pkg = GetValueIgnoreCase(root, "TokenPackage") as JsonArray;
            if (pkg != null) {
                for (int i = 0; i < pkg.Count; i++) {
                    JsonObject item = pkg[i] as JsonObject;
                    if (item == null) continue;
                    string tokType = GetFirstNonEmptyString(item, "TokenType", "Category", "KdsType");
                    if (!String.IsNullOrEmpty(tokType) && tokType.IndexOf("kds", StringComparison.OrdinalIgnoreCase) >= 0) {
                        return true;
                    }
                }
            }
            return false;
        }
    }
}
