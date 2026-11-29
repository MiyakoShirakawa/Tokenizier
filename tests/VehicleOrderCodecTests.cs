using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Schema;
using Bridge.IstaManualAuth;

internal static class VehicleOrderCodecTests
{
    private const string ValidVin = "WBA5U91000F123456";
    private const string AltVin = "WBS31AY010FN98765";
    private static readonly DateTime FixedUtc = new DateTime(2026, 7, 15, 10, 30, 0, DateTimeKind.Utc);
    private static int checks;

    private const string IstaVehicleOrdersXsd =
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
        "<xs:schema xmlns:xs=\"http://www.w3.org/2001/XMLSchema\" elementFormDefault=\"qualified\" attributeFormDefault=\"unqualified\">" +
        "<xs:element name=\"vehicleOrders\" type=\"VehicleOrderList\"/>" +
        "<xs:element name=\"order\" type=\"VehicleOrder\"/>" +
        "<xs:complexType name=\"VehicleOrderList\"><xs:sequence><xs:element ref=\"order\" maxOccurs=\"unbounded\"/></xs:sequence></xs:complexType>" +
        "<xs:complexType name=\"VehicleOrder\"><xs:sequence><xs:element name=\"coding\" type=\"VehicleOrderContent\"/></xs:sequence></xs:complexType>" +
        "<xs:complexType name=\"VehicleModel\"><xs:simpleContent><xs:extension base=\"xs:string\">" +
        "<xs:attribute name=\"type\" use=\"required\"><xs:simpleType><xs:restriction base=\"xs:string\"><xs:length value=\"4\"/></xs:restriction></xs:simpleType></xs:attribute>" +
        "<xs:attribute name=\"buildVersion\" use=\"required\"><xs:simpleType><xs:restriction base=\"xs:string\"><xs:length value=\"4\"/></xs:restriction></xs:simpleType></xs:attribute>" +
        "</xs:extension></xs:simpleContent></xs:complexType>" +
        "<xs:complexType name=\"VehicleOrderContent\"><xs:sequence>" +
        "<xs:element name=\"checksum\" type=\"xs:string\"/>" +
        "<xs:element name=\"model\" type=\"VehicleModel\"/>" +
        "<xs:element name=\"paintCode\"><xs:simpleType><xs:restriction base=\"xs:string\"><xs:length value=\"4\"/></xs:restriction></xs:simpleType></xs:element>" +
        "<xs:element name=\"upholstery\"><xs:simpleType><xs:restriction base=\"xs:string\"><xs:length value=\"4\"/></xs:restriction></xs:simpleType></xs:element>" +
        "<xs:element name=\"vehicleCategory\" minOccurs=\"0\" type=\"xs:string\"/>" +
        "<xs:element name=\"controlClass\" minOccurs=\"0\" type=\"xs:string\"/>" +
        "<xs:element name=\"options\"><xs:complexType><xs:sequence><xs:element name=\"option\" maxOccurs=\"unbounded\"><xs:simpleType><xs:restriction base=\"xs:string\"><xs:length value=\"3\"/></xs:restriction></xs:simpleType></xs:element></xs:sequence></xs:complexType></xs:element>" +
        "<xs:element name=\"eWords\" minOccurs=\"0\"><xs:complexType><xs:sequence><xs:element name=\"eWord\" minOccurs=\"0\" maxOccurs=\"unbounded\"><xs:simpleType><xs:restriction base=\"xs:string\"><xs:length value=\"4\"/></xs:restriction></xs:simpleType></xs:element></xs:sequence></xs:complexType></xs:element>" +
        "<xs:element name=\"hoWords\" minOccurs=\"0\"><xs:complexType><xs:sequence><xs:element name=\"hoWord\" minOccurs=\"0\" maxOccurs=\"unbounded\"><xs:simpleType><xs:restriction base=\"xs:string\"><xs:length value=\"4\"/></xs:restriction></xs:simpleType></xs:element></xs:sequence></xs:complexType></xs:element>" +
        "</xs:sequence>" +
        "<xs:attribute name=\"vinLong\" use=\"required\"><xs:simpleType><xs:restriction base=\"xs:string\"><xs:length value=\"17\"/></xs:restriction></xs:simpleType></xs:attribute>" +
        "<xs:attribute name=\"checkDigit\" type=\"xs:string\" use=\"required\"/>" +
        "<xs:attribute name=\"location\" type=\"xs:string\" use=\"required\"/>" +
        "<xs:attribute name=\"time\" type=\"xs:dateTime\" use=\"required\"/>" +
        "</xs:complexType></xs:schema>";

    private static void Check(bool condition, string label)
    {
        if (!condition) {
            throw new Exception("FAIL: " + label);
        }
        checks++;
        Console.WriteLine("PASS " + label);
    }

    private static void CheckThrows<TException>(Action action, string label) where TException : Exception
    {
        bool threw = false;
        try {
            action();
        }
        catch (TException) {
            threw = true;
        }
        Check(threw, label);
    }

