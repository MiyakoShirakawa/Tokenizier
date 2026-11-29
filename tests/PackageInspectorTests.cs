using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Bridge.IstaManualAuth;

internal static class PackageInspectorTests
{
    private const string TestVin = "WBA12345678901234";
    private const string OtherVin = "WBS99999999999999";
    private static readonly DateTime FixedNow = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
    private static int checks;

    private static void Check(bool condition, string label)
    {
        if (!condition) throw new Exception("FAIL: " + label);
        checks++;
        Console.WriteLine("PASS " + label);
    }

    internal static int Main()
    {
        string tempRoot = Path.Combine(
            Directory.Exists("F:\\") ? "F:\\Temp" : Path.GetTempPath(),
            "PackageInspectorTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);

        try {
            RunSfaAndKdsTests(tempRoot);
            RunSec4DiagCertTests();
            RunSecureCodingTests(tempRoot);
            RunEcuValidationTests();
            RunFscAndXmlTests(tempRoot);
            RunIbacVerificationTests(tempRoot);
            RunSecurityBoundaryTests(tempRoot);
            RunTextMaterializationAndEdgeTests(tempRoot);
            RunVehicleOrderAndBlankRescueTests(tempRoot);
            Console.WriteLine("Total PackageInspector checks passed: " + checks);
            return 0;
        }
        catch (Exception ex) {
            Console.WriteLine("EXCEPTION: " + ex.Message);
            return 1;
        }
        finally {
            try {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
            }
            catch (Exception) { }
        }
    }

    private static void RunSfaAndKdsTests(string tempRoot)
    {
        string sfaJson = "{\"VIN17\":\"" + TestVin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"1\",\"TokenRaw\":\"0xAA\",\"SigningCert\":\"0xBB\"}]}";
        InspectedPackageReport sfa = PackageInspector.InspectText(sfaJson, TestVin, "sfa.json", FixedNow);
        Check(sfa.IsValid && sfa.Kind == InspectedPackageKind.SfaToken && sfa.ItemCount == 1 && sfa.VinMatched == true,
            "SFA JSON valid with VIN match");

        InspectedPackageReport sfaMismatch = PackageInspector.InspectText(sfaJson, OtherVin, "sfa.json", FixedNow);
        Check(!sfaMismatch.IsValid && sfaMismatch.VinMatched == false,
            "SFA JSON rejects VIN mismatch");

        string kdsZip = Path.Combine(tempRoot, "kds-ok.zip");
        CreateZip(kdsZip, new Dictionary<string, byte[]> {
            { "KdsId_0x12_response.json", Encoding.UTF8.GetBytes(sfaJson) },
            { "KdsId_0x40_response.json", Encoding.UTF8.GetBytes(sfaJson.Replace("0x12", "0x40").Replace("0x001A", "0x001B")) }
        });
        InspectedPackageReport kds = PackageInspector.InspectFile(kdsZip, TestVin, FixedNow);
        Check(kds.IsValid && kds.Kind == InspectedPackageKind.KdsOffline && kds.ItemCount == 2 && kds.TargetIds.Count == 2,
            "KDS ZIP with consistent VIN passes and aggregates targets");

        string kdsConflictZip = Path.Combine(tempRoot, "kds-conflict.zip");
        CreateZip(kdsConflictZip, new Dictionary<string, byte[]> {
            { "KdsId_0x12_response.json", Encoding.UTF8.GetBytes(sfaJson) },
            { "KdsId_0x40_response.json", Encoding.UTF8.GetBytes(sfaJson.Replace(TestVin, OtherVin)) }
        });
        InspectedPackageReport kdsBad = PackageInspector.InspectFile(kdsConflictZip, null, FixedNow);
        Check(!kdsBad.IsValid, "KDS ZIP rejects conflicting VINs across entries");

        string noVinTokenJson = "{\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"1\",\"TokenRaw\":\"0xAA\",\"SigningCert\":\"0xBB\"}]}";
        string pathVinOnlyZip = Path.Combine(tempRoot, "kds-path-vin-only.zip");
        CreateZip(pathVinOnlyZip, new Dictionary<string, byte[]> {
            { "WBA12345678901234/KdsId_0x12_response.json", Encoding.UTF8.GetBytes(noVinTokenJson) }
        });
        InspectedPackageReport rPathVinOnly = PackageInspector.InspectFile(pathVinOnlyZip, null, FixedNow);
        Check(!rPathVinOnly.IsValid && rPathVinOnly.ErrorItems.Any(e => e.Code == "ErrPkgTokenVinMissing"),
            "KDS ZIP rejects entry missing VIN17 even when directory name has VIN17");

        string multiMissingVinZip = Path.Combine(tempRoot, "kds-multi-missing-vin.zip");
        CreateZip(multiMissingVinZip, new Dictionary<string, byte[]> {
            { "KdsId_0x12_response.json", Encoding.UTF8.GetBytes(sfaJson) },
            { "KdsId_0x40_response.json", Encoding.UTF8.GetBytes(noVinTokenJson) }
        });
        InspectedPackageReport rMultiMissingVin = PackageInspector.InspectFile(multiMissingVinZip, null, FixedNow);
        Check(!rMultiMissingVin.IsValid && rMultiMissingVin.ErrorItems.Any(e => e.Code == "ErrPkgTokenVinMissing"),
            "KDS ZIP rejects second entry missing VIN17 when first entry has VIN17");

        string kdsNativeZip = Path.Combine(tempRoot, "kds-native.zip");
        CreateZip(kdsNativeZip, new Dictionary<string, byte[]> {
            { "kds_ecu1.json", Encoding.UTF8.GetBytes("{\"VIN17\":\"" + TestVin + "\",\"DiagnosisAddress\":\"0x40\",\"Token\":\"AQID\"}") }
        });
        InspectedPackageReport kdsNative = PackageInspector.InspectFile(kdsNativeZip, TestVin, FixedNow);
        Check(kdsNative.IsValid && kdsNative.Kind == InspectedPackageKind.KdsOffline && kdsNative.TargetIds.Contains("0x40"),
            "KDS ZIP without TokenPackage wrapper passes with KDS filename, payload key, and VIN17");

        string kdsStandaloneResp = "{\"VIN17\":\"" + TestVin + "\",\"MessageFormatVersion\":2,\"Token\":\"AQID\"}";
        InspectedPackageReport rKdsStandalone = PackageInspector.InspectText(kdsStandaloneResp, TestVin, "KdsId_0x12_response.json", FixedNow);
        Check(rKdsStandalone.IsValid && rKdsStandalone.Kind == InspectedPackageKind.KdsOffline,
            "Standalone KdsId_*.json uses SourceName for KdsOffline detection");

        string kdsBareEcuResp = "{\"VIN17\":\"" + TestVin + "\",\"DiagnosisAddress\":\"0x40\",\"Token\":\"AQID\"}";
        InspectedPackageReport rKdsBareEcu = PackageInspector.InspectText(kdsBareEcuResp, TestVin, "kds_ecu1.json", FixedNow);
        Check(rKdsBareEcu.IsValid && rKdsBareEcu.Kind == InspectedPackageKind.KdsOffline && rKdsBareEcu.TargetIds.Contains("0x40"),
            "Standalone kds_ecu1.json passes with SourceName context");

        string protJson = "{\"VIN17\":\"" + TestVin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":\"\",\"TokenId\":\"1\",\"TokenRaw\":\"0xAA\",\"SigningCert\":\"0xBB\"}]}";
        InspectedPackageReport rProt = PackageInspector.InspectText(protJson, TestVin, "protection_resp.json", FixedNow);
        Check(rProt.IsValid && rProt.Kind == InspectedPackageKind.ProgrammingProtection && rProt.TargetIds.Contains("0x001A"),
            "Standalone protection JSON validates vehicle-level token fields without Vehicle: prefix");

        string badProtAddr = "{\"VIN17\":\"" + TestVin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"1\",\"TokenRaw\":\"0xAA\",\"SigningCert\":\"0xBB\"}]}";
        InspectedPackageReport rBadProtAddr = PackageInspector.InspectText(badProtAddr, TestVin, "protection_resp.json", FixedNow);
        Check(!rBadProtAddr.IsValid && rBadProtAddr.ErrorItems.Any(e => e.Code == "ErrPkgTokenItemInvalid" && e.Args[0] == "1"),
            "ProgrammingProtection rejects non-empty DiagnosisAddress with 1-based index");

        string badProtStub = "{\"VIN17\":\"" + TestVin + "\",\"Protection\":true}";
        InspectedPackageReport rBadProtStub = PackageInspector.InspectText(badProtStub, TestVin, "protection_stub.json", FixedNow);
        Check(!rBadProtStub.IsValid, "Bare Protection object without TokenPackage is rejected");

        string kdsReqZip = Path.Combine(tempRoot, "kds-req.zip");
        CreateZip(kdsReqZip, new Dictionary<string, byte[]> {
            { "kds_request.json", Encoding.UTF8.GetBytes("{\"VIN17\":\"" + TestVin + "\",\"flow\":\"KdsOffline\",\"TokenRequests\":[{\"Type\":\"vin\"}]}") }
        });
        InspectedPackageReport rKdsReqZip = PackageInspector.InspectFile(kdsReqZip, TestVin, FixedNow);
        Check(!rKdsReqZip.IsValid && rKdsReqZip.ErrorItems.Any(e => e.Code == "ErrPkgIsRequest"),
            "KDS request ZIP is rejected with ErrPkgIsRequest");

        InspectedPackageReport rKdsReqTok = PackageInspector.InspectText("{\"VIN17\":\"" + TestVin + "\",\"KdsId\":\"0x12\",\"TokenRequests\":[]}", TestVin, "kds_req.json", FixedNow);
        Check(!rKdsReqTok.IsValid && rKdsReqTok.ErrorItems.Any(e => e.Code == "ErrPkgIsRequest"),
            "KDS JSON containing TokenRequests is rejected with ErrPkgIsRequest");

        InspectedPackageReport rKdsNoPayload = PackageInspector.InspectText("{\"VIN17\":\"" + TestVin + "\",\"KdsId\":\"0x12\"}", TestVin, "kds_stub.json", FixedNow);
        Check(!rKdsNoPayload.IsValid && rKdsNoPayload.ErrorItems.Any(e => e.Code == "ErrPkgJsonSchema"),
            "Payload-less KdsId stub JSON without response fields is rejected with ErrPkgJsonSchema");

        string reqJson = "{\"VIN17\":\"" + TestVin + "\",\"TokenRequests\":[{\"Type\":\"vin\",\"Features\":[{\"Feature\":\"0x1\"}]}]}";
        InspectedPackageReport reqReport = PackageInspector.InspectText(reqJson, TestVin, "req.json", FixedNow);
        Check(!reqReport.IsValid && reqReport.Errors.Count > 0 && reqReport.Errors[0].Contains("request file"),
            "Request JSON is rejected with clear request-vs-response error");

        string v1DiagAddr = "{\"VIN17\":\"" + TestVin + "\",\"MessageFormatVersion\":1,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagAddr\":18,\"TokenID\":\"1\",\"TokenWithCert\":\"0xAA\"}]}";
        InspectedPackageReport rV1Int = PackageInspector.InspectText(v1DiagAddr, TestVin, "sfa-v1.json", FixedNow);
        Check(rV1Int.IsValid && rV1Int.TargetIds.Contains("0x12:0x001A"),
            "TokenPackage v1 DiagAddr integer formats as hex target");

        string v1WithV2Addr = "{\"VIN17\":\"" + TestVin + "\",\"MessageFormatVersion\":1,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":\"0x12\",\"TokenID\":\"1\",\"TokenWithCert\":\"0xAA\"}]}";
        InspectedPackageReport rV1IgnoredAddr = PackageInspector.InspectText(v1WithV2Addr, TestVin, "sfa-v1-ignored.json", FixedNow);
        Check(rV1IgnoredAddr.IsValid && rV1IgnoredAddr.TargetIds.Contains("0x001A"),
            "TokenPackage v1 ignores optional DiagnosisAddress key matching runtime");

        string v2NoPayloads = "{\"VIN17\":\"" + TestVin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":\"0x12\"}]}";
        InspectedPackageReport rV2NoPayloads = PackageInspector.InspectText(v2NoPayloads, TestVin, "sfa-v2-nopay.json", FixedNow);
        Check(!rV2NoPayloads.IsValid && rV2NoPayloads.ErrorItems.Any(e => e.Code == "ErrPkgTokenItemInvalid"),
            "TokenPackage v2 rejects token lacking TokenId/TokenRaw/SigningCert");

        string wrongCaseRoot = "{\"vin17\":\"" + TestVin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"1\",\"TokenRaw\":\"0xAA\",\"SigningCert\":\"0xBB\"}]}";
        InspectedPackageReport rWrongCaseRoot = PackageInspector.InspectText(wrongCaseRoot, TestVin, "wrongcase.json", FixedNow);
        Check(!rWrongCaseRoot.IsValid, "TokenPackage enforces case-sensitive root keys matching runtime");

        string noDetailed = "{\"VIN17\":\"" + TestVin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0},\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"1\",\"TokenRaw\":\"0xAA\",\"SigningCert\":\"0xBB\"}]}";
        InspectedPackageReport rNoDetailed = PackageInspector.InspectText(noDetailed, TestVin, "nodetailed.json", FixedNow);
        Check(!rNoDetailed.IsValid && rNoDetailed.ErrorItems.Any(e => e.Code == "ErrPkgTokenStatusOverall"),
            "TokenPackage requires Status.Detailed array");

        string dupTargetTok = "{\"VIN17\":\"" + TestVin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"1\",\"TokenRaw\":\"0xAA\",\"SigningCert\":\"0xBB\"},{\"Feature\":\"26\",\"DiagnosisAddress\":\"18\",\"TokenId\":\"2\",\"TokenRaw\":\"0xCC\",\"SigningCert\":\"0xDD\"}]}";
        InspectedPackageReport rDupTargetTok = PackageInspector.InspectText(dupTargetTok, TestVin, "duptarget.json", FixedNow);
        Check(!rDupTargetTok.IsValid && rDupTargetTok.ErrorItems.Any(e => e.Code == "ErrPkgTokenItemInvalid" && e.Args[0] == "2"),
            "TokenPackage rejects duplicate canonical Feature/DiagnosisAddress target pair");

        string badVer = "{\"VIN17\":\"" + TestVin + "\",\"MessageFormatVersion\":\"1\",\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":\"0x12\"}]}";
        InspectedPackageReport rBadVer = PackageInspector.InspectText(badVer, TestVin, "bad-ver.json", FixedNow);
        Check(!rBadVer.IsValid && rBadVer.ErrorItems.Any(e => e.Code == "ErrPkgTokenVersion"),
            "TokenPackage rejects non-integer MessageFormatVersion");

        string missingOverall = "{\"VIN17\":\"" + TestVin + "\",\"MessageFormatVersion\":2,\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":\"0x12\"}]}";
        InspectedPackageReport rMissingOverall = PackageInspector.InspectText(missingOverall, TestVin, "no-overall.json", FixedNow);
        Check(!rMissingOverall.IsValid && rMissingOverall.ErrorItems.Any(e => e.Code == "ErrPkgTokenStatusOverall"),
            "TokenPackage rejects missing Status.Overall");

        foreach (string reqSample in new[] {
            "{\"vin17\":\"" + TestVin + "\",\"calcEcuData\":{\"ecuData\":[]}}",
            "{\"vin\":\"" + TestVin + "\",\"ecuValidationRequest\":[{\"ecu\":\"IPB\"}]}",
            "{\"vin\":\"" + TestVin + "\",\"needed\":[{\"appNo\":\"009C\"}]}"
        }) {
            InspectedPackageReport rReqSample = PackageInspector.InspectText(reqSample, TestVin, "req.json", FixedNow);
            Check(!rReqSample.IsValid && rReqSample.Errors.Count > 0 && rReqSample.Errors[0].Contains("request file"),
                "Request JSON shape rejected clearly: " + reqSample.Substring(0, Math.Min(42, reqSample.Length)));
        }
    }

