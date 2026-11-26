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

        string kdsNativeZip = Path.Combine(tempRoot, "kds-native.zip");
        CreateZip(kdsNativeZip, new Dictionary<string, byte[]> {
            { "kds_ecu1.json", Encoding.UTF8.GetBytes("{\"VIN17\":\"" + TestVin + "\",\"DiagnosisAddress\":\"0x40\"}") }
        });
        InspectedPackageReport kdsNative = PackageInspector.InspectFile(kdsNativeZip, TestVin, FixedNow);
        Check(kdsNative.IsValid && kdsNative.Kind == InspectedPackageKind.KdsOffline && kdsNative.TargetIds.Contains("0x40"),
            "KDS ZIP without TokenPackage wrapper passes with KDS filename and VIN17");

        string reqJson = "{\"VIN17\":\"" + TestVin + "\",\"TokenRequests\":[{\"Type\":\"vin\",\"Features\":[{\"Feature\":\"0x1\"}]}]}";
        InspectedPackageReport reqReport = PackageInspector.InspectText(reqJson, TestVin, "req.json", FixedNow);
        Check(!reqReport.IsValid && reqReport.Errors.Count > 0 && reqReport.Errors[0].Contains("request file"),
            "Request JSON is rejected with clear request-vs-response error");

        // PR #5 P3: integer DiagnosisAddress on v1 token + additional request shapes
        string v1IntAddr = "{\"VIN17\":\"" + TestVin + "\",\"MessageFormatVersion\":1,\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":18}]}";
        InspectedPackageReport rV1Int = PackageInspector.InspectText(v1IntAddr, TestVin, "sfa-v1.json", FixedNow);
        Check(rV1Int.IsValid && rV1Int.TargetIds.Contains("0x12:0x001A"),
            "TokenPackage integer DiagnosisAddress formats as hex target");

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
        Check(rSoon.IsValid && rSoon.CertValidity == CertValidityState.ExpiringSoon && rSoon.Warnings.Count > 0,
            "Sec4Diag chain expiring within 7 days reports ExpiringSoon warning");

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

        // PR #5 P1/P2: SecureCoding object failure status + *fp*.xml wildcard + .ncd path VIN extraction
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

        // PR #5 Round 2 regressions: keypacks/nested ecuValidation, boolean/numeric status, string Overall, BOM+whitespace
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

        string strOverall = "{\"VIN17\":\"" + TestVin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":\"1\",\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"1\",\"TokenRaw\":\"0xAA\",\"SigningCert\":\"0xBB\"}]}";
        InspectedPackageReport rStrOverall = PackageInspector.InspectText(strOverall, TestVin, "str-overall.json", FixedNow);
        Check(rStrOverall.IsValid && rStrOverall.OverallStatus == "Overall=1" && rStrOverall.Warnings.Any(w => w.Contains("Overall=1")),
            "PackageInspector parses string Status.Overall via Int64.TryParse");
    }

    private static void RunFscAndXmlTests(string tempRoot)
    {
        RSACryptoServiceProvider rsa;
        CreateSelfSignedCert("260101000000Z", "300101000000Z", out rsa);
        byte[] fscBytes = BuildSignedFscBytes(0x001B, 0x0001, "8901234", rsa);
        string fscPath = Path.Combine(tempRoot, "001B0001.fsc");
        File.WriteAllBytes(fscPath, fscBytes);
        InspectedPackageReport binFsc = PackageInspector.InspectFile(fscPath, TestVin, FixedNow);
        Check(binFsc.IsValid && binFsc.Kind == InspectedPackageKind.FscSwt && binFsc.VinMatched == true && binFsc.TargetIds.Contains("0x001B/0x0001"),
            "Binary FSC parses AppNo/UpgradeIndex, VIN7, and 128-byte signature");

        string xmlFsc = "<fscContainer><vinShort>8901234</vinShort><applicationNo>001B</applicationNo><upgradeIndex>0001</upgradeIndex><fsc>" + Convert.ToBase64String(fscBytes) + "</fsc></fscContainer>";
        InspectedPackageReport xmlReport = PackageInspector.InspectText(xmlFsc, TestVin, "nav.xml", FixedNow);
        Check(xmlReport.IsValid && xmlReport.Kind == InspectedPackageKind.FscSwt && xmlReport.ItemCount == 1 && xmlReport.TargetIds.Contains("AppNo=001B/UI=0001"),
            "XML FSC parses vinShort and ApplicationNo/UpgradeIndex without double counting");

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

        string multiXml = "<fscList><vin>" + TestVin + "</vin><entry><applicationNo>001B</applicationNo><upgradeIndex>0001</upgradeIndex></entry><entry><applicationNo>009C</applicationNo><upgradeIndex>0002</upgradeIndex></entry></fscList>";
        InspectedPackageReport multiReport = PackageInspector.InspectText(multiXml, TestVin, "multi.xml", FixedNow);
        Check(multiReport.IsValid && multiReport.TargetIds.Contains("AppNo=001B/UI=0001") && multiReport.TargetIds.Contains("AppNo=009C/UI=0002") && multiReport.ItemCount == 2,
            "Multi-entry XML FSC collects every ApplicationNo/UpgradeIndex pair");

        byte[] crtBytes = CreateSelfSignedCert("260101000000Z", "300101000000Z", out rsa);
        InspectedPackageReport crtRep = PackageInspector.InspectBytes(crtBytes, "ca.crt", null, FixedNow);
        Check(crtRep.IsValid && crtRep.Kind == InspectedPackageKind.X509Certificate, "InspectBytes recognizes .crt certHint");
    }

    private static void RunSecurityBoundaryTests(string tempRoot)
    {
        // Duplicate JSON keys rejected
        string dupJson = "{\"VIN17\":\"" + TestVin + "\",\"VIN17\":\"" + TestVin + "\",\"TokenPackage\":[{\"Feature\":\"0x1\"}]}";
        InspectedPackageReport rDup = PackageInspector.InspectText(dupJson, TestVin, "dup.json", FixedNow);
        Check(!rDup.IsValid, "Duplicate JSON key is rejected by StrictJson");

        // XXE DTD rejected
        string xxeXml = "<?xml version=\"1.0\"?><!DOCTYPE foo [<!ENTITY xxe SYSTEM \"file:///c:/windows/win.ini\">]><fscContainer><vinShort>8901234</vinShort></fscContainer>";
        InspectedPackageReport rXxe = PackageInspector.InspectText(xxeXml, TestVin, "xxe.xml", FixedNow);
        Check(!rXxe.IsValid, "XML with DOCTYPE/XXE is prohibited");

        // ZipSlip traversal rejected
        string zipSlip = Path.Combine(tempRoot, "zipslip.zip");
        CreateZip(zipSlip, new Dictionary<string, byte[]> {
            { "../../evil.json", Encoding.UTF8.GetBytes("{\"VIN17\":\"" + TestVin + "\"}") }
        });
        InspectedPackageReport rSlip = PackageInspector.InspectFile(zipSlip, TestVin, FixedNow);
        Check(!rSlip.IsValid, "ZipSlip '..' path traversal entry is rejected");

        // Invalid Windows path char in ZIP & invalid UTF-8 in ZIP rejected cleanly without exception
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

        // ZIP entry count > 64 rejected
        string zipMany = Path.Combine(tempRoot, "toomany.zip");
        Dictionary<string, byte[]> many = new Dictionary<string, byte[]>();
        for (int i = 0; i < 65; i++) {
            many["file_" + i + ".ncd"] = new byte[] { 1 };
        }
        CreateZip(zipMany, many);
        InspectedPackageReport rMany = PackageInspector.InspectFile(zipMany, null, FixedNow);
        Check(!rMany.IsValid, "ZIP exceeding 64 entries is rejected");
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
        body.Add(0x01); body.Add(0x00); body.Add(0x00);
        for (int i = 0; i < 8; i++) body.Add((byte)(0x50 + i));
        body.AddRange(Encoding.ASCII.GetBytes("202601011200Z "));
        body.Add(0x00);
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