    internal static int Main()
    {
        string tempRoot = Path.Combine(
            Directory.Exists("F:\\") ? "F:\\Temp" : Path.GetTempPath(),
            "VehicleOrderCodecTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);

        try {
            RunEsysXmlTests();
            RunIstaXmlAndXsdTests(tempRoot);
            RunCompactFaStringTests();
            RunCrossFormatRoundTripTests();
            RunValidationTests();
            RunRetrofitEditorAndDiffTests();
            RunSecurityBoundaryTests(tempRoot);
            Console.WriteLine("Total VehicleOrderCodec checks passed: " + checks);
            return 0;
        }
        catch (Exception ex) {
            Console.WriteLine("EXCEPTION: " + ex.Message);
            return 1;
        }
        finally {
            try {
                if (Directory.Exists(tempRoot)) {
                    RemoveDirectoryWithJunctions(tempRoot);
                }
            }
            catch (Exception) { }
        }
    }

    private static void RunEsysXmlTests()
    {
        string esysXml =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<faList xmlns=\"http://bmw.com/2005/psdz.data.fa\">" +
            "  <id name=\"FA_G20\" vinLong=\"" + ValidVin + "\">" +
            "    <header vinLong=\"" + ValidVin + "\" />" +
            "    <fa>" +
            "      <standardFA entwicklungsbaureihe=\"G20\" faVersion=\"3\" lackcode=\"0475\" polstercode=\"KHSW\" typschluessel=\"5U91\" zeitkriterium=\"0720\">" +
            "        <eWort>B080</eWort>" +
            "        <eWort>A090</eWort>" +
            "        <hoWort>OIBP</hoWort>" +
            "        <hoWort>KLED</hoWort>" +
            "        <salapa>2TB</salapa>" +
            "        <salapa>1CB</salapa>" +
            "        <salapa>2TB</salapa>" +
            "      </standardFA>" +
            "    </fa>" +
            "  </id>" +
            "</faList>";

        Check(VehicleOrderCodec.DetectFormat(esysXml) == VehicleOrderFormat.EsysXml, "DetectFormat identifies E-Sys XML");
        VehicleOrderParseResult res = VehicleOrderCodec.Parse(esysXml);
        Check(res.Ok && res.Format == VehicleOrderFormat.EsysXml && res.Data != null, "Parse succeeds for standard E-Sys FA XML");
        Check(res.Data.Vin17 == ValidVin && res.Data.Series == "G20" && res.Data.TypeKey == "5U91", "E-Sys header fields parsed");
        Check(res.Data.Zeitkriterium == "0720" && res.Data.PaintCode == "0475" && res.Data.UpholsteryCode == "KHSW" && res.Data.FaVersion == 3, "E-Sys coding fields parsed");
        Check(SequenceEquals(res.Data.SaCodes, new string[] { "1CB", "2TB" }), "E-Sys SA codes deduplicated and sorted ordinally");
        Check(SequenceEquals(res.Data.EWords, new string[] { "A090", "B080" }), "E-Sys E-Words sorted ordinally");
        Check(SequenceEquals(res.Data.HoWords, new string[] { "KLED", "OIBP" }), "E-Sys HO-Words sorted ordinally");

        string noNsListEsys =
            "<faList>" +
            "  <header vin=\"" + AltVin.ToLowerInvariant() + "\" />" +
            "  <fa>" +
            "    <standardFA entwicklungsbaureihe=\"f30\" faVersion=\"3\" lackcode=\"0300\" polstercode=\"lcsw\" typeKey=\"3b51\" zeitkriterium=\"1115\">" +
            "      <salapa>609 1CA 205</salapa>" +
            "      <eWort>a090</eWort>" +
            "    </standardFA>" +
            "  </fa>" +
            "</faList>";
        VehicleOrderParseResult altRes = VehicleOrderCodec.Parse(noNsListEsys);
        Check(altRes.Ok && altRes.Data.Vin17 == AltVin && altRes.Data.Series == "F30" && altRes.Data.TypeKey == "3B51", "E-Sys variant without namespace, typeKey, and vin attribute parses");
        Check(SequenceEquals(altRes.Data.SaCodes, new string[] { "1CA", "205", "609" }), "E-Sys whitespace-separated salapa list parsed and sorted");

        string noVinEsys =
            "<fa><standardFA entwicklungsbaureihe=\"U06\" lackcode=\"0C3Z\" polstercode=\"KHSW\" typschluessel=\"11EE\" zeitkriterium=\"0323\"><salapa>1CB</salapa></standardFA></fa>";
        VehicleOrderParseResult noVinRes = VehicleOrderCodec.Parse(noVinEsys);
        Check(noVinRes.Ok && noVinRes.Data.Vin17 == String.Empty && noVinRes.Data.Series == "U06" && noVinRes.Data.FaVersion == 3, "Standalone <fa> without VIN parses with default FaVersion=3");

        string conflictVinEsys =
            "<faList><id vinLong=\"" + ValidVin + "\"><header vinLong=\"" + AltVin + "\"/><fa><standardFA entwicklungsbaureihe=\"G20\" lackcode=\"0475\" polstercode=\"KHSW\" typschluessel=\"5U91\" zeitkriterium=\"0720\"/></fa></id></faList>";
        Check(!VehicleOrderCodec.Parse(conflictVinEsys).Ok, "E-Sys XML rejects conflicting VIN attributes");

        string missingStdFa = "<faList><id name=\"FA\"><fa></fa></id></faList>";
        Check(!VehicleOrderCodec.Parse(missingStdFa).Ok, "E-Sys XML rejects missing <standardFA>");

        string badFaVer = "<faList><fa><standardFA entwicklungsbaureihe=\"G20\" faVersion=\"abc\" lackcode=\"0475\" polstercode=\"KHSW\" typschluessel=\"5U91\" zeitkriterium=\"0720\"/></fa></faList>";
        Check(!VehicleOrderCodec.Parse(badFaVer).Ok, "E-Sys XML rejects non-numeric faVersion");

        string exportedEsys = VehicleOrderCodec.ToEsysXml(res.Data);
        Check(exportedEsys.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", StringComparison.Ordinal), "ToEsysXml emits UTF-8 XML declaration");
        VehicleOrderParseResult reparsed = VehicleOrderCodec.Parse(exportedEsys);
        Check(reparsed.Ok && !VehicleOrderCodec.ComputeDiff(res.Data, reparsed.Data).HasChanges, "ToEsysXml round-trips losslessly");
    }

    private static void RunIstaXmlAndXsdTests(string tempRoot)
    {
        VehicleOrderData vo = BuildSampleVo();
        vo.VehicleCategory = "PKW";
        vo.ControlClass = "A1";

        string istaXml = VehicleOrderCodec.ToIstaXml(vo, FixedUtc);
        Check(istaXml.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", StringComparison.Ordinal), "ToIstaXml emits UTF-8 XML declaration");
        Check(VehicleOrderCodec.DetectFormat(istaXml) == VehicleOrderFormat.IstaXml, "DetectFormat identifies ISTA VehicleOrder XML");
        Check(ValidateAgainstIstaXsd(istaXml), "ToIstaXml with all optional elements validates strictly against ISTA 4.60 vehicleOrders.xsd");

        VehicleOrderParseResult parsed = VehicleOrderCodec.Parse(istaXml);
        Check(parsed.Ok && parsed.Format == VehicleOrderFormat.IstaXml, "Parse reads exported ISTA VehicleOrder XML");
        Check(!VehicleOrderCodec.ComputeDiff(vo, parsed.Data).HasChanges, "ISTA XML round-trip has zero diff");
        Check(parsed.Data.TimestampUtc.HasValue && parsed.Data.TimestampUtc.Value.ToUniversalTime() == FixedUtc, "ISTA XML preserves UTC timestamp");

        VehicleOrderData minimalVo = BuildSampleVo();
        minimalVo.EWords.Clear();
        minimalVo.HoWords.Clear();
        string minimalIstaXml = VehicleOrderCodec.ToIstaXml(minimalVo, FixedUtc);
        Check(ValidateAgainstIstaXsd(minimalIstaXml), "ToIstaXml without E-Words/HO-Words validates strictly against ISTA 4.60 vehicleOrders.xsd");
        Check(minimalIstaXml.IndexOf("<eWords", StringComparison.Ordinal) < 0 && minimalIstaXml.IndexOf("<hoWords", StringComparison.Ordinal) < 0, "Empty eWords/hoWords omitted cleanly");

        VehicleOrderData zeroPrefixedSa = BuildSampleVo();
        zeroPrefixedSa.SaCodes.Clear();
        zeroPrefixedSa.AddSaCode("01CB");
        zeroPrefixedSa.AddSaCode("2TB");
        string normalizedIstaXml = VehicleOrderCodec.ToIstaXml(zeroPrefixedSa, FixedUtc);
        Check(ValidateAgainstIstaXsd(normalizedIstaXml), "ToIstaXml normalizes leading-zero 4-char SA (01CB -> 1CB) to satisfy XSD length=3");
        VehicleOrderParseResult normParsed = VehicleOrderCodec.Parse(normalizedIstaXml);
        Check(normParsed.Ok && SequenceEquals(normParsed.Data.SaCodes, new string[] { "1CB", "2TB" }), "Normalized ISTA XML contains 3-char 1CB");

        string isoPath = Path.Combine(tempRoot, "F123456.xml");
        string isoXml = istaXml.Replace("encoding=\"utf-8\"", "encoding=\"iso-8859-1\"");
        File.WriteAllBytes(isoPath, Encoding.GetEncoding("iso-8859-1").GetBytes(isoXml));
        VehicleOrderParseResult isoRes = VehicleOrderCodec.ParseFile(isoPath);
        Check(isoRes.Ok && isoRes.Format == VehicleOrderFormat.IstaXml && isoRes.Data.Vin17 == ValidVin, "ParseFile reads ISO-8859-1 ISTA VehicleOrder XML");

        VehicleOrderData noVinVo = BuildSampleVo();
        noVinVo.SetVin17(String.Empty);
        Check(!VehicleOrderCodec.ValidateForIstaXml(noVinVo).IsValid, "ValidateForIstaXml rejects missing VIN17");
        CheckThrows<InvalidOperationException>(delegate { VehicleOrderCodec.ToIstaXml(noVinVo, FixedUtc); }, "ToIstaXml throws when VIN17 is missing");

        VehicleOrderData noSaVo = BuildSampleVo();
        noSaVo.SaCodes.Clear();
        Check(!VehicleOrderCodec.ValidateForIstaXml(noSaVo).IsValid, "ValidateForIstaXml rejects empty SA list");
        CheckThrows<InvalidOperationException>(delegate { VehicleOrderCodec.ToIstaXml(noSaVo, FixedUtc); }, "ToIstaXml throws when SA list is empty");

        VehicleOrderData nonZeroFourCharSa = BuildSampleVo();
        nonZeroFourCharSa.AddSaCode("S1CB");
        Check(!VehicleOrderCodec.ValidateForIstaXml(nonZeroFourCharSa).IsValid, "ValidateForIstaXml rejects non-zero-prefixed 4-char SA");
        CheckThrows<InvalidOperationException>(delegate { VehicleOrderCodec.ToIstaXml(nonZeroFourCharSa, FixedUtc); }, "ToIstaXml throws on incompatible 4-char SA");

        VehicleOrderData shortEWord = BuildSampleVo();
        shortEWord.AddEWord("A90");
        Check(!VehicleOrderCodec.ValidateForIstaXml(shortEWord).IsValid, "ValidateForIstaXml rejects 3-char eWord");
        CheckThrows<InvalidOperationException>(delegate { VehicleOrderCodec.ToIstaXml(shortEWord, FixedUtc); }, "ToIstaXml throws on 3-char eWord");

        string badNsIsta = istaXml.Replace("<vehicleOrders>", "<vehicleOrders xmlns=\"http://example.invalid/vo\">");
        Check(VehicleOrderCodec.DetectFormat(badNsIsta) == VehicleOrderFormat.Unknown, "DetectFormat rejects namespaced <vehicleOrders>");
        Check(!VehicleOrderCodec.Parse(badNsIsta).Ok, "Parse rejects ISTA XML with unexpected namespace");

        string badChildOrderNs = istaXml.Replace("<order>", "<order xmlns=\"http://example.invalid/vo\">");
        Check(!VehicleOrderCodec.Parse(badChildOrderNs).Ok, "Parse rejects ISTA XML with namespaced <order>");

        string badCodingNs = istaXml.Replace("<coding ", "<coding xmlns=\"http://example.invalid/vo\" ");
        Check(!VehicleOrderCodec.Parse(badCodingNs).Ok, "Parse rejects ISTA XML with namespaced <coding>");

        string badOptionNs = istaXml.Replace("<option>1CB</option>", "<option xmlns=\"http://example.invalid/vo\">1CB</option>");
        Check(!VehicleOrderCodec.Parse(badOptionNs).Ok, "Parse rejects ISTA XML with namespaced <option>");

        string fourCharOptionIsta = istaXml.Replace("<option>1CB</option>", "<option>01CB</option>");
        Check(!VehicleOrderCodec.Parse(fourCharOptionIsta).Ok, "Parse rejects ISTA XML with 4-char <option>01CB</option>");

        string fourCharNonZeroOptionIsta = istaXml.Replace("<option>1CB</option>", "<option>S1CB</option>");
        Check(!VehicleOrderCodec.Parse(fourCharNonZeroOptionIsta).Ok, "Parse rejects ISTA XML with 4-char <option>S1CB</option>");

        string threeCharEWordIsta = istaXml.Replace("<eWord>A090</eWord>", "<eWord>A90</eWord>");
        Check(!VehicleOrderCodec.Parse(threeCharEWordIsta).Ok, "Parse rejects ISTA XML with 3-char <eWord>");

        string threeCharHoWordIsta = istaXml.Replace("<hoWord>KLED</hoWord>", "<hoWord>KLE</hoWord>");
        Check(!VehicleOrderCodec.Parse(threeCharHoWordIsta).Ok, "Parse rejects ISTA XML with 3-char <hoWord>");

        string outOfOrderIsta = "<vehicleOrders><order><coding vinLong=\"" + ValidVin + "\" checkDigit=\"0\" location=\"OFFLINE\" time=\"2026-07-15T10:30:00Z\"><checksum>0</checksum><paintCode>0475</paintCode><model type=\"5U91\" buildVersion=\"0720\">G20</model><upholstery>KHSW</upholstery><options><option>1CB</option></options></coding></order></vehicleOrders>";
        Check(!VehicleOrderCodec.Parse(outOfOrderIsta).Ok, "Parse rejects ISTA XML with out-of-order XSD sequence");

        string badTimeIsta = istaXml.Replace("2026-07-15T10:30:00Z", "not-a-date");
        Check(!VehicleOrderCodec.Parse(badTimeIsta).Ok, "Parse rejects ISTA XML with invalid xs:dateTime");

        string emptyOptionsIsta = "<vehicleOrders><order><coding vinLong=\"" + ValidVin + "\" checkDigit=\"0\" location=\"OFFLINE\" time=\"2026-07-15T10:30:00Z\"><checksum>0</checksum><model type=\"5U91\" buildVersion=\"0720\">G20</model><paintCode>0475</paintCode><upholstery>KHSW</upholstery><options></options></coding></order></vehicleOrders>";
        Check(!VehicleOrderCodec.Parse(emptyOptionsIsta).Ok, "Parse rejects ISTA XML with empty <options>");

        byte[] utf16LeXmlBytes = CombineBytes(Encoding.Unicode.GetPreamble(), Encoding.Unicode.GetBytes(istaXml.Replace("encoding=\"utf-8\"", "encoding=\"utf-16\"")));
        VehicleOrderParseResult utf16XmlRes = VehicleOrderCodec.ParseBytes(utf16LeXmlBytes);
        Check(utf16XmlRes.Ok && utf16XmlRes.Format == VehicleOrderFormat.IstaXml && utf16XmlRes.Data.Vin17 == ValidVin, "ParseBytes reads UTF-16 LE BOM ISTA XML");

        string utf16CompactPath = Path.Combine(tempRoot, "compact-utf16le.txt");
        byte[] utf16LeCompactBytes = CombineBytes(Encoding.Unicode.GetPreamble(), Encoding.Unicode.GetBytes("G20#0720*5U91%0475&KHSW$1CB$2TB-A090+KLED"));
        File.WriteAllBytes(utf16CompactPath, utf16LeCompactBytes);
        VehicleOrderParseResult utf16LeCompactRes = VehicleOrderCodec.ParseFile(utf16CompactPath);
        Check(utf16LeCompactRes.Ok && utf16LeCompactRes.Format == VehicleOrderFormat.CompactFaString && utf16LeCompactRes.Data.Series == "G20", "ParseFile reads UTF-16 LE BOM compact FA string");

        byte[] utf16BeCompactBytes = CombineBytes(Encoding.BigEndianUnicode.GetPreamble(), Encoding.BigEndianUnicode.GetBytes("  G20_#0720&KHSW%0475*5U91$1CB  "));
        VehicleOrderParseResult utf16BeCompactRes = VehicleOrderCodec.ParseBytes(utf16BeCompactBytes);
        Check(utf16BeCompactRes.Ok && utf16BeCompactRes.Format == VehicleOrderFormat.CompactFaString && utf16BeCompactRes.Data.TypeKey == "5U91", "ParseBytes reads UTF-16 BE BOM compact FA string");
    }

    private static void RunCompactFaStringTests()
    {
        string compact = "G20_#0720&KHSW%0475*5U91$1CB$2TB-A090+KLED";
        Check(VehicleOrderCodec.DetectFormat(compact) == VehicleOrderFormat.CompactFaString, "DetectFormat identifies compact FA string");

        VehicleOrderData data;
        VehicleOrderFormat fmt;
        string err;
        bool ok = VehicleOrderCodec.TryParse(compact, out data, out fmt, out err);
        Check(ok && fmt == VehicleOrderFormat.CompactFaString && String.IsNullOrEmpty(err), "TryParse parses brief compact FA example");
        Check(data.Series == "G20" && data.Zeitkriterium == "0720" && data.TypeKey == "5U91" && data.PaintCode == "0475" && data.UpholsteryCode == "KHSW", "Compact FA header parsed accurately");
        Check(SequenceEquals(data.SaCodes, new string[] { "1CB", "2TB" }), "Compact FA SA codes parsed");
        Check(SequenceEquals(data.EWords, new string[] { "A090" }), "Compact FA E-Words parsed");
        Check(SequenceEquals(data.HoWords, new string[] { "KLED" }), "Compact FA HO-Words parsed");

        string canonical = VehicleOrderCodec.ToCompactFaString(data);
        Check(canonical == "G20#0720*5U91%0475&KHSW$1CB$2TB-A090+KLED", "ToCompactFaString outputs canonical ISTA format");

        VehicleOrderParseResult canonicalRoundTrip = VehicleOrderCodec.Parse(canonical);
        Check(canonicalRoundTrip.Ok && !VehicleOrderCodec.ComputeDiff(data, canonicalRoundTrip.Data).HasChanges, "Compact FA canonical round-trip lossless");

        string withCategoryAndControl = "G020#0720*5U91%0475&KHSW\u00A7PKW!C1$1CB-A090+KLED";
        VehicleOrderParseResult catRes = VehicleOrderCodec.Parse(withCategoryAndControl);
        Check(catRes.Ok && catRes.Data.Series == "G020" && catRes.Data.VehicleCategory == "PKW" && catRes.Data.ControlClass == "C1", "Compact FA parses optional category and control class");
        Check(VehicleOrderCodec.ToCompactFaString(catRes.Data) == withCategoryAndControl, "Compact FA round-trips category and control class");

        Check(!VehicleOrderCodec.Parse("G20__#0720*5U91%0475&KHSW$1CB").Ok, "Compact FA rejects double underscore in series");
        Check(!VehicleOrderCodec.Parse("G20#0720#0321*5U91%0475&KHSW$1CB").Ok, "Compact FA rejects duplicate Zeitkriterium");
        Check(!VehicleOrderCodec.Parse("G20#0720*5U91%0475&KHSW$").Ok, "Compact FA rejects empty trailing token");
        Check(!VehicleOrderCodec.Parse("G20#0720 *5U91%0475&KHSW$1CB").Ok, "Compact FA rejects internal whitespace");
        Check(!VehicleOrderCodec.Parse("G20#0720*5U91%0475$1CB").Ok, "Compact FA rejects missing upholstery code");
        Check(VehicleOrderCodec.DetectFormat("random plain text") == VehicleOrderFormat.Unknown, "DetectFormat returns Unknown for plain text");
    }

    private static void RunCrossFormatRoundTripTests()
    {
        VehicleOrderData origin = BuildSampleVo();
        string esys = VehicleOrderCodec.ToEsysXml(origin);
        VehicleOrderParseResult fromEsys = VehicleOrderCodec.Parse(esys);
        Check(fromEsys.Ok, "Cross-format step 1: E-Sys XML parse");

        string ista = VehicleOrderCodec.ToIstaXml(fromEsys.Data, FixedUtc);
        Check(ValidateAgainstIstaXsd(ista), "Cross-format step 2: ISTA XML validates against vehicleOrders.xsd");
        VehicleOrderParseResult fromIsta = VehicleOrderCodec.Parse(ista);
        Check(fromIsta.Ok && !VehicleOrderCodec.ComputeDiff(origin, fromIsta.Data).HasChanges, "Cross-format E-Sys -> ISTA lossless");

        string backToEsys = VehicleOrderCodec.ToEsysXml(fromIsta.Data);
        VehicleOrderParseResult fromBackEsys = VehicleOrderCodec.Parse(backToEsys);
        Check(fromBackEsys.Ok && !VehicleOrderCodec.ComputeDiff(origin, fromBackEsys.Data).HasChanges, "Cross-format ISTA -> E-Sys lossless");

        string compact = VehicleOrderCodec.ToCompactFaString(fromIsta.Data);
        VehicleOrderParseResult fromCompact = VehicleOrderCodec.Parse(compact);
        Check(fromCompact.Ok, "Cross-format step 3: Compact FA parse");
        fromCompact.Data.SetVin17(origin.Vin17);
        Check(!VehicleOrderCodec.ComputeDiff(origin, fromCompact.Data).HasChanges, "Cross-format Compact FA + VIN matches origin losslessly");
    }

    private static void RunValidationTests()
    {
        Check(VehicleOrderCodec.IsValidSeries("G20") && VehicleOrderCodec.IsValidSeries("G020") && VehicleOrderCodec.IsValidSeries("F30") && VehicleOrderCodec.IsValidSeries("U06") && VehicleOrderCodec.IsValidSeries("RR11"), "Valid BMW series accepted");
        Check(!VehicleOrderCodec.IsValidSeries("G2") && !VehicleOrderCodec.IsValidSeries("G0020") && !VehicleOrderCodec.IsValidSeries("120") && !VehicleOrderCodec.IsValidSeries("g20") && !VehicleOrderCodec.IsValidSeries("G2_"), "Invalid BMW series rejected");

        Check(VehicleOrderCodec.FormatBn2020Series("G20") == "G020" && VehicleOrderCodec.FormatBn2020Series("U06") == "U006" && VehicleOrderCodec.FormatBn2020Series("G020") == "G020" && VehicleOrderCodec.FormatBn2020Series("RR4") == "RR04", "FormatBn2020Series matches ISTA BN2020 formatting");

        Check(VehicleOrderCodec.IsValidZeitkriterium("0100") && VehicleOrderCodec.IsValidZeitkriterium("0720") && VehicleOrderCodec.IsValidZeitkriterium("1299"), "Valid MMYY Zeitkriterium accepted");
        Check(!VehicleOrderCodec.IsValidZeitkriterium("0020") && !VehicleOrderCodec.IsValidZeitkriterium("1320") && !VehicleOrderCodec.IsValidZeitkriterium("9920") && !VehicleOrderCodec.IsValidZeitkriterium("720") && !VehicleOrderCodec.IsValidZeitkriterium("072A"), "Invalid Zeitkriterium rejected");

        Check(VehicleOrderCodec.IsValidTypeKey("5U91") && !VehicleOrderCodec.IsValidTypeKey("5U9") && !VehicleOrderCodec.IsValidTypeKey("5u91"), "TypeKey validation strict");
        Check(VehicleOrderCodec.IsValidPaintCode("0475") && VehicleOrderCodec.IsValidPaintCode("0C3Z") && !VehicleOrderCodec.IsValidPaintCode("475"), "PaintCode validation strict");
        Check(VehicleOrderCodec.IsValidUpholsteryCode("KHSW") && !VehicleOrderCodec.IsValidUpholsteryCode("KH-W"), "UpholsteryCode validation strict");
        Check(VehicleOrderCodec.IsValidOptionCode("1CB") && VehicleOrderCodec.IsValidOptionCode("A090") && !VehicleOrderCodec.IsValidOptionCode("1C") && !VehicleOrderCodec.IsValidOptionCode("1CBDE") && !VehicleOrderCodec.IsValidOptionCode("1cb"), "OptionCode validation strict");

        Check(VehicleOrderCodec.IsValidVin17(ValidVin), "Valid ISO 3779 VIN17 accepted");
        Check(!VehicleOrderCodec.IsValidVin17("WBA5U91000I123456"), "VIN17 rejects 'I'");
        Check(!VehicleOrderCodec.IsValidVin17("WBA5U91000O123456"), "VIN17 rejects 'O'");
        Check(!VehicleOrderCodec.IsValidVin17("WBA5U91000Q123456"), "VIN17 rejects 'Q'");
        Check(!VehicleOrderCodec.IsValidVin17("WBA5U91000F12345"), "VIN17 rejects 16 chars");
        Check(!VehicleOrderCodec.IsValidVin17("WBA5U91000F1234567"), "VIN17 rejects 18 chars");
        Check(!VehicleOrderCodec.IsValidVin17("wba5u91000f123456"), "VIN17 strict validator rejects lowercase");

        VehicleOrderData badMeta = BuildSampleVo();
        badMeta.VehicleCategory = "PKW#1";
        Check(!VehicleOrderCodec.Validate(badMeta).IsValid, "Validate rejects compact FA delimiter in VehicleCategory");

        VehicleOrderData blankSa = BuildSampleVo();
        blankSa.SaCodes.Add("   ");
        CheckThrows<InvalidOperationException>(delegate { VehicleOrderCodec.ToEsysXml(blankSa); }, "ToEsysXml rejects blank entry injected into SaCodes");
        CheckThrows<InvalidOperationException>(delegate { VehicleOrderCodec.ToCompactFaString(blankSa); }, "ToCompactFaString rejects blank entry injected into SaCodes");
    }

    private static void RunRetrofitEditorAndDiffTests()
    {
        VehicleOrderData before = BuildSampleVo();
        VehicleOrderData after = before.Clone();

        Check(!VehicleOrderCodec.ComputeDiff(before, after).HasChanges, "ComputeDiff reports no changes on identical clone");

        Check(after.AddSaCode("6u3"), "AddSaCode normalizes lowercase and returns true for new SA");
        Check(!after.AddSaCode("6U3"), "AddSaCode deduplicates existing SA and returns false");
        Check(after.AddSaCode("248"), "AddSaCode inserts 248");
        Check(after.RemoveSaCode("2tb"), "RemoveSaCode removes case-insensitively");
        Check(!after.RemoveSaCode("999"), "RemoveSaCode returns false when absent");
        Check(SequenceEquals(after.SaCodes, new string[] { "1CB", "248", "5AU", "6U3" }), "SA codes remain ordinally sorted after edits");

        Check(after.AddEWord("b090"), "AddEWord adds normalized E-Word");
        Check(after.RemoveEWord("a090"), "RemoveEWord removes E-Word");
        Check(after.AddHoWord("oibp"), "AddHoWord adds normalized HO-Word");
        Check(after.RemoveHoWord("kled"), "RemoveHoWord removes HO-Word");

        after.SetVin17(AltVin.ToLowerInvariant());
        after.SetZeitkriterium("1122");
        after.SetTypeKey("3b51");
        after.SetPaintCode("0300");
        after.SetUpholsteryCode("lcsw");
        after.SetSeries("g21");

        Check(after.Vin17 == AltVin && after.Series == "G21" && after.TypeKey == "3B51" && after.Zeitkriterium == "1122" && after.PaintCode == "0300" && after.UpholsteryCode == "LCSW", "Header setters normalize to uppercase");

        CheckThrows<ArgumentException>(delegate { after.AddSaCodes(new string[] { "8KL", "BAD!" }); }, "Batch AddSaCodes rejects invalid code atomically");
        Check(!after.SaCodes.Contains("8KL"), "Failed batch AddSaCodes does not partially mutate list");
        CheckThrows<ArgumentException>(delegate { after.SetZeitkriterium("1322"); }, "SetZeitkriterium rejects month 13");
        CheckThrows<ArgumentException>(delegate { after.SetVin17("WBA5U91000Q123456"); }, "SetVin17 rejects VIN containing Q");

        VehicleOrderDiff diff = VehicleOrderCodec.ComputeDiff(before, after);
        Check(diff.HasChanges, "ComputeDiff reports changes after retrofit");
        Check(SequenceEquals(diff.AddedSa, new string[] { "248", "6U3" }), "Diff AddedSa sorted and exact");
        Check(SequenceEquals(diff.RemovedSa, new string[] { "2TB" }), "Diff RemovedSa exact");
        Check(SequenceEquals(diff.AddedEWords, new string[] { "B090" }), "Diff AddedEWords exact");
        Check(SequenceEquals(diff.RemovedEWords, new string[] { "A090" }), "Diff RemovedEWords exact");
        Check(SequenceEquals(diff.AddedHoWords, new string[] { "OIBP" }), "Diff AddedHoWords exact");
        Check(SequenceEquals(diff.RemovedHoWords, new string[] { "KLED" }), "Diff RemovedHoWords exact");
        Check(diff.HeaderChanges.Count == 6, "Diff HeaderChanges captures all 6 modified header fields");
        Check(HasHeaderChange(diff, "Vin17", ValidVin, AltVin), "Diff records Vin17 header change");
        Check(HasHeaderChange(diff, "Series", "G20", "G21"), "Diff records Series header change");
        Check(HasHeaderChange(diff, "Zeitkriterium", "0720", "1122"), "Diff records Zeitkriterium header change");
    }

    private static void RunSecurityBoundaryTests(string tempRoot)
    {
        string xxeXml =
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
            "<!DOCTYPE faList [<!ENTITY xxe SYSTEM \"file:///C:/Windows/win.ini\">]>" +
            "<faList><fa><standardFA entwicklungsbaureihe=\"G20\" lackcode=\"0475\" polstercode=\"KHSW\" typschluessel=\"5U91\" zeitkriterium=\"0720\"><salapa>&xxe;</salapa></standardFA></fa></faList>";
        Check(!VehicleOrderCodec.Parse(xxeXml).Ok, "XXE external entity DTD rejected");

        string billionLaughs =
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
            "<!DOCTYPE lolz [<!ENTITY lol \"lol\"><!ENTITY lol2 \"&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;\">]>" +
            "<faList><fa><standardFA entwicklungsbaureihe=\"G20\" lackcode=\"0475\" polstercode=\"KHSW\" typschluessel=\"5U91\" zeitkriterium=\"0720\"><salapa>&lol2;</salapa></standardFA></fa></faList>";
        Check(!VehicleOrderCodec.Parse(billionLaughs).Ok, "Billion laughs entity DTD rejected");

        string plainDtd =
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
            "<!DOCTYPE faList>" +
            "<faList><fa><standardFA entwicklungsbaureihe=\"G20\" lackcode=\"0475\" polstercode=\"KHSW\" typschluessel=\"5U91\" zeitkriterium=\"0720\"/></fa></faList>";
        Check(!VehicleOrderCodec.Parse(plainDtd).Ok, "Plain DOCTYPE DTD prohibited");

        StringBuilder deepXml = new StringBuilder();
        for (int i = 0; i < 40; i++) deepXml.Append("<a>");
        deepXml.Append("x");
        for (int i = 0; i < 40; i++) deepXml.Append("</a>");
        Check(!VehicleOrderCodec.Parse(deepXml.ToString()).Ok, "Deeply nested XML bomb rejected");

        string oversizedText = new string('A', VehicleOrderCodec.MaxInputBytes + 1);
        Check(!VehicleOrderCodec.Parse(oversizedText).Ok, "Parse rejects string > 1 MB");
        byte[] oversizedBytes = new byte[VehicleOrderCodec.MaxInputBytes + 1];
        Check(!VehicleOrderCodec.ParseBytes(oversizedBytes).Ok, "ParseBytes rejects payload > 1 MB");

        string bigFile = Path.Combine(tempRoot, "oversized.xml");
        File.WriteAllBytes(bigFile, oversizedBytes);
        Check(!VehicleOrderCodec.ParseFile(bigFile).Ok, "ParseFile rejects file > 1 MB");

        string goodFile = Path.Combine(tempRoot, "valid.xml");
        File.WriteAllText(goodFile, VehicleOrderCodec.ToIstaXml(BuildSampleVo(), FixedUtc), new UTF8Encoding(false));
        Check(VehicleOrderCodec.ParseFile(goodFile).Ok, "ParseFile reads valid local VO XML");

        string subDir = Path.Combine(tempRoot, "sub");
        Directory.CreateDirectory(subDir);
        string traversalPath = Path.Combine(subDir, "..\\valid.xml");
        Check(!VehicleOrderCodec.ParseFile(traversalPath).Ok, "ParseFile rejects path traversal '..' segment");
        Check(!VehicleOrderCodec.ParseFile("\\\\localhost\\c$\\Windows\\win.ini").Ok, "ParseFile rejects UNC path");
        Check(!VehicleOrderCodec.ParseFile("//localhost/c$/Windows/win.ini").Ok, "ParseFile rejects forward-slash UNC path");
        Check(!VehicleOrderCodec.ParseFile("\\\\?\\C:\\Windows\\win.ini").Ok, "ParseFile rejects extended device path");

        string realTargetDir = Path.Combine(tempRoot, "real_dir");
        Directory.CreateDirectory(realTargetDir);
        string realTargetFile = Path.Combine(realTargetDir, "vo.xml");
        File.WriteAllText(realTargetFile, VehicleOrderCodec.ToIstaXml(BuildSampleVo(), FixedUtc), new UTF8Encoding(false));
        string junctionDir = Path.Combine(tempRoot, "link_dir");
        if (TryCreateDirectoryJunction(junctionDir, realTargetDir)) {
            string throughJunction = Path.Combine(junctionDir, "vo.xml");
            Check(!VehicleOrderCodec.ParseFile(throughJunction).Ok, "ParseFile rejects path traversing directory junction / reparse point");
        }
    }

    private static VehicleOrderData BuildSampleVo()
    {
        VehicleOrderData vo = new VehicleOrderData();
        vo.SetVin17(ValidVin);
        vo.SetSeries("G20");
        vo.SetTypeKey("5U91");
        vo.SetZeitkriterium("0720");
        vo.SetPaintCode("0475");
        vo.SetUpholsteryCode("KHSW");
        vo.AddSaCodes(new string[] { "2TB", "1CB", "5AU" });
        vo.AddEWord("A090");
        vo.AddHoWord("KLED");
        return vo;
    }

    private static bool ValidateAgainstIstaXsd(string xml)
    {
        XmlSchemaSet schemas = new XmlSchemaSet();
        using (StringReader xsdReader = new StringReader(IstaVehicleOrdersXsd))
        using (XmlReader xr = XmlReader.Create(xsdReader)) {
            schemas.Add(String.Empty, xr);
        }
        bool isValid = true;
        XmlReaderSettings settings = new XmlReaderSettings();
        settings.ValidationType = ValidationType.Schema;
        settings.Schemas = schemas;
        settings.DtdProcessing = DtdProcessing.Prohibit;
        settings.XmlResolver = null;
        settings.ValidationEventHandler += delegate(object sender, ValidationEventArgs e) {
            isValid = false;
            Console.WriteLine("XSD VALIDATION ERROR: " + e.Message);
        };
        using (StringReader sr = new StringReader(xml))
        using (XmlReader reader = XmlReader.Create(sr, settings)) {
            while (reader.Read()) { }
        }
        return isValid;
    }

    private static byte[] CombineBytes(byte[] a, byte[] b)
    {
        byte[] result = new byte[a.Length + b.Length];
        Buffer.BlockCopy(a, 0, result, 0, a.Length);
        Buffer.BlockCopy(b, 0, result, a.Length, b.Length);
        return result;
    }

    private static bool SequenceEquals(IList<string> actual, string[] expected)
    {
        if (actual == null || expected == null || actual.Count != expected.Length) return false;
        for (int i = 0; i < expected.Length; i++) {
            if (!String.Equals(actual[i], expected[i], StringComparison.Ordinal)) return false;
        }
        return true;
    }

    private static bool HasHeaderChange(VehicleOrderDiff diff, string field, string before, string after)
    {
        for (int i = 0; i < diff.HeaderChanges.Count; i++) {
            VehicleOrderHeaderChange ch = diff.HeaderChanges[i];
            if (String.Equals(ch.Field, field, StringComparison.Ordinal) &&
                String.Equals(ch.Before, before, StringComparison.Ordinal) &&
                String.Equals(ch.After, after, StringComparison.Ordinal)) {
                return true;
            }
        }
        return false;
    }

    private static bool TryCreateDirectoryJunction(string junctionPath, string targetPath)
    {
        try {
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = "cmd.exe";
            psi.Arguments = "/c mklink /J \"" + junctionPath + "\" \"" + targetPath + "\"";
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            using (Process proc = Process.Start(psi)) {
                proc.WaitForExit(5000);
                return proc.ExitCode == 0 && Directory.Exists(junctionPath);
            }
        }
        catch (Exception) {
            return false;
        }
    }

    private static void RemoveDirectoryWithJunctions(string dirPath)
    {
        if (!Directory.Exists(dirPath)) return;
        string[] subdirs = Directory.GetDirectories(dirPath);
        for (int i = 0; i < subdirs.Length; i++) {
            FileAttributes attrs = File.GetAttributes(subdirs[i]);
            if ((attrs & FileAttributes.ReparsePoint) != 0) {
                Directory.Delete(subdirs[i], false);
            } else {
                RemoveDirectoryWithJunctions(subdirs[i]);
            }
        }
        Directory.Delete(dirPath, true);
    }
}