    private static void RunSec4DiagCertTests()
    {
        RSACryptoServiceProvider rsa;
        byte[] validLeaf = CreateSelfSignedCert("260101000000Z", "300101000000Z", out rsa);
        byte[] soonChain = CreateSelfSignedCert("260101000000Z", "260605000000Z", out rsa);
        byte[] expiredCert = CreateSelfSignedCert("240101000000Z", "250101000000Z", out rsa);

        string validSec4 = "{\"vin17\":\"" + TestVin + "\",\"certificate\":\"" + Convert.ToBase64String(validLeaf) + "\",\"certificateChain\":[\"" + Convert.ToBase64String(validLeaf) + "\"]}";
        InspectedPackageReport rValid = PackageInspector.InspectText(validSec4, TestVin, "sec4.json", FixedNow);
        Check(rValid.IsValid && rValid.Kind == InspectedPackageKind.Sec4Diag && rValid.CertValidity == CertValidityState.Valid && rValid.Certificates.Count == 2,
            "Sec4Diag valid certificate chain reports Valid");

        string soonSec4 = "{\"vin17\":\"" + TestVin + "\",\"certificate\":\"" + Convert.ToBase64String(validLeaf) + "\",\"certificateChain\":[\"" + Convert.ToBase64String(soonChain) + "\"]}";
        InspectedPackageReport rSoon = PackageInspector.InspectText(soonSec4, TestVin, "sec4.json", FixedNow);
        Check(rSoon.IsValid && rSoon.CertValidity == CertValidityState.ExpiringSoon &&
              rSoon.WarningItems.Any(w => w.Code == "WarnPkgCertSoon" && w.Args != null && w.Args.Length == 3),
            "Sec4Diag chain expiring within 7 days reports ExpiringSoon warning with 3 format args");

        string expiredSec4 = "{\"vin17\":\"" + TestVin + "\",\"certificate\":\"" + Convert.ToBase64String(expiredCert) + "\",\"certificateChain\":[\"" + Convert.ToBase64String(validLeaf) + "\"]}";
        InspectedPackageReport rExpired = PackageInspector.InspectText(expiredSec4, TestVin, "sec4.json", FixedNow);
        Check(!rExpired.IsValid && rExpired.CertValidity == CertValidityState.Expired && rExpired.Errors[0].Contains("NotAfter="),
            "Sec4Diag expired certificate is rejected with NotAfter details");

        byte[] futureCert = CreateSelfSignedCert("280101000000Z", "320101000000Z", out rsa);
        string futureSec4 = "{\"vin17\":\"" + TestVin + "\",\"certificate\":\"" + Convert.ToBase64String(futureCert) + "\",\"certificateChain\":[\"" + Convert.ToBase64String(validLeaf) + "\"]}";
        InspectedPackageReport rFuture = PackageInspector.InspectText(futureSec4, TestVin, "future.json", FixedNow);
        Check(!rFuture.IsValid && rFuture.CertValidity == CertValidityState.NotYetValid && rFuture.Errors[0].Contains("NotBefore="),
            "Sec4Diag not-yet-valid certificate reports NotYetValid state and NotBefore message");

        string emptyChainSec4 = "{\"vin17\":\"" + TestVin + "\",\"certificate\":\"" + Convert.ToBase64String(validLeaf) + "\",\"certificateChain\":[]}";
        InspectedPackageReport rEmptyChain = PackageInspector.InspectText(emptyChainSec4, TestVin, "emptychain.json", FixedNow);
        Check(!rEmptyChain.IsValid && rEmptyChain.ErrorItems.Any(e => e.Code == "ErrPkgSec4DiagChainMissing"),
            "Sec4Diag rejects empty certificateChain array");

        string badCaseSec4 = "{\"VIN17\":\"" + TestVin + "\",\"certificate\":\"" + Convert.ToBase64String(validLeaf) + "\",\"certificateChain\":[\"" + Convert.ToBase64String(validLeaf) + "\"]}";
        InspectedPackageReport rBadCaseSec4 = PackageInspector.InspectText(badCaseSec4, TestVin, "badcasesec4.json", FixedNow);
        Check(!rBadCaseSec4.IsValid && rBadCaseSec4.ErrorItems.Any(e => e.Code == "ErrPkgJsonSchema"),
            "Sec4Diag rejects wrong-case VIN17 key matching runtime case sensitivity");
    }

    private static void RunSecureCodingTests(string tempRoot)
    {
        string scJson = "{\"VIN17\":\"" + TestVin + "\",\"status\":{\"code\":\"0200\"},\"signedNcd\":[{\"BTLD-SGBM-NO\":\"BTLD_00001234_001_002_003\",\"CAFD-SGBM-ID\":\"CAFD_00005678_001_002_003\",\"ncd\":\"AQID\"}]}";
        InspectedPackageReport scReport = PackageInspector.InspectText(scJson, TestVin, "scb.json", FixedNow);
        Check(scReport.IsValid && scReport.Kind == InspectedPackageKind.SecureCodingJson && scReport.ItemCount == 1 && scReport.TargetIds[0].Contains("CAFD_00005678"),
            "SecureCoding SCB JSON lists BTLD/CAFD");

        string scStringStatus = "{\"VIN17\":\"" + TestVin + "\",\"status\":\"OK\",\"signedNcd\":[{\"BTLD-SGBM-NO\":\"BTLD_1\",\"CAFD-SGBM-ID\":\"CAFD_1\",\"ncd\":\"AQID\"}]}";
        InspectedPackageReport rScStringStatus = PackageInspector.InspectText(scStringStatus, TestVin, "scb-str.json", FixedNow);
        Check(!rScStringStatus.IsValid && rScStringStatus.ErrorItems.Any(e => e.Code == "ErrPkgStatusFail"),
            "SecureCoding rejects string status=OK without status.code=0200");

        string scMissingStatus = "{\"VIN17\":\"" + TestVin + "\",\"signedNcd\":[{\"BTLD-SGBM-NO\":\"BTLD_1\",\"CAFD-SGBM-ID\":\"CAFD_1\",\"ncd\":\"AQID\"}]}";
        InspectedPackageReport rScMissingStatus = PackageInspector.InspectText(scMissingStatus, TestVin, "scb-nost.json", FixedNow);
        Check(!rScMissingStatus.IsValid && rScMissingStatus.ErrorItems.Any(e => e.Code == "ErrPkgStatusFail"),
            "SecureCoding rejects missing status object");

        string scNoBtld = "{\"VIN17\":\"" + TestVin + "\",\"status\":{\"code\":\"0200\"},\"signedNcd\":[{\"CAFD-SGBM-ID\":\"CAFD_1\",\"ncd\":\"AQID\"}]}";
        InspectedPackageReport rScNoBtld = PackageInspector.InspectText(scNoBtld, TestVin, "scb-nobtld.json", FixedNow);
        Check(!rScNoBtld.IsValid && rScNoBtld.ErrorItems.Any(e => e.Code == "ErrPkgScTargetMissing" && e.Args[0] == "1"),
            "SecureCoding requires both BTLD and CAFD with 1-based index");

        string scEmptyNcd = "{\"VIN17\":\"" + TestVin + "\",\"status\":{\"code\":\"0200\"},\"signedNcd\":[{\"BTLD-SGBM-NO\":\"BTLD_1\",\"CAFD-SGBM-ID\":\"CAFD_1\",\"ncd\":\"\"}]}";
        InspectedPackageReport rScEmptyNcd = PackageInspector.InspectText(scEmptyNcd, TestVin, "scb-empncd.json", FixedNow);
        Check(!rScEmptyNcd.IsValid && rScEmptyNcd.ErrorItems.Any(e => e.Code == "ErrPkgScEmptyNcd" && e.Args[0] == "1"),
            "SecureCoding treats empty ncd payload as error ErrPkgScEmptyNcd");

        string scBadB64Ncd = "{\"VIN17\":\"" + TestVin + "\",\"status\":{\"code\":\"0200\"},\"signedNcd\":[{\"BTLD-SGBM-NO\":\"BTLD_1\",\"CAFD-SGBM-ID\":\"CAFD_1\",\"ncd\":\"!!bad!!\"}]}";
        InspectedPackageReport rScBadB64Ncd = PackageInspector.InspectText(scBadB64Ncd, TestVin, "scb-badb64.json", FixedNow);
        Check(!rScBadB64Ncd.IsValid && rScBadB64Ncd.ErrorItems.Any(e => e.Code == "ErrPkgScItemInvalid"),
            "SecureCoding rejects non-Base64 ncd payload");

        string scNcdListAlias = "{\"VIN17\":\"" + TestVin + "\",\"status\":{\"code\":\"0200\"},\"ncdList\":[{\"BTLD-SGBM-NO\":\"BTLD_1\",\"CAFD-SGBM-ID\":\"CAFD_1\",\"ncd\":\"AQID\"}]}";
        InspectedPackageReport rScNcdList = PackageInspector.InspectText(scNcdListAlias, TestVin, "scb-alias.json", FixedNow);
        Check(!rScNcdList.IsValid && rScNcdList.ErrorItems.Any(e => e.Code == "ErrPkgJsonSchema"),
            "SecureCoding rejects unsupported ncdList alias");

        string ncdZip = Path.Combine(tempRoot, "ncd-bundle.zip");
        CreateZip(ncdZip, new Dictionary<string, byte[]> {
            { "CAFD_00005678_001_002_003.ncd", new byte[] { 1, 2, 3, 4 } },
            { "fp.xml", Encoding.UTF8.GetBytes("<fa />") }
        });
        InspectedPackageReport ncdReport = PackageInspector.InspectFile(ncdZip, null, FixedNow);
        Check(ncdReport.IsValid && ncdReport.Kind == InspectedPackageKind.SecureCodingNcdZip && ncdReport.ItemCount == 1 && ncdReport.Warnings.Count == 0,
            "Precomputed .ncd ZIP with fp.xml passes cleanly");

        string emptyNcdZip = Path.Combine(tempRoot, "ncd-empty.zip");
        CreateZip(emptyNcdZip, new Dictionary<string, byte[]> {
            { "CAFD_00000001_001_001_001.ncd", new byte[0] }
        });
        InspectedPackageReport emptyNcd = PackageInspector.InspectFile(emptyNcdZip, null, FixedNow);
        Check(!emptyNcd.IsValid, "Empty .ncd entry inside ZIP is rejected");

        string scFailObj = "{\"vin17\":\"" + TestVin + "\",\"status\":{\"code\":\"0300\",\"errorMessage\":\"fail\"},\"signedNcd\":[{\"BTLD-SGBM-NO\":\"b1\",\"CAFD-SGBM-ID\":\"c1\",\"ncd\":\"AQID\"}]}";
        InspectedPackageReport rScFailObj = PackageInspector.InspectText(scFailObj, TestVin, "scb-fail.json", FixedNow);
        Check(!rScFailObj.IsValid && rScFailObj.Errors.Any(e => e.Contains("0300")),
            "SecureCoding rejects JSON object non-0200 status.code");

        string ncdFpWildZip = Path.Combine(tempRoot, "ncd-fp-wild.zip");
        CreateZip(ncdFpWildZip, new Dictionary<string, byte[]> {
            { "fp_" + TestVin + ".xml", Encoding.UTF8.GetBytes("<fa />") },
            { "ncd/" + TestVin + "/CAFD_00005678_001_002_003.ncd", new byte[] { 1, 2, 3, 4 } }
        });
        InspectedPackageReport ncdWild = PackageInspector.InspectFile(ncdFpWildZip, TestVin, FixedNow);
        Check(ncdWild.IsValid && ncdWild.Kind == InspectedPackageKind.SecureCodingNcdZip && ncdWild.VinMatched == true && ncdWild.Warnings.Count == 0,
            "Precomputed .ncd ZIP matches *fp*.xml case-insensitively and extracts VIN from .ncd path");
    }

