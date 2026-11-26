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
            RunSecurityBoundaryTests(tempRoot);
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
            { "kds_ecu1.json", Encoding.UTF8.GetBytes(sfaJson) },
            { "kds_ecu2.json", Encoding.UTF8.GetBytes(sfaJson.Replace("0x12", "0x40").Replace("0x001A", "0x001B")) }
        });
        InspectedPackageReport kds = PackageInspector.InspectFile(kdsZip, TestVin, FixedNow);
        Check(kds.IsValid && kds.Kind == InspectedPackageKind.KdsOffline && kds.ItemCount == 2 && kds.TargetIds.Count == 2,
            "KDS ZIP with consistent VIN passes and aggregates targets");

        string kdsConflictZip = Path.Combine(tempRoot, "kds-conflict.zip");
        CreateZip(kdsConflictZip, new Dictionary<string, byte[]> {
            { "kds_1.json", Encoding.UTF8.GetBytes(sfaJson) },
            { "kds_2.json", Encoding.UTF8.GetBytes(sfaJson.Replace(TestVin, OtherVin)) }
        });
        InspectedPackageReport kdsBad = PackageInspector.InspectFile(kdsConflictZip, null, FixedNow);
        Check(!kdsBad.IsValid, "KDS ZIP rejects conflicting VINs across entries");

        string noVinTokenJson = "{\"MessageFormatVersion\":2,\"Status\":{\"Overall\":\"1\",\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"1\",\"TokenRaw\":\"0xAA\",\"SigningCert\":\"0xBB\"}]}";
        string pathVinOnlyZip = Path.Combine(tempRoot, "kds-path-vin-only.zip");
        CreateZip(pathVinOnlyZip, new Dictionary<string, byte[]> {
            { "WBA12345678901234/kds_ecu1.json", Encoding.UTF8.GetBytes(noVinTokenJson) }
        });
        InspectedPackageReport rPathVinOnly = PackageInspector.InspectFile(pathVinOnlyZip, null, FixedNow);
        Check(!rPathVinOnly.IsValid && rPathVinOnly.ErrorItems.Any(e => e.Code == "ErrPkgTokenVinMissing"),
            "KDS ZIP rejects entry missing VIN17 even when directory name has VIN17");

        string multiMissingVinZip = Path.Combine(tempRoot, "kds-multi-missing-vin.zip");
        CreateZip(multiMissingVinZip, new Dictionary<string, byte[]> {
            { "kds_1.json", Encoding.UTF8.GetBytes(sfaJson) },
            { "kds_2.json", Encoding.UTF8.GetBytes(noVinTokenJson) }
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

        string protJson = "{\"VIN17\":\"" + TestVin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":\"0x12\"}]}";
        InspectedPackageReport rProt = PackageInspector.InspectText(protJson, TestVin, "protection_resp.json", FixedNow);
        Check(rProt.IsValid && rProt.Kind == InspectedPackageKind.ProgrammingProtection,
            "Standalone protection JSON uses SourceName for ProgrammingProtection classification");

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

        string v1IntAddr = "{\"VIN17\":\"" + TestVin + "\",\"MessageFormatVersion\":1,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":18}]}";
        InspectedPackageReport rV1Int = PackageInspector.InspectText(v1IntAddr, TestVin, "sfa-v1.json", FixedNow);
        Check(rV1Int.IsValid && rV1Int.TargetIds.Contains("0x12:0x001A"),
            "TokenPackage integer DiagnosisAddress formats as hex target");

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

        string expiredSec4 = "{\"vin17\":\"" + TestVin + "\",\"certificate\":\"" + Convert.ToBase64String(expiredCert) + "\",\"certificateChain\":[]}";
        InspectedPackageReport rExpired = PackageInspector.InspectText(expiredSec4, TestVin, "sec4.json", FixedNow);
        Check(!rExpired.IsValid && rExpired.CertValidity == CertValidityState.Expired && rExpired.Errors[0].Contains("NotAfter="),
            "Sec4Diag expired certificate is rejected with NotAfter details");

        byte[] futureCert = CreateSelfSignedCert("280101000000Z", "320101000000Z", out rsa);
        string futureSec4 = "{\"vin17\":\"" + TestVin + "\",\"certificate\":\"" + Convert.ToBase64String(futureCert) + "\",\"certificateChain\":[]}";
        InspectedPackageReport rFuture = PackageInspector.InspectText(futureSec4, TestVin, "future.json", FixedNow);
        Check(!rFuture.IsValid && rFuture.CertValidity == CertValidityState.Expired && rFuture.Errors[0].Contains("NotBefore="),
            "Sec4Diag not-yet-valid certificate reports NotBefore message");
    }

    private static void RunSecureCodingTests(string tempRoot)
    {
        string scJson = "{\"VIN17\":\"" + TestVin + "\",\"status\":\"OK\",\"signedNcd\":[{\"BTLD-SGBM-NO\":\"BTLD_00001234_001_002_003\",\"CAFD-SGBM-ID\":\"CAFD_00005678_001_002_003\",\"ncd\":\"AQID\"}]}";
        InspectedPackageReport scReport = PackageInspector.InspectText(scJson, TestVin, "scb.json", FixedNow);
        Check(scReport.IsValid && scReport.Kind == InspectedPackageKind.SecureCodingJson && scReport.ItemCount == 1 && scReport.TargetIds[0].Contains("CAFD_00005678"),
            "SecureCoding SCB JSON lists BTLD/CAFD");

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

        string leadSpaceBomJson = "  \ufeff{\"VIN17\":\"" + TestVin + "\",\"status\":\"OK\",\"signedNcd\":[{\"CAFD-SGBM-ID\":\"c1\",\"ncd\":\"AQID\"}]}";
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
        Check(rIntOverall.IsValid && rIntOverall.OverallStatus == "Overall=1" && rIntOverall.WarningItems.Any(w => w.Code == "WarnPkgNonZeroOverall"),
            "PackageInspector warns on nonzero integer Status.Overall=1");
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
              xmlReport.TargetIds.Contains("AppNo=001B/UI=0001") && xmlReport.CertValidity == CertValidityState.Valid,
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
        Check(multiReport.IsValid && multiReport.TargetIds.Contains("AppNo=001B/UI=0001") &&
              multiReport.TargetIds.Contains("AppNo=009C/UI=0002") && multiReport.ItemCount == 2,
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

        string zipMany = Path.Combine(tempRoot, "toomany.zip");
        Dictionary<string, byte[]> many = new Dictionary<string, byte[]>();
        for (int i = 0; i < 65; i++) {
            many["file_" + i + ".ncd"] = new byte[] { 1 };
        }
        CreateZip(zipMany, many);
        InspectedPackageReport rMany = PackageInspector.InspectFile(zipMany, null, FixedNow);
        Check(!rMany.IsValid, "ZIP exceeding 64 entries is rejected");

        string zipTotalTooBig = Path.Combine(tempRoot, "totalbig.zip");
        byte[] nineMb = new byte[9 * 1024 * 1024];
        CreateZip(zipTotalTooBig, new Dictionary<string, byte[]> {
            { "fp.xml", Encoding.UTF8.GetBytes("<fa />") },
            { "CAFD_00000001_001_001_001.ncd", nineMb },
            { "CAFD_00000002_001_001_001.ncd", nineMb }
        });
        InspectedPackageReport rTotalBig = PackageInspector.InspectFile(zipTotalTooBig, null, FixedNow);
        Check(!rTotalBig.IsValid && rTotalBig.ErrorItems.Any(e => e.Code == "ErrPkgZipTotalTooLarge"),
            "Multi-entry >16 MB uncompressed ZIP reports ErrPkgZipTotalTooLarge rather than ErrPkgZipInvalid");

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

    private static byte[] DerSeq(params byte[][] items) { return DerTag(0x30, ConcatBytes(items)); }
    private static byte[] DerInt(byte[] val) { return DerTag(0x02, TrimAndPrefixZero(val)); }
    private static byte[] DerOid(byte[] oid) { return DerTag(0x06, oid); }
}