    private static void RunEcuValidationTests()
    {
        RSACryptoServiceProvider rsa;
        byte[] validCert = CreateSelfSignedCert("260101000000Z", "300101000000Z", out rsa);
        string ecuJson = "{\"VIN17\":\"" + TestVin + "\",\"status\":\"OK\",\"errorCode\":\"0\",\"certificates\":[{\"diagAddress\":\"0x10\",\"certificate\":\"" + Convert.ToBase64String(validCert) + "\"}]}";
        InspectedPackageReport r = PackageInspector.InspectText(ecuJson, TestVin, "ecuval.json", FixedNow);
        Check(r.IsValid && r.Kind == InspectedPackageKind.EcuValidation && r.ItemCount == 1 && r.CertValidity == CertValidityState.Valid,
            "EcuValidation JSON inspects entries and embedded X.509 certificate");

        string ecuBindings = "{\"vin17\":\"" + TestVin + "\",\"status\":{\"code\":\"0200\"},\"bindings\":[{\"ecu\":\"IPB\"}]}";
        InspectedPackageReport rBind = PackageInspector.InspectText(ecuBindings, TestVin, "ev-bind.json", FixedNow);
        Check(rBind.IsValid && rBind.Kind == InspectedPackageKind.EcuValidation && rBind.TargetIds.Contains("IPB"),
            "EcuValidation supports bindings array and item ecu label");

        string ecuWrappedErr = "{\"ecuValidationResponse\":{\"vin17\":\"" + TestVin + "\",\"status\":{\"code\":\"500\",\"errorMessage\":\"err\"},\"certList\":[{\"ecu\":\"BDC\"}]}}";
        InspectedPackageReport rWrapErr = PackageInspector.InspectText(ecuWrappedErr, TestVin, "ev-wrap-err.json", FixedNow);
        Check(!rWrapErr.IsValid && rWrapErr.Kind == InspectedPackageKind.EcuValidation && rWrapErr.Errors.Any(e => e.Contains("500")),
            "EcuValidation rejects failure status.code inside ecuValidationResponse + certList");

        string bomSpaceJson = "\ufeff   {\"VIN17\":\"" + TestVin + "\",\"ecuValidation\":{\"keypacks\":[{\"diagAddress\":\"0x29\"}]}}";
        InspectedPackageReport rBomSpace = PackageInspector.InspectText(bomSpaceJson, TestVin, "keypacks.json", FixedNow);
        Check(rBomSpace.IsValid && rBomSpace.Kind == InspectedPackageKind.EcuValidation && rBomSpace.TargetIds.Contains("0x29"),
            "PackageInspector strips BOM+leading whitespace and handles nested ecuValidation + keypacks");

        string leadSpaceBomJson = "  \ufeff{\"VIN17\":\"" + TestVin + "\",\"status\":{\"code\":\"0200\"},\"signedNcd\":[{\"BTLD-SGBM-NO\":\"b1\",\"CAFD-SGBM-ID\":\"c1\",\"ncd\":\"AQID\"}]}";
        InspectedPackageReport rLeadSpaceBom = PackageInspector.InspectText(leadSpaceBomJson, TestVin, "scb-bom.json", FixedNow);
        Check(rLeadSpaceBom.IsValid && rLeadSpaceBom.Kind == InspectedPackageKind.SecureCodingJson,
            "PackageInspector handles leading whitespace before UTF-8 BOM");

        string boolFail = "{\"vin17\":\"" + TestVin + "\",\"status\":false,\"bindings\":[{\"ecu\":\"IPB\"}]}";
        InspectedPackageReport rBoolFail = PackageInspector.InspectText(boolFail, TestVin, "bool-fail.json", FixedNow);
        Check(!rBoolFail.IsValid && rBoolFail.Errors.Any(e => e.Contains("false")),
            "PackageInspector rejects boolean status=false");

        string numFail = "{\"vin17\":\"" + TestVin + "\",\"status\":{\"code\":500},\"bindings\":[{\"ecu\":\"IPB\"}]}";
        InspectedPackageReport rNumFail = PackageInspector.InspectText(numFail, TestVin, "num-fail.json", FixedNow);
        Check(!rNumFail.IsValid && rNumFail.Errors.Any(e => e.Contains("500")),
            "PackageInspector rejects numeric status.code=500");

        string floatFail = "{\"VIN17\":\"" + TestVin + "\",\"status\":200.5,\"bindings\":[{\"ecu\":\"IPB\"}]}";
        InspectedPackageReport rFloatFail = PackageInspector.InspectText(floatFail, TestVin, "float-fail.json", FixedNow);
        Check(!rFloatFail.IsValid && rFloatFail.Errors.Any(e => e.Contains("200.5")) && !rFloatFail.Errors.Any(e => e.Contains("JsonValue")),
            "PackageInspector formats double status=200.5 instead of JsonValue type name");

        string strOverall = "{\"VIN17\":\"" + TestVin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":\"1\",\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"1\",\"TokenRaw\":\"0xAA\",\"SigningCert\":\"0xBB\"}]}";
        InspectedPackageReport rStrOverall = PackageInspector.InspectText(strOverall, TestVin, "str-overall.json", FixedNow);
        Check(!rStrOverall.IsValid && rStrOverall.ErrorItems.Any(e => e.Code == "ErrPkgTokenStatusOverall"),
            "PackageInspector rejects string Status.Overall");

        string intOverall = "{\"VIN17\":\"" + TestVin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":1,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"1\",\"TokenRaw\":\"0xAA\",\"SigningCert\":\"0xBB\"}]}";
        InspectedPackageReport rIntOverall = PackageInspector.InspectText(intOverall, TestVin, "int-overall.json", FixedNow);
        Check(rIntOverall.IsValid && rIntOverall.OverallStatus == "1" && rIntOverall.WarningItems.Any(w => w.Code == "WarnPkgNonZeroOverall"),
            "PackageInspector warns on nonzero integer Status.Overall=1 without Overall= prefix");
    }

    private static void RunFscAndXmlTests(string tempRoot)
    {
        RSACryptoServiceProvider rsa;
        byte[] fscCertBytes = CreateSelfSignedCert("260101000000Z", "300101000000Z", out rsa);
        byte[] fscBytes = BuildSignedFscBytes(0x001B, 0x0001, "8901234", rsa);
        string fscPath = Path.Combine(tempRoot, "001B0001.fsc");
        File.WriteAllBytes(fscPath, fscBytes);
        InspectedPackageReport binFsc = PackageInspector.InspectFile(fscPath, TestVin, FixedNow);
        Check(!binFsc.IsValid && binFsc.Kind == InspectedPackageKind.FscSwt && binFsc.VinMatched == true &&
              binFsc.TargetIds.Contains("0x001B/0x0001") && binFsc.ErrorItems.Any(e => e.Code == "ErrPkgFscNeedCert"),
            "Standalone binary FSC parses header but fails without companion certificate");

        string fscSignedZip = Path.Combine(tempRoot, "fsc-signed.zip");
        CreateZip(fscSignedZip, new Dictionary<string, byte[]> {
            { "001B0001.fsc", fscBytes },
            { "fsc_cert.der", fscCertBytes }
        });
        InspectedPackageReport rFscSignedZip = PackageInspector.InspectFile(fscSignedZip, TestVin, FixedNow);
        Check(rFscSignedZip.IsValid && rFscSignedZip.Kind == InspectedPackageKind.FscSwt &&
              rFscSignedZip.TargetIds.Contains("0x001B/0x0001") && rFscSignedZip.CertValidity == CertValidityState.Valid,
            "Binary FSC with valid companion cert in ZIP verifies RSA-MD5 signature and passes");

        string fscNoCertZip = Path.Combine(tempRoot, "fsc-nocert.zip");
        CreateZip(fscNoCertZip, new Dictionary<string, byte[]> {
            { "001B0001.fsc", fscBytes }
        });
        InspectedPackageReport rFscNoCertZip = PackageInspector.InspectFile(fscNoCertZip, TestVin, FixedNow);
        Check(!rFscNoCertZip.IsValid && rFscNoCertZip.ErrorItems.Any(e => e.Code == "ErrPkgFscNeedCert"),
            "Binary FSC in ZIP without companion certificate fails with ErrPkgFscNeedCert");

        byte[] badSigFsc = (byte[])fscBytes.Clone();
        badSigFsc[badSigFsc.Length - 1] ^= 0xFF;
        string fscBadSigZip = Path.Combine(tempRoot, "fsc-badsig.zip");
        CreateZip(fscBadSigZip, new Dictionary<string, byte[]> {
            { "001B0001.fsc", badSigFsc },
            { "fsc_cert.der", fscCertBytes }
        });
        InspectedPackageReport rFscBadSigZip = PackageInspector.InspectFile(fscBadSigZip, TestVin, FixedNow);
        Check(!rFscBadSigZip.IsValid && rFscBadSigZip.ErrorItems.Any(e => e.Code == "ErrPkgFscBadSig"),
            "Tampered binary FSC signature in ZIP fails with ErrPkgFscBadSig");

        string xmlFsc = "<fscContainer><vinShort>8901234</vinShort><applicationNo>001B</applicationNo><upgradeIndex>0001</upgradeIndex><fsc>" +
                        Convert.ToBase64String(fscBytes) + "</fsc><certificate>" + Convert.ToBase64String(fscCertBytes) + "</certificate></fscContainer>";
        InspectedPackageReport xmlReport = PackageInspector.InspectText(xmlFsc, TestVin, "nav.xml", FixedNow);
        Check(xmlReport.IsValid && xmlReport.Kind == InspectedPackageKind.FscSwt && xmlReport.ItemCount == 1 &&
              xmlReport.TargetIds.Contains("0x001B/0x0001") && xmlReport.CertValidity == CertValidityState.Valid,
            "XML FSC with valid <fsc> and <certificate> verifies signature and parses target");

        string xmlBadSig = "<fscContainer><vinShort>8901234</vinShort><applicationNo>001B</applicationNo><upgradeIndex>0001</upgradeIndex><fsc>" +
                           Convert.ToBase64String(badSigFsc) + "</fsc><certificate>" + Convert.ToBase64String(fscCertBytes) + "</certificate></fscContainer>";
        InspectedPackageReport rXmlBadSig = PackageInspector.InspectText(xmlBadSig, TestVin, "nav-badsig.xml", FixedNow);
        Check(!rXmlBadSig.IsValid && rXmlBadSig.ErrorItems.Any(e => e.Code == "ErrPkgFscBadSig"),
            "XML FSC with tampered RSA-MD5 signature fails with ErrPkgFscBadSig");

        string badFscB64Xml = "<fscContainer><vinShort>8901234</vinShort><applicationNo>001B</applicationNo><upgradeIndex>0001</upgradeIndex><fsc>!!!not-base64!!!</fsc></fscContainer>";
        InspectedPackageReport badFscXml = PackageInspector.InspectText(badFscB64Xml, TestVin, "badfsc.xml", FixedNow);
        Check(!badFscXml.IsValid && badFscXml.Errors.Count > 0, "XML FSC rejects invalid Base64 in <fsc>");

        string badCertB64Xml = "<fscContainer><vinShort>8901234</vinShort><applicationNo>001B</applicationNo><upgradeIndex>0001</upgradeIndex><fsc>" + Convert.ToBase64String(fscBytes) + "</fsc><certificate>***bad***</certificate></fscContainer>";
        InspectedPackageReport badCertXml = PackageInspector.InspectText(badCertB64Xml, TestVin, "badcert.xml", FixedNow);
        Check(!badCertXml.IsValid && badCertXml.CertValidity == CertValidityState.Invalid, "XML FSC rejects invalid Base64 in <certificate>");

        string conflictVinXml = "<fscContainer><vin>" + TestVin + "</vin><vinShort>9999999</vinShort><applicationNo>001B</applicationNo><upgradeIndex>0001</upgradeIndex></fscContainer>";
        InspectedPackageReport rConflictVin = PackageInspector.InspectText(conflictVinXml, TestVin, "conflict-vin.xml", FixedNow);
        Check(!rConflictVin.IsValid && rConflictVin.Errors.Any(e => e.Contains("Conflicting VIN")),
            "XML FSC rejects conflicting <vin> and <vinShort> tags");

        string mismatchAppXml = "<fscContainer><vinShort>8901234</vinShort><applicationNo>009C</applicationNo><upgradeIndex>0001</upgradeIndex><fsc>" + Convert.ToBase64String(fscBytes) + "</fsc></fscContainer>";
        InspectedPackageReport rMismatchApp = PackageInspector.InspectText(mismatchAppXml, TestVin, "mismatch-app.xml", FixedNow);
        Check(!rMismatchApp.IsValid && rMismatchApp.Errors.Any(e => e.Contains("does not match binary <fsc> AppNo")),
            "XML FSC rejects applicationNo mismatch against embedded binary <fsc>");

        string noFscXml = "<fscList><vin>" + TestVin + "</vin><entry><applicationNo>001B</applicationNo><upgradeIndex>0001</upgradeIndex></entry></fscList>";
        InspectedPackageReport rNoFscXml = PackageInspector.InspectText(noFscXml, TestVin, "nofsc.xml", FixedNow);
        Check(!rNoFscXml.IsValid && rNoFscXml.ErrorItems.Any(e => e.Code == "ErrPkgFscInvalid"),
            "XML FSC without <fsc> element fails with ErrPkgFscInvalid");

        byte[] secondFsc = BuildSignedFscBytes(0x009C, 0x0002, "8901234", rsa);
        string multiXml = "<fscList><vin>" + TestVin + "</vin><certificate>" + Convert.ToBase64String(fscCertBytes) +
                          "</certificate><entry><applicationNo>001B</applicationNo><upgradeIndex>0001</upgradeIndex><fsc>" + Convert.ToBase64String(fscBytes) +
                          "</fsc></entry><entry><applicationNo>009C</applicationNo><upgradeIndex>0002</upgradeIndex><fsc>" + Convert.ToBase64String(secondFsc) + "</fsc></entry></fscList>";
        InspectedPackageReport multiReport = PackageInspector.InspectText(multiXml, TestVin, "multi.xml", FixedNow);
        Check(multiReport.IsValid && multiReport.TargetIds.Contains("0x001B/0x0001") &&
              multiReport.TargetIds.Contains("0x009C/0x0002") && multiReport.ItemCount == 2,
            "Multi-entry XML FSC with <fsc> payloads validates signatures and collects targets");

        byte[] twoValFsc = BuildSignedFscBytesWithLayouts(0x001B, 0x0001, "8901234", rsa,
            new byte[] { 0x01, 0x04, 0x20, 0x26, 0x01, 0x01, 0x00, 0x02, 0x02, 0x11, 0x22, 0x00, 0x00 },
            new byte[] { 0x00 });
        string twoValXml = "<fscContainer><vinShort>8901234</vinShort><applicationNo>001B</applicationNo><upgradeIndex>0001</upgradeIndex><fsc>" +
                           Convert.ToBase64String(twoValFsc) + "</fsc><certificate>" + Convert.ToBase64String(fscCertBytes) + "</certificate></fscContainer>";
        InspectedPackageReport rTwoVal = PackageInspector.InspectText(twoValXml, TestVin, "twoval.xml", FixedNow);
        Check(rTwoVal.IsValid && rTwoVal.Kind == InspectedPackageKind.FscSwt,
            "XML/Binary FSC parses two-entry BMW validity block cleanly");

        byte[] emptyValExtFsc = BuildSignedFscBytesWithLayouts(0x001B, 0x0001, "8901234", rsa,
            new byte[] { 0x00 },
            new byte[] { 0x02, 0xAA, 0x03, 0xBB, 0xCC, 0x00 });
        string extXml = "<fscContainer><vinShort>8901234</vinShort><applicationNo>001B</applicationNo><upgradeIndex>0001</upgradeIndex><fsc>" +
                        Convert.ToBase64String(emptyValExtFsc) + "</fsc><certificate>" + Convert.ToBase64String(fscCertBytes) + "</certificate></fscContainer>";
        InspectedPackageReport rExtFsc = PackageInspector.InspectText(extXml, TestVin, "ext.xml", FixedNow);
        Check(rExtFsc.IsValid && rExtFsc.Kind == InspectedPackageKind.FscSwt,
            "XML/Binary FSC parses empty validity plus self-inclusive extension block");

        byte[] singleNullFsc = BuildSignedFscBytesWithLayouts(0x001B, 0x0001, "8901234", rsa,
            new byte[] { 0x01, 0x00, 0x00 },
            new byte[] { 0x00 });
        InspectedPackageReport rSingleNull = PackageInspector.InspectBytes(singleNullFsc, "bad.fsc", TestVin, FixedNow);
        Check(!rSingleNull.IsValid && rSingleNull.ErrorItems.Any(e => e.Code == "ErrPkgFscInvalid"),
            "Binary FSC rejects non-BMW single-null validity block");

        byte[] exclExtFsc = BuildSignedFscBytesWithLayouts(0x001B, 0x0001, "8901234", rsa,
            new byte[] { 0x01, 0x04, 0x20, 0x26, 0x01, 0x01, 0x00, 0x00 },
            new byte[] { 0x02, 0xAA, 0xBB, 0x03, 0x11, 0x22, 0x33, 0x00 });
        InspectedPackageReport rExclExt = PackageInspector.InspectBytes(exclExtFsc, "badext.fsc", TestVin, FixedNow);
        Check(!rExclExt.IsValid && rExclExt.ErrorItems.Any(e => e.Code == "ErrPkgFscInvalid"),
            "Binary FSC rejects exclusive-length extension block mismatching native ISTA");

        byte[] crtBytes = CreateSelfSignedCert("260101000000Z", "300101000000Z", out rsa);
        InspectedPackageReport crtRep = PackageInspector.InspectBytes(crtBytes, "ca.crt", null, FixedNow);
        Check(crtRep.IsValid && crtRep.Kind == InspectedPackageKind.X509Certificate, "InspectBytes recognizes .crt certHint");
    }

    private static void RunIbacVerificationTests(string tempRoot)
    {
        DateTime localNow = FixedNow.Kind == DateTimeKind.Utc ? FixedNow.ToLocalTime() : FixedNow;
        DateTime validEnd = localNow.Date.AddDays(30);
        for (byte ver = 1; ver <= 13; ver++) {
            string code = IbacVerifier.GenerateCode("0084", TestVin, validEnd, ver);
            Check(code.Length == 15, "Generated IBAC v" + ver + " has 15 chars");
            InspectedPackageReport r = PackageInspector.InspectText(code, TestVin, "ibac.txt", FixedNow);
            Check(r.IsValid &&
                  r.Kind == InspectedPackageKind.IbacActivationCode &&
                  r.VinMatched == true &&
                  r.Vin == TestVin &&
                  r.ItemCount == 1 &&
                  r.OverallStatus == "OK" &&
                  r.CertValidity == CertValidityState.Valid &&
                  r.TargetIds.Contains("Order 0084 (v" + ver + ")"),
                "IBAC key version " + ver + " verifies validly against full VIN");
        }

        string sampleCode = IbacVerifier.GenerateCode("0084", "8901234", validEnd, 5);
        string hyphenLowerPrefixed = "ibac: 0084:" + sampleCode.Substring(0, 5).ToLowerInvariant() + "-" +
                                     sampleCode.Substring(5, 5).ToLowerInvariant() + "-" +
                                     sampleCode.Substring(10, 5).ToLowerInvariant();
        InspectedPackageReport rShortVin = PackageInspector.InspectText(hyphenLowerPrefixed, "8901234", "clipboard.txt", FixedNow);
        Check(rShortVin.IsValid && rShortVin.Kind == InspectedPackageKind.IbacActivationCode &&
              rShortVin.Vin == "8901234" && rShortVin.VinMatched == true,
            "IBAC supports lowercase hyphenated IBAC:ORDER:CODE with 7-char short VIN");

        string spacedOrderAndCode = "0084 " + sampleCode.Substring(0, 5) + " " + sampleCode.Substring(5, 5) + " " + sampleCode.Substring(10, 5);
        InspectedPackageReport rSpacedOrder = PackageInspector.InspectText(spacedOrderAndCode, TestVin, "clipboard.txt", FixedNow);
        Check(rSpacedOrder.IsValid && rSpacedOrder.Kind == InspectedPackageKind.IbacActivationCode,
            "IBAC supports space-separated order and grouped code");

        string spacedCodeOnly = sampleCode.Substring(0, 5) + " " + sampleCode.Substring(5, 5) + " " + sampleCode.Substring(10, 5);
        InspectedPackageReport rSpacedOnly = PackageInspector.InspectText(spacedCodeOnly, TestVin, "clipboard.txt", FixedNow);
        Check(rSpacedOnly.IsValid && rSpacedOnly.Kind == InspectedPackageKind.IbacActivationCode,
            "IBAC supports 5+5+5 space-grouped code without order prefix");

        InspectedPackageReport rOrderMismatch = PackageInspector.InspectText("0099:" + sampleCode, TestVin, "clipboard.txt", FixedNow);
        Check(!rOrderMismatch.IsValid && rOrderMismatch.VinMatched == true &&
              rOrderMismatch.ErrorItems.Any(e => e.Code == "ErrPkgIbacOrderMismatch" && e.Args.Length == 2 && e.Args[0] == "0099" && e.Args[1] == "0084"),
            "IBAC rejects mismatched expected order code");

        InspectedPackageReport rBadOrderFmt = PackageInspector.InspectText("ZZZZ:" + sampleCode, TestVin, "clipboard.txt", FixedNow);
        Check(!rBadOrderFmt.IsValid && rBadOrderFmt.ErrorItems.Any(e => e.Code == "ErrPkgIbacOrderFormat"),
            "IBAC rejects non-hex order prefix");

        InspectedPackageReport rNoVin = PackageInspector.InspectText(sampleCode, "", "clipboard.txt", FixedNow);
        Check(!rNoVin.IsValid && rNoVin.ErrorItems.Any(e => e.Code == "ErrPkgIbacVinRequired"),
            "IBAC requires 17-char or 7-char VIN");

        InspectedPackageReport rWrongVin = PackageInspector.InspectText(sampleCode, OtherVin, "clipboard.txt", FixedNow);
        Check(!rWrongVin.IsValid && rWrongVin.VinMatched == false &&
              rWrongVin.ErrorItems.Any(e => e.Code == "ErrPkgIbacInvalid"),
            "IBAC rejects mismatched VIN");

        string expiredCode = IbacVerifier.GenerateCode("0084", TestVin, localNow.Date.AddDays(-1), 7);
        InspectedPackageReport rExpired = PackageInspector.InspectText(expiredCode, TestVin, "clipboard.txt", FixedNow);
        Check(!rExpired.IsValid && rExpired.CertValidity == CertValidityState.Expired && rExpired.VinMatched == true &&
              rExpired.ErrorItems.Any(e => e.Code == "ErrPkgIbacExpired"),
            "IBAC rejects expired activation code with CertValidityState.Expired");

        DateTime soonEnd = localNow.Date.AddDays(3);
        string soonCode = IbacVerifier.GenerateCode("0084", TestVin, soonEnd, 9);
        InspectedPackageReport rSoon = PackageInspector.InspectText(soonCode, TestVin, "clipboard.txt", FixedNow);
        Check(rSoon.IsValid && rSoon.CertValidity == CertValidityState.ExpiringSoon &&
              rSoon.WarningItems.Any(w => w.Code == "WarnPkgIbacSoon" && w.Args.Length == 2 &&
              w.Args[1] == soonEnd.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)),
            "IBAC expiring within 7 days surfaces WarnPkgIbacSoon warning");

        InspectedPackageReport rBadChars = PackageInspector.InspectText("IBAC:0084:INVALID_1111111", TestVin, "clipboard.txt", FixedNow);
        Check(!rBadChars.IsValid && rBadChars.ErrorItems.Any(e => e.Code == "ErrPkgIbacFormat"),
            "IBAC rejects invalid Base32 characters when prefixed with IBAC:");

        string badVerCode = sampleCode.Substring(0, 13) + "7A";
        InspectedPackageReport rBadVer = PackageInspector.InspectText(badVerCode, TestVin, "clipboard.txt", FixedNow);
        Check(!rBadVer.IsValid && (rBadVer.ErrorItems.Any(e => e.Code == "ErrPkgIbacKeyVersion") || rBadVer.ErrorItems.Any(e => e.Code == "ErrPkgIbacInvalid")),
            "IBAC rejects tampered key-version tail safely");

        string ibacFile = Path.Combine(tempRoot, "ibac-sample.txt");
        File.WriteAllText(ibacFile, sampleCode, Encoding.UTF8);
        InspectedPackageReport rFile = PackageInspector.InspectFile(ibacFile, TestVin, FixedNow);
        Check(rFile.IsValid && rFile.Kind == InspectedPackageKind.IbacActivationCode,
            "PackageInspector.InspectFile supports .txt file containing IBAC code");

        string ibacOrderNoBomFile = Path.Combine(tempRoot, "ibac-order-nobom.txt");
        File.WriteAllText(ibacOrderNoBomFile, "0084:" + sampleCode, new UTF8Encoding(false));
        InspectedPackageReport rOrderFile = PackageInspector.InspectFile(ibacOrderNoBomFile, TestVin, FixedNow);
        Check(rOrderFile.IsValid && rOrderFile.Kind == InspectedPackageKind.IbacActivationCode &&
              rOrderFile.TargetIds.Contains("Order 0084 (v5)"),
            "PackageInspector.InspectFile handles BOM-less UTF-8 order-prefixed IBAC (leading 0x30) before ASN.1 heuristic");

        DateTime sameDayLate = new DateTime(2026, 6, 15, 23, 59, 59, DateTimeKind.Local);
        string sameDayCode = IbacVerifier.GenerateCode("0084", TestVin, new DateTime(2026, 6, 15), 5);
        IbacVerificationResult sameDayVerify = IbacVerifier.Verify("0084:" + sameDayCode, TestVin, sameDayLate);
        Check(sameDayVerify.IsValid && sameDayVerify.EndDate.Date == new DateTime(2026, 6, 15),
            "IbacVerifier accepts IBAC code on its expiration calendar date at 23:59:59 local time");
        InspectedPackageReport sameDayRep = PackageInspector.InspectText("0084:" + sameDayCode, TestVin, "same-day.txt", sameDayLate);
        Check(sameDayRep.IsValid && sameDayRep.CertValidity == CertValidityState.ExpiringSoon,
            "PackageInspector marks same-day IBAC code valid (ExpiringSoon) rather than Expired");
        InspectedPackageReport sameDayMismatchOrd = PackageInspector.InspectText("0099:" + sameDayCode, TestVin, "same-day-ord.txt", sameDayLate);
        Check(!sameDayMismatchOrd.IsValid && sameDayMismatchOrd.CertValidity == CertValidityState.ExpiringSoon,
            "PackageInspector order-mismatch on IBAC expiration day reports ExpiringSoon rather than Expired");
        DateTime nextDayEarly = new DateTime(2026, 6, 16, 0, 0, 1, DateTimeKind.Local);
        IbacVerificationResult nextDayVerify = IbacVerifier.Verify("0084:" + sameDayCode, TestVin, nextDayEarly);
        Check(!nextDayVerify.IsValid && nextDayVerify.ErrorCode == "ErrPkgIbacExpired",
            "IbacVerifier rejects IBAC code once calendar date advances past EndDate");
    }

    private static void RunTextMaterializationAndEdgeTests(string tempRoot)
    {
        string dec08Token = "{\"VIN17\":\"" + TestVin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[{\"Feature\":\"0019\",\"DiagnosisAddress\":\"08\",\"StatusCode\":0}]},\"TokenPackage\":[{\"Feature\":\"0019\",\"DiagnosisAddress\":\"08\",\"TokenId\":\"1\",\"TokenRaw\":\"0xAA\",\"SigningCert\":\"0xBB\"}]}";
        InspectedPackageReport rDec08 = PackageInspector.InspectText(dec08Token, TestVin, "dec08.json", FixedNow);
        Check(rDec08.IsValid && rDec08.Kind == InspectedPackageKind.SfaToken && rDec08.TargetIds.Contains("08:0019"),
            "PackageInspector accepts leading-zero decimal 08 and 0019 in TokenPackage");

        byte[] matBytes;
        string matExt;
        Check(PackageInspector.TryMaterializeTextPayload("  \ufeff" + dec08Token + "  ", out matBytes, out matExt) &&
              matExt == ".json" && Encoding.UTF8.GetString(matBytes) == dec08Token,
            "TryMaterializeTextPayload materializes raw JSON with .json extension");

        RSACryptoServiceProvider rsa;
        byte[] certDer = CreateSelfSignedCert("260101000000Z", "300101000000Z", out rsa);
        byte[] fscRaw = BuildSignedFscBytes(0x001B, 0x0001, "8901234", rsa);
        rsa.Dispose();

        string xmlText = "<fscContainer><vinShort>8901234</vinShort><fsc>" + Convert.ToBase64String(fscRaw) + "</fsc></fscContainer>";
        Check(PackageInspector.TryMaterializeTextPayload(xmlText, out matBytes, out matExt) &&
              matExt == ".xml" && Encoding.UTF8.GetString(matBytes) == xmlText,
            "TryMaterializeTextPayload materializes raw XML with .xml extension");

        string pemText = "-----BEGIN CERTIFICATE-----\r\n" + Convert.ToBase64String(certDer) + "\r\n-----END CERTIFICATE-----";
        Check(PackageInspector.TryMaterializeTextPayload(pemText, out matBytes, out matExt) &&
              matExt == ".cer" && matBytes.SequenceEqual(certDer),
            "TryMaterializeTextPayload decodes PEM certificate into DER bytes with .cer extension");

        string zipFile = Path.Combine(tempRoot, "mat-sample.zip");
        CreateZip(zipFile, new Dictionary<string, byte[]> { { "a.json", Encoding.UTF8.GetBytes(dec08Token) } });
        byte[] zipBytes = File.ReadAllBytes(zipFile);
        Check(PackageInspector.TryMaterializeTextPayload(Convert.ToBase64String(zipBytes), out matBytes, out matExt) &&
              matExt == ".zip" && matBytes.SequenceEqual(zipBytes),
            "TryMaterializeTextPayload decodes Base64 ZIP with .zip extension");

        Check(PackageInspector.TryMaterializeTextPayload(Convert.ToBase64String(Encoding.UTF8.GetBytes(dec08Token)), out matBytes, out matExt) &&
              matExt == ".json" && Encoding.UTF8.GetString(matBytes) == dec08Token,
            "TryMaterializeTextPayload decodes Base64 JSON with .json extension");

        Check(PackageInspector.TryMaterializeTextPayload(Convert.ToBase64String(Encoding.UTF8.GetBytes(xmlText)), out matBytes, out matExt) &&
              matExt == ".xml" && Encoding.UTF8.GetString(matBytes) == xmlText,
            "TryMaterializeTextPayload decodes Base64 XML with .xml extension");

        Check(PackageInspector.TryMaterializeTextPayload(Convert.ToBase64String(Encoding.UTF8.GetBytes(pemText)), out matBytes, out matExt) &&
              matExt == ".cer" && matBytes.SequenceEqual(certDer),
            "TryMaterializeTextPayload decodes Base64 PEM with .cer extension");

        Check(PackageInspector.TryMaterializeTextPayload(Convert.ToBase64String(certDer), out matBytes, out matExt) &&
              matExt == ".der" && matBytes.SequenceEqual(certDer),
            "TryMaterializeTextPayload decodes Base64 DER X.509 certificate with .der extension");

        Check(PackageInspector.TryMaterializeTextPayload(Convert.ToBase64String(fscRaw), out matBytes, out matExt) &&
              matExt == ".fsc" && matBytes.SequenceEqual(fscRaw),
            "TryMaterializeTextPayload decodes Base64 binary FSC with .fsc extension");

        string ibacSample = IbacVerifier.GenerateCode("0084", TestVin, new DateTime(2026, 7, 1), 5);
        Check(!PackageInspector.TryMaterializeTextPayload(ibacSample, out matBytes, out matExt) &&
              !PackageInspector.TryMaterializeTextPayload("0084:" + ibacSample, out matBytes, out matExt) &&
              !PackageInspector.TryMaterializeTextPayload("plain-unrecognized-text", out matBytes, out matExt),
            "TryMaterializeTextPayload rejects IBAC codes and unrecognized text");
    }

    private static void RunSecurityBoundaryTests(string tempRoot)
    {
        string dupJson = "{\"VIN17\":\"" + TestVin + "\",\"VIN17\":\"" + TestVin + "\",\"TokenPackage\":[{\"Feature\":\"0x1\"}]}";
        InspectedPackageReport rDup = PackageInspector.InspectText(dupJson, TestVin, "dup.json", FixedNow);
        Check(!rDup.IsValid, "Duplicate JSON key is rejected by StrictJson");

        string xxeXml = "<?xml version=\"1.0\"?><!DOCTYPE foo [<!ENTITY xxe SYSTEM \"file:///c:/windows/win.ini\">]><fscContainer><vinShort>8901234</vinShort></fscContainer>";
        InspectedPackageReport rXxe = PackageInspector.InspectText(xxeXml, TestVin, "xxe.xml", FixedNow);
        Check(!rXxe.IsValid, "XML with DOCTYPE/XXE is prohibited");

        string zipSlip = Path.Combine(tempRoot, "zipslip.zip");
        CreateZip(zipSlip, new Dictionary<string, byte[]> {
            { "../../evil.json", Encoding.UTF8.GetBytes("{\"VIN17\":\"" + TestVin + "\"}") }
        });
        InspectedPackageReport rSlip = PackageInspector.InspectFile(zipSlip, TestVin, FixedNow);
        Check(!rSlip.IsValid, "ZipSlip '..' path traversal entry is rejected");

        string zipDirSlip = Path.Combine(tempRoot, "zipdirslip.zip");
        CreateZip(zipDirSlip, new Dictionary<string, byte[]> {
            { "../", new byte[0] }
        });
        InspectedPackageReport rDirSlip = PackageInspector.InspectFile(zipDirSlip, null, FixedNow);
        Check(!rDirSlip.IsValid && rDirSlip.ErrorItems.Any(e => e.Code == "ErrPkgZipEntryPath" && e.Args != null && e.Args.Length == 1 && e.Args[0] == ".."),
            "ZipSlip directory entry '../' reports non-empty ErrPkgZipEntryPath arg '..'");

        string paddedVinJson = "{\"VIN17\":\" " + TestVin + " \",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"1\",\"TokenRaw\":\"0xAA\",\"SigningCert\":\"0xBB\"}]}";
        InspectedPackageReport rPadExpected = PackageInspector.InspectText(paddedVinJson, TestVin, "pad1.json", FixedNow);
        Check(!rPadExpected.IsValid && rPadExpected.ErrorItems.Any(e => e.Code == "ErrPkgVinMismatch"),
            "PackageInspector rejects whitespace-padded VIN17 when expectedVin matches trimmed VIN");
        InspectedPackageReport rPadNoExpected = PackageInspector.InspectText(paddedVinJson, null, "pad2.json", FixedNow);
        Check(!rPadNoExpected.IsValid && rPadNoExpected.ErrorItems.Any(e => e.Code == "ErrPkgVinMismatch"),
            "PackageInspector rejects whitespace-padded VIN17 even when expectedVin is null");

        string zipBadChar = Path.Combine(tempRoot, "badchar.zip");
        CreateZip(zipBadChar, new Dictionary<string, byte[]> {
            { "bad_entry.json", Encoding.UTF8.GetBytes("{}") }
        });
        byte[] badCharBytes = File.ReadAllBytes(zipBadChar);
        byte[] needle = Encoding.ASCII.GetBytes("bad_entry.json");
        byte[] patchedName = Encoding.ASCII.GetBytes("bad|entry.json");
        for (int b = 0; b <= badCharBytes.Length - needle.Length; b++) {
            bool hit = true;
            for (int k = 0; k < needle.Length; k++) {
                if (badCharBytes[b + k] != needle[k]) { hit = false; break; }
            }
            if (hit) Buffer.BlockCopy(patchedName, 0, badCharBytes, b, patchedName.Length);
        }
        File.WriteAllBytes(zipBadChar, badCharBytes);
        InspectedPackageReport rBadChar = PackageInspector.InspectFile(zipBadChar, TestVin, FixedNow);
        Check(!rBadChar.IsValid && rBadChar.Errors.Count > 0, "ZIP invalid Windows path char rejected safely");

        InspectedPackageReport rWeirdSource = PackageInspector.InspectBytes(new byte[] { 0x01, 0x02 }, "bad|name<x>.bin", null, FixedNow);
        Check(!rWeirdSource.IsValid && rWeirdSource.Errors.Count > 0, "Malformed sourceName with invalid path chars does not throw");

        string zipBadUtf8 = Path.Combine(tempRoot, "badutf8.zip");
        CreateZip(zipBadUtf8, new Dictionary<string, byte[]> {
            { "bad.json", new byte[] { 0xFF, 0xFE, 0x00 } }
        });
        InspectedPackageReport rBadUtf8 = PackageInspector.InspectFile(zipBadUtf8, null, FixedNow);
        Check(!rBadUtf8.IsValid && rBadUtf8.Errors.Any(e => e.Contains("UTF-8")), "Invalid UTF-8 inside ZIP JSON is rejected strictly");

        string zipNcd80 = Path.Combine(tempRoot, "ncd80.zip");
        Dictionary<string, byte[]> ncd80 = new Dictionary<string, byte[]>();
        ncd80["fp.xml"] = Encoding.UTF8.GetBytes("<fa />");
        for (int i = 0; i < 80; i++) {
            ncd80["CAFD_" + i.ToString("D4", System.Globalization.CultureInfo.InvariantCulture) + ".ncd"] = new byte[] { 1 };
        }
        CreateZip(zipNcd80, ncd80);
        InspectedPackageReport rNcd80 = PackageInspector.InspectFile(zipNcd80, null, FixedNow);
        Check(rNcd80.IsValid && rNcd80.Kind == InspectedPackageKind.SecureCodingNcdZip && rNcd80.ItemCount == 80,
            "NCD ZIP with 80 .ncd entries passes matching runtime 512 limit");

        string zipNcd513 = Path.Combine(tempRoot, "ncd513.zip");
        Dictionary<string, byte[]> ncd513 = new Dictionary<string, byte[]>();
        for (int i = 0; i < 513; i++) {
            ncd513["file_" + i + ".ncd"] = new byte[] { 1 };
        }
        CreateZip(zipNcd513, ncd513);
        InspectedPackageReport rNcd513 = PackageInspector.InspectFile(zipNcd513, null, FixedNow);
        Check(!rNcd513.IsValid && rNcd513.ErrorItems.Any(e => e.Code == "ErrPkgZipTooMany" && e.Args[0] == "512"),
            "NCD ZIP exceeding 512 entries is rejected with limit arg 512");

        RSACryptoServiceProvider fscLimitRsa;
        byte[] fscLimitCert = CreateSelfSignedCert("260101000000Z", "300101000000Z", out fscLimitRsa);
        byte[] fscLimitBytes = BuildSignedFscBytes(0x001B, 0x0001, "8901234", fscLimitRsa);
        string zipFsc80 = Path.Combine(tempRoot, "fsc80.zip");
        Dictionary<string, byte[]> fsc80 = new Dictionary<string, byte[]>();
        fsc80["001B0001.fsc"] = fscLimitBytes;
        for (int i = 0; i < 79; i++) {
            fsc80["cert_" + i + ".der"] = fscLimitCert;
        }
        CreateZip(zipFsc80, fsc80);
        InspectedPackageReport rFsc80 = PackageInspector.InspectFile(zipFsc80, TestVin, FixedNow);
        Check(rFsc80.IsValid && rFsc80.Kind == InspectedPackageKind.FscSwt,
            "FSC ZIP with 80 entries passes matching runtime 256 limit");

        string zipFsc257 = Path.Combine(tempRoot, "fsc257.zip");
        Dictionary<string, byte[]> fsc257 = new Dictionary<string, byte[]>();
        for (int i = 0; i < 257; i++) {
            fsc257["cert_" + i + ".der"] = fscLimitCert;
        }
        CreateZip(zipFsc257, fsc257);
        InspectedPackageReport rFsc257 = PackageInspector.InspectFile(zipFsc257, null, FixedNow);
        Check(!rFsc257.IsValid && rFsc257.ErrorItems.Any(e => e.Code == "ErrPkgZipTooMany" && e.Args[0] == "256"),
            "FSC ZIP exceeding 256 entries is rejected with limit arg 256");

        string zipKds65 = Path.Combine(tempRoot, "kds65.zip");
        Dictionary<string, byte[]> kds65 = new Dictionary<string, byte[]>();
        byte[] kdsEntry = Encoding.UTF8.GetBytes("{\"VIN17\":\"" + TestVin + "\",\"Token\":\"ok\"}");
        for (int i = 0; i < 65; i++) {
            kds65["KdsId_0x" + i.ToString("D2", System.Globalization.CultureInfo.InvariantCulture) + "_response.json"] = kdsEntry;
        }
        CreateZip(zipKds65, kds65);
        InspectedPackageReport rKds65 = PackageInspector.InspectFile(zipKds65, TestVin, FixedNow);
        Check(!rKds65.IsValid && rKds65.ErrorItems.Any(e => e.Code == "ErrPkgZipTooMany" && e.Args[0] == "64"),
            "KDS ZIP exceeding 64 entries is rejected with limit arg 64");

        string zipNcdUnknown = Path.Combine(tempRoot, "ncd-unknown.zip");
        CreateZip(zipNcdUnknown, new Dictionary<string, byte[]> {
            { "CAFD_00000001_001_001_001.ncd", new byte[] { 1, 2 } },
            { "readme.txt", Encoding.UTF8.GetBytes("notes") }
        });
        InspectedPackageReport rNcdUnknown = PackageInspector.InspectFile(zipNcdUnknown, null, FixedNow);
        Check(!rNcdUnknown.IsValid && rNcdUnknown.ErrorItems.Any(e => e.Code == "ErrPkgZipUnknownEntry"),
            "NCD ZIP rejects unsupported file extensions matching runtime");

        string zipNcdDup = Path.Combine(tempRoot, "ncd-dup.zip");
        CreateZip(zipNcdDup, new Dictionary<string, byte[]> {
            { "sub1/CAFD_00000001_001_001_001.ncd", new byte[] { 1 } },
            { "sub2/CAFD_00000001_001_001_001.ncd", new byte[] { 2 } }
        });
        InspectedPackageReport rNcdDup = PackageInspector.InspectFile(zipNcdDup, null, FixedNow);
        Check(!rNcdDup.IsValid && rNcdDup.ErrorItems.Any(e => e.Code == "ErrPkgZipInvalid"),
            "NCD ZIP rejects duplicate .ncd filenames");

        string zipKdsDupId = Path.Combine(tempRoot, "kds-dup-id.zip");
        byte[] kds12Json = Encoding.UTF8.GetBytes("{\"VIN17\":\"" + TestVin + "\",\"MessageFormatVersion\":2,\"Token\":\"ok\"}");
        CreateZip(zipKdsDupId, new Dictionary<string, byte[]> {
            { "KdsId_0x12_a.json", kds12Json },
            { "KdsId_0x012_b.json", kds12Json }
        });
        InspectedPackageReport rKdsDupId = PackageInspector.InspectFile(zipKdsDupId, TestVin, FixedNow);
        Check(!rKdsDupId.IsValid && rKdsDupId.ErrorItems.Any(e => e.Code == "ErrPkgZipInvalid"),
            "KDS ZIP rejects duplicate numeric KdsId across distinct filenames");

        string zipNcd18 = Path.Combine(tempRoot, "ncd-18mb.zip");
        byte[] nineMb = new byte[9 * 1024 * 1024];
        CreateZip(zipNcd18, new Dictionary<string, byte[]> {
            { "fp.xml", Encoding.UTF8.GetBytes("<fa />") },
            { "CAFD_00000001_001_001_001.ncd", nineMb },
            { "CAFD_00000002_001_001_001.ncd", nineMb }
        });
        InspectedPackageReport rNcd18 = PackageInspector.InspectFile(zipNcd18, null, FixedNow);
        Check(rNcd18.IsValid && rNcd18.Kind == InspectedPackageKind.SecureCodingNcdZip,
            "Multi-entry 18 MB NCD ZIP (<=32 MB) passes matching runtime limit");

        string zipNcd36 = Path.Combine(tempRoot, "ncd-36mb.zip");
        byte[] twelveMb = new byte[12 * 1024 * 1024];
        CreateZip(zipNcd36, new Dictionary<string, byte[]> {
            { "fp.xml", Encoding.UTF8.GetBytes("<fa />") },
            { "CAFD_00000001_001_001_001.ncd", twelveMb },
            { "CAFD_00000002_001_001_001.ncd", twelveMb },
            { "CAFD_00000003_001_001_001.ncd", twelveMb }
        });
        InspectedPackageReport rNcd36 = PackageInspector.InspectFile(zipNcd36, null, FixedNow);
        Check(!rNcd36.IsValid && rNcd36.ErrorItems.Any(e => e.Code == "ErrPkgZipTotalTooLarge" && e.Args.Length == 1 && e.Args[0] == "32"),
            "Multi-entry >32 MB NCD ZIP reports ErrPkgZipTotalTooLarge with arg 32");

        string zipKds18 = Path.Combine(tempRoot, "kds-18mb.zip");
        string bigPad = new string('A', 9 * 1024 * 1024);
        byte[] kdsNineA = Encoding.UTF8.GetBytes("{\"VIN17\":\"" + TestVin + "\",\"MessageFormatVersion\":2,\"Token\":\"" + bigPad + "\"}");
        CreateZip(zipKds18, new Dictionary<string, byte[]> {
            { "KdsId_0x12_a.json", kdsNineA },
            { "KdsId_0x40_b.json", kdsNineA }
        });
        InspectedPackageReport rKds18 = PackageInspector.InspectFile(zipKds18, TestVin, FixedNow);
        Check(!rKds18.IsValid && rKds18.ErrorItems.Any(e => e.Code == "ErrPkgZipTotalTooLarge" && e.Args.Length == 1 && e.Args[0] == "16"),
            "Multi-entry >16 MB KDS ZIP reports ErrPkgZipTotalTooLarge with arg 16");

        string zipSubstrDots = Path.Combine(tempRoot, "dots-substr.zip");
        CreateZip(zipSubstrDots, new Dictionary<string, byte[]> {
            { "foo..bar/a.json", Encoding.UTF8.GetBytes("{\"VIN17\":\"" + TestVin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"1\",\"TokenRaw\":\"0xAA\",\"SigningCert\":\"0xBB\"}]}") }
        });
        InspectedPackageReport rSubstrDots = PackageInspector.InspectFile(zipSubstrDots, TestVin, FixedNow);
        Check(!rSubstrDots.IsValid && rSubstrDots.ErrorItems.Any(e => e.Code == "ErrPkgZipEntryPath"),
            "ZIP path containing '..' substring (foo..bar/a.json) is rejected matching runtime");

        string shortExpected = TestVin.Substring(10);
        string sfaTokJson = "{\"VIN17\":\"" + TestVin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"1\",\"TokenRaw\":\"0xAA\",\"SigningCert\":\"0xBB\"}]}";
        InspectedPackageReport rSfaShort = PackageInspector.InspectText(sfaTokJson, shortExpected, "sfa.json", FixedNow);
        Check(!rSfaShort.IsValid && rSfaShort.ErrorItems.Any(e => e.Code == "ErrPkgVinMismatch"),
            "SFA TokenPackage rejects 7-char short expected VIN");

        string kdsLowerKey = "{\"vin17\":\"" + TestVin.ToLowerInvariant() + "\",\"DiagnosisAddress\":\"0x12\",\"Token\":\"AQID\"}";
        InspectedPackageReport rKdsCase = PackageInspector.InspectText(kdsLowerKey, TestVin, "kds_ecu1.json", FixedNow);
        Check(rKdsCase.IsValid && rKdsCase.Kind == InspectedPackageKind.KdsOffline,
            "KDS accepts case-insensitive VIN17 key and 17-char value");

        string kdsShortExpected = "{\"VIN17\":\"" + TestVin + "\",\"DiagnosisAddress\":\"0x12\",\"Token\":\"AQID\"}";
        InspectedPackageReport rKds7 = PackageInspector.InspectText(kdsShortExpected, shortExpected, "kds_ecu1.json", FixedNow);
        Check(!rKds7.IsValid && rKds7.ErrorItems.Any(e => e.Code == "ErrPkgVinMismatch"),
            "KDS rejects 7-char short expected VIN");

        string kdsAltKey = "{\"vin\":\"" + TestVin + "\",\"KdsId\":\"0x12\",\"Token\":\"AQID\"}";
        InspectedPackageReport rKdsAlt = PackageInspector.InspectText(kdsAltKey, TestVin, "kds_ecu1.json", FixedNow);
        Check(!rKdsAlt.IsValid && rKdsAlt.ErrorItems.Any(e => e.Code == "ErrPkgJsonSchema"),
            "KDS requires VIN17 key rather than vin alias");

        string kdsShortVal = "{\"VIN17\":\"" + shortExpected + "\",\"KdsId\":\"0x12\",\"Token\":\"AQID\"}";
        InspectedPackageReport rKdsShortVal = PackageInspector.InspectText(kdsShortVal, shortExpected, "kds_ecu1.json", FixedNow);
        Check(!rKdsShortVal.IsValid && rKdsShortVal.ErrorItems.Any(e => e.Code == "ErrPkgVinMismatch"),
            "KDS rejects non-17-char VIN17 value");

        RSACryptoServiceProvider scRsa;
        byte[] scCert = CreateSelfSignedCert("260101000000Z", "300101000000Z", out scRsa);
        string sec4Short = "{\"vin17\":\"" + TestVin + "\",\"certificate\":\"" + Convert.ToBase64String(scCert) + "\",\"certificateChain\":[\"" + Convert.ToBase64String(scCert) + "\"]}";
        InspectedPackageReport rSec4Short = PackageInspector.InspectText(sec4Short, shortExpected, "sec4.json", FixedNow);
        Check(!rSec4Short.IsValid && rSec4Short.ErrorItems.Any(e => e.Code == "ErrPkgVinMismatch"),
            "Sec4Diag rejects 7-char short expected VIN");

        string scVehicleId = "{\"vehicleId\":\"  " + TestVin + "  \",\"status\":{\"code\":\"0200\"},\"signedNcd\":[{\"BTLD-SGBM-NO\":\"BTLD_1\",\"CAFD-SGBM-ID\":\"CAFD_1\",\"ncd\":\"AQID\"}]}";
        InspectedPackageReport rScVehId = PackageInspector.InspectText(scVehicleId, TestVin, "scb-vid.json", FixedNow);
        Check(rScVehId.IsValid && rScVehId.Kind == InspectedPackageKind.SecureCodingJson,
            "SecureCoding accepts trimmed vehicleId VIN key");
        InspectedPackageReport rScShort = PackageInspector.InspectText(scVehicleId, shortExpected, "scb-vid.json", FixedNow);
        Check(!rScShort.IsValid && rScShort.ErrorItems.Any(e => e.Code == "ErrPkgVinMismatch"),
            "SecureCoding rejects 7-char short expected VIN");

        string sfaNameHasSem = "{\"VIN17\":\"" + TestVin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"1\",\"TokenRaw\":\"0xAA\",\"SigningCert\":\"0xBB\"}]}";
        InspectedPackageReport rAssembly = PackageInspector.InspectText(sfaNameHasSem, TestVin, "assembly_token.json", FixedNow);
        Check(rAssembly.IsValid && rAssembly.Kind == InspectedPackageKind.SfaToken,
            "Filename containing 'sem' substring (assembly_token.json) stays SfaToken");

        string protSemToken = "{\"VIN17\":\"" + TestVin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":\"\",\"TokenId\":\"1\",\"TokenRaw\":\"0xAA\",\"SigningCert\":\"0xBB\"}]}";
        InspectedPackageReport rTokenSem = PackageInspector.InspectText(protSemToken, TestVin, "token_sem.json", FixedNow);
        Check(rTokenSem.IsValid && rTokenSem.Kind == InspectedPackageKind.ProgrammingProtection,
            "Delimited 'sem' word token (token_sem.json) still detects ProgrammingProtection");

        string zipNcdPathConflict = Path.Combine(tempRoot, "ncd-path-vin-conflict.zip");
        CreateZip(zipNcdPathConflict, new Dictionary<string, byte[]> {
            { "ncd/" + TestVin + "/a.ncd", new byte[] { 1 } },
            { "ncd/" + OtherVin + "/b.ncd", new byte[] { 2 } }
        });
        InspectedPackageReport rPathVinNcd = PackageInspector.InspectFile(zipNcdPathConflict, null, FixedNow);
        Check(!rPathVinNcd.IsValid && rPathVinNcd.ErrorItems.Any(e => e.Code == "ErrPkgVinConflict" && e.Args != null && e.Args.Length == 2),
            "NCD ZIP path VIN conflict passes 2 args in ErrPkgVinConflict");

        string zipJsonPathConflict = Path.Combine(tempRoot, "json-path-vin-conflict.zip");
        CreateZip(zipJsonPathConflict, new Dictionary<string, byte[]> {
            { TestVin + "/kds_ecu1.json", Encoding.UTF8.GetBytes("{\"DiagnosisAddress\":\"0x12\",\"Token\":\"AQID\"}") },
            { OtherVin + "/kds_ecu2.json", Encoding.UTF8.GetBytes("{\"DiagnosisAddress\":\"0x40\",\"Token\":\"AQID\"}") }
        });
        InspectedPackageReport rPathVinJson = PackageInspector.InspectFile(zipJsonPathConflict, null, FixedNow);
        Check(!rPathVinJson.IsValid && rPathVinJson.ErrorItems.Any(e => e.Code == "ErrPkgVinConflict" && e.Args != null && e.Args.Length == 2),
            "JSON ZIP path VIN conflict triggers ErrPkgVinConflict with 2 args");
    }

    private static void CreateZip(string path, Dictionary<string, byte[]> entries)
    {
        using (FileStream fs = File.Create(path))
        using (ZipArchive archive = new ZipArchive(fs, ZipArchiveMode.Create)) {
            foreach (KeyValuePair<string, byte[]> kv in entries) {
                ZipArchiveEntry entry = archive.CreateEntry(kv.Key);
                using (Stream es = entry.Open()) es.Write(kv.Value, 0, kv.Value.Length);
            }
        }
    }

    private static byte[] BuildSignedFscBytes(int appNo, int upgIdx, string vin, RSACryptoServiceProvider rsa)
    {
        return BuildSignedFscBytesWithLayouts(appNo, upgIdx, vin, rsa,
            new byte[] { 0x01, 0x04, 0x20, 0x26, 0x01, 0x01, 0x00, 0x00 },
            new byte[] { 0x00 });
    }

    private static byte[] BuildSignedFscBytesWithLayouts(int appNo, int upgIdx, string vin, RSACryptoServiceProvider rsa, byte[] validityBlock, byte[] extensionBlock)
    {
        List<byte> body = new List<byte>();
        body.Add(0x01);
        body.Add(0x04);
        body.Add((byte)((appNo >> 8) & 0xFF));
        body.Add((byte)(appNo & 0xFF));
        body.Add((byte)((upgIdx >> 8) & 0xFF));
        body.Add((byte)(upgIdx & 0xFF));
        for (int i = 0; i < 8; i++) body.Add((byte)(0x30 + i));
        body.Add(0x00);
        for (int i = 0; i < 8; i++) body.Add((byte)(0x41 + i));
        for (int i = 0; i < 4; i++) body.Add(0x01);
        byte[] vinBytes = Encoding.ASCII.GetBytes(vin);
        body.Add((byte)(vinBytes.Length == 17 ? 2 : 1));
        body.AddRange(vinBytes);
        body.AddRange(validityBlock);
        for (int i = 0; i < 8; i++) body.Add((byte)(0x50 + i));
        body.AddRange(Encoding.ASCII.GetBytes("202601011200Z "));
        body.AddRange(extensionBlock);
        byte[] unsignedData = body.ToArray();
        byte[] sig = rsa.SignData(unsignedData, CryptoConfig.MapNameToOID("MD5"));
        byte[] full = new byte[unsignedData.Length + sig.Length];
        Buffer.BlockCopy(unsignedData, 0, full, 0, unsignedData.Length);
        Buffer.BlockCopy(sig, 0, full, unsignedData.Length, sig.Length);
        return full;
    }

    private static byte[] CreateSelfSignedCert(string notBeforeUtcStr, string notAfterUtcStr, out RSACryptoServiceProvider rsa)
    {
        rsa = new RSACryptoServiceProvider(1024);
        RSAParameters p = rsa.ExportParameters(false);
        byte[] pubKeySeq = DerSeq(DerInt(TrimAndPrefixZero(p.Modulus)), DerInt(TrimAndPrefixZero(p.Exponent)));
        byte[] spki = DerSeq(
            DerSeq(DerOid(new byte[] { 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x01, 0x01 }), new byte[] { 0x05, 0x00 }),
            DerTag(0x03, ConcatBytes(new byte[] { 0x00 }, pubKeySeq)));
        byte[] algId = DerSeq(DerOid(new byte[] { 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x01, 0x04 }), new byte[] { 0x05, 0x00 });
        byte[] name = DerSeq(DerTag(0x31, DerSeq(DerOid(new byte[] { 0x55, 0x04, 0x03 }), DerTag(0x0C, Encoding.UTF8.GetBytes("TestFSC")))));
        byte[] validity = DerSeq(DerTag(0x17, Encoding.ASCII.GetBytes(notBeforeUtcStr)), DerTag(0x17, Encoding.ASCII.GetBytes(notAfterUtcStr)));
        byte[] tbs = DerSeq(DerInt(new byte[] { 0x01 }), algId, name, validity, name, spki);
        byte[] sig = rsa.SignData(tbs, CryptoConfig.MapNameToOID("MD5"));
        return DerSeq(tbs, algId, DerTag(0x03, ConcatBytes(new byte[] { 0x00 }, sig)));
    }

    private static byte[] TrimAndPrefixZero(byte[] raw)
    {
        int start = 0;
        while (start < raw.Length - 1 && raw[start] == 0) start++;
        bool needZero = (raw[start] & 0x80) != 0;
        byte[] outBytes = new byte[(raw.Length - start) + (needZero ? 1 : 0)];
        Buffer.BlockCopy(raw, start, outBytes, needZero ? 1 : 0, raw.Length - start);
        return outBytes;
    }

    private static byte[] DerTag(byte tag, byte[] content)
    {
        List<byte> lenBytes = new List<byte>();
        int len = content.Length;
        if (len < 128) lenBytes.Add((byte)len);
        else {
            List<byte> tmp = new List<byte>();
            while (len > 0) { tmp.Insert(0, (byte)(len & 0xFF)); len >>= 8; }
            lenBytes.Add((byte)(0x80 | tmp.Count));
            lenBytes.AddRange(tmp);
        }
        byte[] res = new byte[1 + lenBytes.Count + content.Length];
        res[0] = tag;
        lenBytes.CopyTo(res, 1);
        Buffer.BlockCopy(content, 0, res, 1 + lenBytes.Count, content.Length);
        return res;
    }

    private static byte[] ConcatBytes(params byte[][] parts)
    {
        int total = 0;
        foreach (byte[] p in parts) total += p.Length;
        byte[] res = new byte[total];
        int off = 0;
        foreach (byte[] p in parts) { Buffer.BlockCopy(p, 0, res, off, p.Length); off += p.Length; }
        return res;
    }

    private static void RunVehicleOrderAndBlankRescueTests(string tempRoot)
    {
        string istaVoXml = "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
            "<vehicleOrders><order><coding vinLong=\"" + TestVin + "\" checkDigit=\"0\" location=\"DE\" time=\"2026-06-01T00:00:00Z\">" +
            "<checksum>0</checksum><model type=\"5U91\" buildVersion=\"0720\">G20</model>" +
            "<paintCode>0475</paintCode><upholstery>KHSW</upholstery>" +
            "<options><option>1CB</option><option>2TB</option><option>8KL</option></options>" +
            "<eWords><eWord>A090</eWord></eWords><hoWords><hoWord>KLED</hoWord></hoWords>" +
            "</coding></order></vehicleOrders>";

        InspectedPackageReport voOk = PackageInspector.InspectText(istaVoXml, TestVin, "vo.xml", FixedNow);
        Check(voOk.IsValid && voOk.Kind == InspectedPackageKind.VehicleOrderXml && voOk.VinMatched == true && voOk.ItemCount == 3 &&
            voOk.TargetIds.Contains("G20/5U91") && voOk.TargetIds.Contains("#0720"),
            "ISTA vehicleOrders XML inspects as VehicleOrderXml with VIN match");

        InspectedPackageReport voMismatch = PackageInspector.InspectText(istaVoXml, OtherVin, "vo.xml", FixedNow);
        Check(!voMismatch.IsValid && voMismatch.VinMatched == false && voMismatch.ErrorItems.Any(e => e.Code == "ErrPkgVinMismatch"),
            "ISTA vehicleOrders XML rejects VIN mismatch");

        string esysWithVin = "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
            "<faList><header vinLong=\"" + TestVin + "\"/><fa><standardFA entwicklungsbaureihe=\"G20\" faVersion=\"3\" lackcode=\"0475\" polstercode=\"KHSW\" typschluessel=\"5U91\" zeitkriterium=\"0720\">" +
            "<salapa>1CB</salapa><salapa>2TB</salapa><eWort>A090</eWort><hoWort>KLED</hoWort></standardFA></fa></faList>";
        InspectedPackageReport esysOk = PackageInspector.InspectText(esysWithVin, TestVin, "fa.xml", FixedNow);
        Check(esysOk.IsValid && esysOk.Kind == InspectedPackageKind.VehicleOrderXml && esysOk.VinMatched == true && esysOk.ItemCount == 2,
            "E-Sys FA XML with header vinLong inspects as VehicleOrderXml");

        string esysIdAttrVin = "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
            "<faList xmlns=\"http://bmw.com/2005/psdz.data.fa\"><id name=\"FA\" vinLong=\"" + TestVin + "\"><fa><standardFA entwicklungsbaureihe=\"G20\" faVersion=\"3\" lackcode=\"0475\" polstercode=\"KHSW\" typschluessel=\"5U91\" zeitkriterium=\"0720\">" +
            "<salapa>1CB</salapa><salapa>2TB</salapa></standardFA></fa></id></faList>";
        InspectedPackageReport esysIdAttrOk = PackageInspector.InspectText(esysIdAttrVin, TestVin, "fa_idattr.xml", FixedNow);
        Check(esysIdAttrOk.IsValid && esysIdAttrOk.Kind == InspectedPackageKind.VehicleOrderXml && esysIdAttrOk.Vin == TestVin && esysIdAttrOk.VinMatched == true,
            "E-Sys FA XML extracts vinLong from <id> attribute cleanly");
        InspectedPackageReport esysIdAttrMismatch = PackageInspector.InspectText(esysIdAttrVin, OtherVin, "fa_idattr.xml", FixedNow);
        Check(!esysIdAttrMismatch.IsValid && esysIdAttrMismatch.ErrorItems.Any(e => e.Code == "ErrPkgVinMismatch"),
            "E-Sys FA XML with <id vinLong> rejects mismatched expected VIN");

        string esysConflictVin = "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
            "<faList><header vinLong=\"" + TestVin + "\"/><id name=\"FA\" vinLong=\"" + OtherVin + "\"><fa><standardFA entwicklungsbaureihe=\"G20\" faVersion=\"3\" lackcode=\"0475\" polstercode=\"KHSW\" typschluessel=\"5U91\" zeitkriterium=\"0720\">" +
            "<salapa>1CB</salapa></standardFA></fa></id></faList>";
        InspectedPackageReport esysConflictRep = PackageInspector.InspectText(esysConflictVin, TestVin, "fa_conflict.xml", FixedNow);
        Check(!esysConflictRep.IsValid && esysConflictRep.ErrorItems.Any(e => e.Code == "ErrVoVinInvalid"),
            "E-Sys FA XML rejects conflicting VINs across <header> and <id>");

        string latin1VoStr = istaVoXml.Replace("encoding=\"utf-8\"", "encoding=\"iso-8859-1\"").Replace("location=\"DE\"", "location=\"M\u00fcnchen\"");
        byte[] latin1VoBytes = Encoding.GetEncoding(28591).GetBytes(latin1VoStr);
        InspectedPackageReport latin1VoRep = PackageInspector.InspectBytes(latin1VoBytes, "vo_latin1.xml", TestVin, FixedNow);
        Check(latin1VoRep.IsValid && latin1VoRep.Kind == InspectedPackageKind.VehicleOrderXml && latin1VoRep.VinMatched == true,
            "PackageInspector accepts ISO-8859-1 BMW ISTA VO XML with non-ASCII bytes");

        string esysNoVin = "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
            "<faList><fa><standardFA entwicklungsbaureihe=\"G20\" faVersion=\"3\" lackcode=\"0475\" polstercode=\"KHSW\" typschluessel=\"5U91\" zeitkriterium=\"0720\">" +
            "<salapa>1CB 2TB</salapa></standardFA></fa></faList>";
        InspectedPackageReport esysNoVinRep = PackageInspector.InspectText(esysNoVin, TestVin, "fa_novin.xml", FixedNow);
        Check(esysNoVinRep.IsValid && esysNoVinRep.Kind == InspectedPackageKind.VehicleOrderXml && esysNoVinRep.VinMatched == null &&
            esysNoVinRep.WarningItems.Any(w => w.Code == "WarnPkgVoNoVin"),
            "E-Sys FA XML without embedded VIN remains valid with warning when expectedVin supplied");

        string xxeVo = "<!DOCTYPE foo [<!ENTITY xxe SYSTEM \"file:///c:/windows/win.ini\">]>" + istaVoXml;
        InspectedPackageReport xxeRep = PackageInspector.InspectText(xxeVo, TestVin, "xxe.xml", FixedNow);
        Check(!xxeRep.IsValid && xxeRep.ErrorItems.Any(e => e.Code == "ErrPkgXmlInvalid"),
            "VO XML rejects DTD/XXE payload");

        string badZeitVo = istaVoXml.Replace("buildVersion=\"0720\"", "buildVersion=\"1320\"");
        InspectedPackageReport badZeitRep = PackageInspector.InspectText(badZeitVo, TestVin, "badzeit.xml", FixedNow);
        Check(!badZeitRep.IsValid, "VO XML rejects invalid month in buildVersion/zeitkriterium");

        string nsVo = istaVoXml.Replace("<order>", "<order xmlns=\"http://example.invalid\">");
        InspectedPackageReport nsVoRep = PackageInspector.InspectText(nsVo, TestVin, "ns_vo.xml", FixedNow);
        Check(!nsVoRep.IsValid, "ISTA vehicleOrders XML rejects unexpected XML namespace on child elements");

        string badOptLenVo = istaVoXml.Replace("<option>1CB</option>", "<option>S1CB</option>");
        InspectedPackageReport badOptLenRep = PackageInspector.InspectText(badOptLenVo, TestVin, "badoptlen.xml", FixedNow);
        Check(!badOptLenRep.IsValid, "ISTA vehicleOrders XML enforces exact 3-char <option> length per XSD");

        string badEwLenVo = istaVoXml.Replace("<eWord>A090</eWord>", "<eWord>A90</eWord>");
        InspectedPackageReport badEwLenRep = PackageInspector.InspectText(badEwLenVo, TestVin, "badewlen.xml", FixedNow);
        Check(!badEwLenRep.IsValid, "ISTA vehicleOrders XML enforces exact 4-char <eWord> length per XSD");

        StringBuilder deepVo = new StringBuilder("<vehicleOrders>");
        for (int d = 0; d < 70; d++) deepVo.Append("<a>");
        for (int d = 0; d < 70; d++) deepVo.Append("</a>");
        deepVo.Append("</vehicleOrders>");
        InspectedPackageReport deepVoRep = PackageInspector.InspectText(deepVo.ToString(), TestVin, "deep_vo.xml", FixedNow);
        Check(!deepVoRep.IsValid && deepVoRep.ErrorItems.Any(e => e.Code == "ErrPkgXmlInvalid"),
            "VO XML rejects nesting depth > 64 without stack overflow");

        StringBuilder deepSvt = new StringBuilder("<svt>");
        for (int d = 0; d < 70; d++) deepSvt.Append("<n>");
        for (int d = 0; d < 70; d++) deepSvt.Append("</n>");
        deepSvt.Append("</svt>");
        IDictionary<int, IList<string>> deepSvtMap;
        IDictionary<int, string> deepSvtVar;
        string deepSvtErr;
        Check(!OfflineSvtXmlParser.TryParse(deepSvt.ToString(), out deepSvtMap, out deepSvtVar, out deepSvtErr) &&
            deepSvtErr.IndexOf("depth", StringComparison.OrdinalIgnoreCase) >= 0,
            "SVT XML rejects nesting depth > 64 without stack overflow");

        string svtXml = "<svt><ecu><id><diagAddr>63</diagAddr></id><baseVariant>HU_MGU</baseVariant><standardSVK>" +
            "<partIdentification><processClass>SWFL</processClass><id>0000ABCD</id><mainVersion>1</mainVersion><subVersion>2</subVersion><patchVersion>3</patchVersion></partIdentification>" +
            "</standardSVK></ecu></svt>";

        BlankRescueProfile profile = new BlankRescueProfile {
            Vin17 = TestVin,
            Series = "G20",
            TypeKey = "5U91",
            BuildILevel = "S18A-20-07-500",
            TargetILevel = "S18A-24-11-530",
            FaXml = istaVoXml,
            SvtXml = svtXml
        };
        profile.EcuAddresses.Add(0x10);
        profile.EcuAddresses.Add(0x40);
        profile.EcuVariants[0x10] = "ZGW_01";
        profile.EcuSvkMap[0x10] = new List<string> { "BTLD-00001234-001.002.003" };

        string rescueJson = profile.ToJson();
        BlankRescueProfile roundTrip = BlankRescueProfile.Parse(rescueJson);
        Check(roundTrip.Vin17 == TestVin && roundTrip.Series == "G20" && roundTrip.TypeKey == "5U91" &&
            roundTrip.BuildILevel == "S18A-20-07-500" && roundTrip.TargetILevel == "S18A-24-11-530" &&
            roundTrip.EcuAddresses.Count == 2 && roundTrip.EcuAddresses[0] == 0x10 && roundTrip.EcuAddresses[1] == 0x40,
            "BlankRescueProfile ToJson/Parse round-trips cleanly");

        IDictionary<int, IList<string>> effSvk = roundTrip.ResolveEffectiveSvkMap();
        IDictionary<int, string> effVar = roundTrip.ResolveEffectiveEcuVariants();
        IList<int> effAddrs = roundTrip.ResolveEffectiveEcuAddresses();
        Check(effSvk.ContainsKey(0x10) && effSvk[0x10][0] == "BTLD-00001234-001.002.003" &&
            effSvk.ContainsKey(0x63) && effSvk[0x63][0] == "SWFL-0000ABCD-001.002.003" &&
            effVar[0x10] == "ZGW_01" && effVar[0x63] == "HU_MGU" && effAddrs.Count == 3,
            "BlankRescueProfile merges ecuSvkMap, ecuVariants, ecuAddresses, and embedded svtXml");

        IDictionary<string, string> regKeys = BlankRescueProfile.ComputeRegistryKeys(roundTrip, true, true, true, false);
        Check(regKeys["BMW.Rheingold.Programming.BuildILevel"] == "S18A-20-07-500" &&
            regKeys["BMW.Rheingold.Programming.TargetILevel"] == "S18A-24-11-530" &&
            regKeys["BMW.Rheingold.CoreFramework.Start.EarlyZgwRepair"] == "true" &&
            regKeys["BMW.Rheingold.Programming.ZgwRepair.writeSvt.Enabled"] == "true" &&
            regKeys["BMW.Rheingold.Programming.DeactivateIntegrationLevelValidation"] == "true" &&
            regKeys["BMW.Rheingold.Programming.UseFallbackILevel"] == "false",
            "BlankRescueProfile.ComputeRegistryKeys emits exact ISTA 4.60 rescue keys");

        InspectedPackageReport rescueRep = PackageInspector.InspectText(rescueJson, TestVin, "rescue.json", FixedNow);
        Check(rescueRep.IsValid && rescueRep.Kind == InspectedPackageKind.BlankGatewayRescue &&
            rescueRep.VinMatched == true && rescueRep.TargetIds.Contains("S18A-20-07-500") && rescueRep.TargetIds.Contains("0x10"),
            "PackageInspector recognizes and verifies BlankGatewayRescue JSON");

        InspectedPackageReport rescueBadVin = PackageInspector.InspectText(rescueJson.Replace(TestVin, "WBA1234567890123I"), null, "badvin.json", FixedNow);
        Check(!rescueBadVin.IsValid && rescueBadVin.ErrorItems.Any(e => e.Code == "ErrRescueVinInvalid"),
            "BlankRescueProfile rejects non-ISO-3779 VIN containing I/O/Q");

        InspectedPackageReport rescueBadILevel = PackageInspector.InspectText(rescueJson.Replace("S18A-20-07-500", "S18A-20-13-500"), null, "badilevel.json", FixedNow);
        Check(!rescueBadILevel.IsValid && rescueBadILevel.ErrorItems.Any(e => e.Code == "ErrRescueILevelInvalid"),
            "BlankRescueProfile rejects invalid buildILevel month");

        string dupKeyRescue = "{\"schema\":\"ista-blank-rescue/1\",\"schema\":\"ista-blank-rescue/1\",\"vin17\":\"" + TestVin + "\",\"series\":\"G20\",\"typeKey\":\"5U91\",\"buildILevel\":\"S18A-20-07-500\"}";
        InspectedPackageReport dupRep = PackageInspector.InspectText(dupKeyRescue, TestVin, "dup.json", FixedNow);
        Check(!dupRep.IsValid, "BlankRescueProfile rejects duplicate JSON keys via StrictJson");

        string rescueFile = Path.Combine(tempRoot, "rescue_disk.json");
        File.WriteAllText(rescueFile, rescueJson, new UTF8Encoding(false));
        InspectedPackageReport rescueFileRep = PackageInspector.InspectFile(rescueFile, TestVin, FixedNow);
        Check(rescueFileRep.IsValid && rescueFileRep.Kind == InspectedPackageKind.BlankGatewayRescue && rescueFileRep.VinMatched == true,
            "PackageInspector.InspectFile verifies BlankGatewayRescue JSON from disk");
    }

    private static byte[] DerSeq(params byte[][] items) { return DerTag(0x30, ConcatBytes(items)); }
    private static byte[] DerInt(byte[] val) { return DerTag(0x02, TrimAndPrefixZero(val)); }
    private static byte[] DerOid(byte[] oid) { return DerTag(0x06, oid); }
}
